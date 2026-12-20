# Production deployment runbook

## Container delivery
The docker-publish.yml workflow publishes the API image to GitHub Container Registry on pushes to main and version tags. It does not deploy to a cloud account. The target VM or container platform must be provisioned by the operator.

## Required infrastructure
- Linux host or managed container runtime with Docker/Compose or equivalent.
- PostgreSQL 17 with automated backups, encryption at rest, private networking and tested restore procedures.
- TLS reverse proxy/load balancer in front of the API. Do not expose container port 8080 directly to the public internet.
- Persistent encrypted volumes for /var/lib/aurqythguard/keyring and /var/lib/aurqythguard/documents.
- HTTPS notification webhook adapter endpoint with its shared secret.
- Central log collection, metrics, uptime monitoring and alerting.

## Secrets and environment
Copy .env.example to .env on the host and replace every placeholder. Use unique randomly generated values for PostgreSQL runtime passwords, Jwt__SigningKey and Bootstrap__EnrollmentKey; never use sample values. Store the file with owner-only permissions or inject values from the platform secret manager. Do not commit it.

Configure three distinct database identities and connection strings:
- ConnectionStrings__Default: `aurqythguard_app`, used by tenant-facing API handlers.
- ConnectionStrings__NotificationWorker: `aurqythguard_worker`, used only by the notification outbox worker.
- ConnectionStrings__Platform: `aurqythguard_platform`, used only by platform administration/bootstrap operations.

Do not reuse credentials across these identities, grant runtime roles BYPASSRLS, or grant the platform role to the tenant-facing API role. The schema owner is a migration identity and must not be used by application runtime contexts.

Also configure:
- Jwt__Issuer, Jwt__Audience and Jwt__SigningKey (32+ random bytes).
- Entra__TenantId and Entra__ApiClientId for administrator-only Entra authentication.
- PlatformAdmin__EntraObjectIds__0 (and further indexed values) with the exact Entra user object IDs permitted to administer all tenants and subscription plans. A valid Entra login alone does not grant platform access.
- Bootstrap__EnrollmentKey (32+ random bytes; remove/rotate after first owner bootstrap).
- DataProtection__KeysPath=/var/lib/aurqythguard/keyring; use encrypted persistent storage. For multi-replica deployments use a shared protected key store and a platform key-encryption service.
- Documents__Root=/var/lib/aurqythguard/documents; use encrypted persistent storage and backups.
- Cors__AllowedOrigins__0 and further indexed entries with exact HTTPS frontend origins.
- ForwardedHeaders__KnownProxies__0 with the actual reverse-proxy IP as seen by the container. Never trust arbitrary forwarded headers from public clients.
- Notifications__WebhookUrl (HTTPS) and Notifications__WebhookSecret; configure the receiver to verify HMAC-SHA256 in X-Aurqyth-Signature and deduplicate Idempotency-Key.

The webhook adapter is provider-neutral. Connect it to a controlled integration service that delivers to FCM/APNs/email/SMS using provider credentials stored in a secret manager. No provider credentials are included in this repository.

## PostgreSQL migration and runtime-role sequence

On a new Docker volume, the PostgreSQL image applies the customer/application schema migrations 001–018 mounted under `docker-entrypoint-initdb.d`. These include customer schema migrations 016–018; do not replace them with the older tenant-security migration files from the superseded PR #12.

After PostgreSQL initializes:
1. As a PostgreSQL administrator, provision `aurqythguard_app`, `aurqythguard_worker` and `aurqythguard_platform` as separate non-owner roles with LOGIN, NOSUPERUSER, NOCREATEDB, NOCREATEROLE, NOINHERIT and NOBYPASSRLS. Use a secure password-management mechanism.
2. Apply migrations `019_pre_auth_tenant_resolution.sql`, `020_notification_worker_rls.sql`, `021_tenant_rls_and_platform_role.sql`, `022_tenant_onboarding_applications.sql`, `023_platform_support_readonly.sql`, `024_platform_billing_invoice_ledger.sql` and `025_razorpay_payment_gateway.sql`, in that exact order, as the schema owner. Migrations 020–025 require the three runtime roles to exist first. Do not start the API until all grants, RLS policies and billing tables have been applied successfully.
3. Verify role membership, table ownership, grants, RLS policies, billing/payment table access and SECURITY DEFINER function privileges using the repository's PostgreSQL security tests.
4. Configure the three runtime connection strings with their matching role credentials and start the API.

Never run migrations 019–021 as the runtime application roles. Do not FORCE RLS: the narrowly scoped pre-authentication SECURITY DEFINER lookup functions rely on their controlled owner and pinned search_path. The custom `app.tenant_id` GUC is a tenant filter, not a defense against arbitrary SQL execution that can set custom GUC values; parameterization, authorization and least-privilege roles remain mandatory.

## Razorpay Test Mode

The backend Compose service passes the following server-only settings to the API:
- `Razorpay__KeyId`
- `Razorpay__KeySecret`
- `Razorpay__WebhookSecret`

Populate these from Razorpay Dashboard Test Mode credentials in the host secret manager or a host-only `.env` file. Never put them in the frontend `.env`, any `VITE_*` variable, GitHub source files, browser storage or logs. The three values are deliberately blank in `.env.example`; the payment endpoints return an unavailable response until configured.

After the API is reachable through public HTTPS, configure the Razorpay Test Mode webhook URL as `https://YOUR-API-DOMAIN/api/v1/webhooks/razorpay` and subscribe to `payment.captured`, `payment.failed` and `order.paid`. Use the exact webhook secret configured as `Razorpay__WebhookSecret`. Run successful, failed, duplicate-event, mismatched-amount/currency and replay tests before considering live credentials. The integration currently supports INR only. Do not switch to Live Mode until staging verification and release approval are complete.

## First deployment
1. Provision host, private network, TLS proxy, PostgreSQL backups and encrypted persistent volumes.
2. Copy the environment file and verify every production-required setting and role-specific connection string.
3. Start PostgreSQL with `docker compose up -d postgres`; wait for its health check and confirm migrations 001–018 completed on a fresh data volume.
4. Provision the three runtime roles and apply migrations 019–025 as described above. The Compose file intentionally initializes only migrations 001–018 automatically because later migrations require separately provisioned least-privilege roles.
5. Start the API with `docker compose up -d --build api`.
6. Verify GET /health/ready through the private health route and GET /api/v1/health through the TLS proxy.
7. Bootstrap the first tenant owner once using the server-side enrollment key and the owner’s verified Entra tenant/object IDs; never put the enrollment key in the client app. The owner is Entra-only and has no application password.
8. Set Bootstrap__Enabled=false and remove the bootstrap secret after provisioning; restart the API. Bootstrap is rejected when disabled.
9. Enable MFA for administrators, test password recovery/invitations and verify notification delivery before onboarding staff.
10. Run restore drills, security scans, load tests and incident-response checks before general availability.

## Upgrades and rollback
Back up PostgreSQL and persistent volumes before every release. The SQL files are ordered migrations, not an automatic upgrade mechanism for an existing database volume. Apply each new migration once, in order, during a maintenance window; do not rely on container startup to upgrade an existing database. Keep the previous image digest available for rollback. Roll back application images only when the database schema remains backward-compatible.

## Current operational limitations
Local document storage is suitable for a single-node deployment only; use private object storage with encryption, malware scanning and retention policies for multi-node production. Data Protection keys must be encrypted by the host/platform. Configure the webhook receiver and provider delivery pipeline; the backend does not ship with FCM/APNs/email/SMS credentials.
