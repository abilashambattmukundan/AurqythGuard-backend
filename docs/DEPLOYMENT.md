# Production deployment runbook

## Container delivery
The docker-publish.yml workflow publishes the API image to GitHub Container Registry on pushes to main and version tags. It does not deploy to a cloud account. The target VM or container platform must be provisioned by the operator.

## Required infrastructure
- Linux host or managed container runtime with Docker/Compose or equivalent.
- PostgreSQL 17 with automated backups, encryption at rest, private networking and tested restore procedures.
- TLS reverse proxy/load balancer in front of the API. Do not expose container port 8080 directly to the public internet.
- Persistent encrypted volume for /var/lib/aurqythguard/keyring.
- Private Azure Blob container for employee documents, with encryption at rest, disabled anonymous access and a workload managed identity scoped to that container.
- Internal ClamAV service reachable only on the private backend network; uploads fail closed when scanning is unavailable.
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
- Documents__Provider=azure, Documents__Azure__ServiceUri (for example `https://account.blob.core.windows.net`) and Documents__Azure__Container for private Azure Blob storage. The API uses `DefaultAzureCredential`; do not provide storage account keys or connection strings.
- Documents__MalwareScan__Host and Documents__MalwareScan__Port for the internal ClamAV daemon.
- Documents__RetentionDays (1–3650) to retain soft-deleted files before the dedicated worker permanently purges their blob and metadata.
- Cors__AllowedOrigins__0 and further indexed entries with exact HTTPS frontend origins.
- ForwardedHeaders__KnownProxies__0 with the actual reverse-proxy IP as seen by the container. Never trust arbitrary forwarded headers from public clients.
- Notifications__WebhookUrl (HTTPS) and Notifications__WebhookSecret; configure the receiver to verify HMAC-SHA256 in X-Aurqyth-Signature and deduplicate Idempotency-Key.

The webhook adapter is provider-neutral. Connect it to a controlled integration service that delivers to FCM/APNs/email/SMS using provider credentials stored in a secret manager. No provider credentials are included in this repository.

## PostgreSQL migration and runtime-role sequence

On a new Docker volume, the PostgreSQL image applies the customer/application schema migrations 001–018 mounted under `docker-entrypoint-initdb.d`. These include customer schema migrations 016–018; do not replace them with the older tenant-security migration files from the superseded PR #12.

After PostgreSQL initializes:
1. As a PostgreSQL administrator, provision `aurqythguard_app`, `aurqythguard_worker` and `aurqythguard_platform` as separate non-owner roles with LOGIN, NOSUPERUSER, NOCREATEDB, NOCREATEROLE, NOINHERIT and NOBYPASSRLS. Use a secure password-management mechanism.
2. Apply tenant-security migrations `019_pre_auth_tenant_resolution.sql`, `020_notification_worker_rls.sql` and `021_tenant_rls_and_platform_role.sql`, in that order, as the schema owner. Do not start the API until all grants and policies have been applied successfully.
3. Apply schema migrations 022–038 in numeric order as the schema owner. Migration 038 adds document retention deadlines and a narrowly scoped worker RLS policy that exposes only expired, soft-deleted document rows to `aurqythguard_worker`. Migrations 026–027 add tenant-scoped employee workspace and push-registration tables with explicit `aurqythguard_app` grants and row-level security policies. Migration 028 adds per-user notification preferences and explicit acknowledgement timestamps. Migration 029 grants the isolated notification worker column-scoped access to those preferences and enforces channel/category choices before dispatch.
4. Verify role membership, table ownership, grants, RLS policies and SECURITY DEFINER function privileges using the repository's PostgreSQL security tests.
5. Configure the three runtime connection strings with their matching role credentials and start the API.

Never run migrations 019–021 as the runtime application roles. Do not FORCE RLS: the narrowly scoped pre-authentication SECURITY DEFINER lookup functions rely on their controlled owner and pinned search_path. The custom `app.tenant_id` GUC is a tenant filter, not a defense against arbitrary SQL execution that can set custom GUC values; parameterization, authorization and least-privilege roles remain mandatory.

## First deployment
1. Provision host, private network, TLS proxy, PostgreSQL backups and encrypted persistent volumes. Enable a managed identity for the API workload and grant it `Storage Blob Data Contributor` scoped only to the employee-document container.
2. Provision the storage account and private container before starting the API. Disable public blob access and configure the container lifecycle/soft-delete policy according to the approved retention and recovery policy. Copy the environment file and verify every production-required setting and role-specific connection string.
3. Start PostgreSQL with `docker compose up -d postgres`; wait for its health check and confirm migrations 001–018 completed on a fresh data volume.
4. Provision the three runtime roles and apply migrations 019–021 as described above.
5. Apply schema migrations 022–029 in order as the schema owner; verify the employee mobile RLS policies before starting the API.
6. Apply migrations 030–038 in numeric order as the schema owner. Verify migration 038's retention worker SELECT/DELETE policies and grants.
7. Start the API with `docker compose up -d --build api`.
8. Verify GET /health/ready through the private health route and GET /api/v1/health through the TLS proxy.
9. Bootstrap the first tenant owner once using the server-side enrollment key and the owner’s verified Entra tenant/object IDs; never put the enrollment key in the client app. The owner is Entra-only and has no application password.
10. Set Bootstrap__Enabled=false and remove the bootstrap secret after provisioning; restart the API. Bootstrap is rejected when disabled.
11. Enable MFA for administrators, test password recovery/invitations and verify notification delivery before onboarding staff.
12. Run restore drills, security scans, load tests and incident-response checks before general availability.

## Upgrades and rollback
Back up PostgreSQL and persistent volumes before every release. The SQL files are ordered migrations, not an automatic upgrade mechanism for an existing database volume. Apply each new migration once, in order, during a maintenance window; do not rely on container startup to upgrade an existing database. Keep the previous image digest available for rollback. Roll back application images only when the database schema remains backward-compatible.

## Azure Blob workload identity

The API authenticates to Azure Blob Storage through `DefaultAzureCredential`. In Azure-hosted environments, configure a system-assigned or user-assigned managed identity for the API workload and grant only `Storage Blob Data Contributor` at the employee-document container scope. Set `Documents__Azure__ServiceUri` to the HTTPS blob endpoint and `Documents__Azure__Container` to the pre-created private container. Do not inject storage account keys, connection strings or broad subscription-level roles.

The API intentionally does not call `CreateIfNotExistsAsync`; container provisioning belongs to infrastructure deployment. The workload identity therefore does not need account/container-management permissions. A missing container or insufficient data-plane role fails the document operation rather than silently provisioning storage.

For a generic Docker Compose host, `DefaultAzureCredential` must have access to an Azure-supported managed identity endpoint or a workload identity credential source. A plain non-Azure VM without identity federation must not be treated as managed-identity-ready; configure the host's supported workload identity integration before deployment. Local development can use `az login` with a developer identity granted access to a non-production test container.

## Current operational limitations
Production document storage uses Azure Blob, ClamAV scanning and a PostgreSQL-governed retention worker. The Azure account, container, network access and retention period must be provisioned by the operator. The ClamAV service must be monitored and kept current with signature updates; the API fails closed when it cannot scan. Data Protection keys must be encrypted by the host/platform. Configure the webhook receiver and provider delivery pipeline; the backend does not ship with FCM/APNs/email/SMS credentials.
