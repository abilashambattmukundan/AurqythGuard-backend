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
Copy .env.example to .env on the host and replace every placeholder. Use unique randomly generated values for POSTGRES_PASSWORD, Jwt__SigningKey and Bootstrap__EnrollmentKey; never use sample values. Store the file with owner-only permissions or inject values from the platform secret manager. Do not commit it.

Configure:
- ConnectionStrings__Default with the least-privilege API database login.
- ConnectionStrings__NotificationWorker with a separate login used only by the notification outbox worker. Do not reuse the API login or grant either login BYPASSRLS. Grant the worker only the required outbox, delivery-receipt and inbox privileges, with explicit worker-role RLS policies before enabling RLS on those tables.\n- ConnectionStrings__Platform with a separate login used only by platform-administration and the one-time tenant bootstrap workflows. Do not reuse the API or worker login; this role has cross-tenant policies and must not be exposed to tenant-facing handlers.
- Jwt__Issuer, Jwt__Audience, Jwt__SigningKey (32+ random bytes).
- Entra__TenantId and Entra__ApiClientId for the administrator-only Entra authentication scheme.
- PlatformAdmin__EntraObjectIds__0 (and further indexed values) with the exact Entra user object IDs permitted to administer all tenants and subscription plans. This is an explicit allowlist; a valid Entra login alone does not grant platform access.
- Bootstrap__EnrollmentKey (32+ random bytes; remove/rotate after first owner bootstrap).
- DataProtection__KeysPath=/var/lib/aurqythguard/keyring; the volume must be encrypted and access restricted to the container identity. For multi-replica deployments use a shared protected key store and a platform key-encryption service.
- Documents__Root=/var/lib/aurqythguard/documents; use encrypted persistent storage and backups.
- Cors__AllowedOrigins__0 and further indexed entries with the exact HTTPS frontend origins.
- ForwardedHeaders__KnownProxies__0 with the actual reverse-proxy IP as seen by the container. Never trust arbitrary forwarded headers from public clients.
- Notifications__WebhookUrl (HTTPS) and Notifications__WebhookSecret; configure the receiver to verify HMAC-SHA256 in X-Aurqyth-Signature and deduplicate Idempotency-Key.

The webhook adapter is provider-neutral. Connect it to a controlled integration service that delivers to FCM/APNs/email/SMS using provider credentials stored in a secret manager. No provider credentials are included in this repository.


## PostgreSQL runtime roles and notification isolation

The schema owner is a migration identity only; it must not be used by the API or worker. Provision the dedicated worker role as a PostgreSQL administrator (the API role already exists in this environment):

```sql
CREATE ROLE aurqythguard_worker
    NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOBYPASSRLS;
```

Apply migration `017_notification_worker_rls.sql` as the schema owner after `aurqythguard_app` and `aurqythguard_worker` exist. Then, as a PostgreSQL administrator, enable the worker login and set its password interactively:

```sql
ALTER ROLE aurqythguard_worker LOGIN;
```

In psql, run `\password aurqythguard_worker` so the password is not placed in shell history. Configure that credential only in `ConnectionStrings__NotificationWorker`.

Migration 017 grants the API role tenant-scoped access to the three notification tables and grants the worker only SELECT/UPDATE on the outbox, SELECT/INSERT/UPDATE on delivery receipts, and SELECT/INSERT on the inbox. RLS is enabled with separate policies: the API role must have a non-empty `app.tenant_id` matching the row, while the worker role has cross-tenant access only to the three notification tables. Neither runtime role owns those tables or bypasses RLS. Do not grant worker membership to the API role. The migration intentionally does not FORCE RLS because the narrowly scoped pre-authentication SECURITY DEFINER lookup functions are owned by the schema owner; runtime roles must never own application tables.

The worker's cross-tenant access is a deliberate exception for outbox dispatch, not a general tenant bypass. The remaining tenant-owned tables still require their own RLS policies; do not treat migration 017 as completion of full-database tenant isolation.

## First deployment
1. Provision host, private network, TLS proxy, PostgreSQL backups and encrypted persistent volumes.
2. Copy the environment file and verify every production-required setting.
3. Run docker compose up -d --build.
4. Verify GET /health/ready through the private health route and GET /api/v1/health through the TLS proxy.
5. Bootstrap the first tenant owner once using the server-side enrollment key and the owner’s verified Entra tenant/object IDs; never put the enrollment key in the client app. The owner is Entra-only and has no application password.
6. Set Bootstrap__Enabled=false and remove the bootstrap secret after provisioning; restart the API. Bootstrap is rejected when disabled.
7. Enable MFA for administrators, test password recovery/invitations and verify notification delivery before onboarding staff.
8. Run restore drills, security scans, load tests and incident-response checks before general availability.

## Upgrades and rollback
Back up PostgreSQL and persistent volumes before every release. The SQL file is an idempotent initial schema script, not a full versioned migration runner. Apply future migration scripts in order during a maintenance window; do not rely on container startup to upgrade an existing database. Keep the previous image digest available for rollback. Roll back application images only when the database schema remains backward-compatible.

## Current operational limitations
Local document storage is suitable for a single-node deployment only; use a private object-storage implementation with encryption, malware scanning and retention policies for multi-node production. Data Protection keys are persisted to the configured volume but must be encrypted by the host/platform. Configure the webhook receiver and provider delivery pipeline; the backend does not ship with FCM/APNs/email/SMS credentials.
