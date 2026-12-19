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
- ConnectionStrings__Default with the least-privilege API database login (`aurqythguard_app`).
- ConnectionStrings__NotificationWorker with a separate login used only by the notification outbox worker. Do not reuse the API login or grant either login BYPASSRLS. Grant the worker only the required outbox, delivery-receipt and inbox privileges, with explicit worker-role RLS policies before enabling RLS on those tables.
- ConnectionStrings__Platform with a separate login used only by platform administration and one-time tenant bootstrap. Do not reuse the API or worker login; this role has cross-tenant policies and must not be injected into tenant-facing handlers.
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


## PostgreSQL runtime roles and tenant isolation

The schema owner is a migration identity only; it must not be used by the API, worker or platform context. On a fresh database, provision all three runtime roles as a PostgreSQL administrator; skip any CREATE ROLE statement for a role that already exists:

```sql
-- Run only for roles that do not already exist.
CREATE ROLE aurqythguard_app
    NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOBYPASSRLS;
CREATE ROLE aurqythguard_worker
    NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOBYPASSRLS;
CREATE ROLE aurqythguard_platform
    NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOBYPASSRLS;
```

After the roles exist, apply migration `016_pre_auth_tenant_resolution.sql` as the schema owner, then enable the logins and set their passwords interactively as a PostgreSQL administrator:

```sql
ALTER ROLE aurqythguard_app LOGIN;
ALTER ROLE aurqythguard_worker LOGIN;
ALTER ROLE aurqythguard_platform LOGIN;
```

In psql, run `\password aurqythguard_app`, `\password aurqythguard_worker` and `\password aurqythguard_platform` so passwords are not placed in shell history. Configure the credentials only in `ConnectionStrings__Default`, `ConnectionStrings__NotificationWorker` and `ConnectionStrings__Platform`, respectively. Then apply migrations `017_notification_worker_rls.sql` and `018_tenant_rls_and_platform_role.sql`, in that order, as the schema owner.

Migration 017 isolates the notification worker. After verifying it, apply migration `018_tenant_rls_and_platform_role.sql` as the schema owner. Migration 018 requires exactly 46 public tables with UUID `tenant_id` columns, checks that runtime roles do not own tables or inherit one another, and enables tenant RLS on every direct-tenant table plus `tenants`, `role_permissions` and `platform_audit_entries`. The API role receives tenant-scoped CRUD on tenant data, read-only access to the global permission/subscription catalogues, and tenant-scoped access to its own tenant row after resolving a tenant code through a narrowly scoped SECURITY DEFINER function. The platform role receives cross-tenant access only to the small set of tenant, subscription, identity-provisioning and audit tables required by platform handlers through the separate platform context; the API role must never be granted membership in it. The worker retains cross-tenant access only to the three notification tables.

Do not FORCE RLS: the narrowly scoped pre-authentication SECURITY DEFINER lookup functions are owned by the schema owner. Runtime roles must never own application tables. The custom `app.tenant_id` GUC is a tenant filter, not a defense against arbitrary SQL execution that can set custom GUC values; parameterization, authorization and least-privilege roles remain mandatory.

## First deployment
1. Provision host, private network, TLS proxy, PostgreSQL backups and encrypted persistent volumes.
2. Copy the environment file and verify every production-required setting and role-specific connection string.
3. Start only PostgreSQL with `docker compose up -d postgres`; wait for its health check. The container initializes schema migrations 001–015 on a new data volume.
4. As a PostgreSQL administrator, provision the three non-owner runtime roles and set their login passwords. As the schema owner, apply migrations 016, 017 and 018 in order. Do not start the API until these roles, grants and policies are ready.
5. Start the API with `docker compose up -d --build api`.
6. Verify GET /health/ready through the private health route and GET /api/v1/health through the TLS proxy.
7. Bootstrap the first tenant owner once using the server-side enrollment key and the owner’s verified Entra tenant/object IDs; never put the enrollment key in the client app. The owner is Entra-only and has no application password.
8. Set Bootstrap__Enabled=false and remove the bootstrap secret after provisioning; restart the API. Bootstrap is rejected when disabled.
9. Enable MFA for administrators, test password recovery/invitations and verify notification delivery before onboarding staff.
10. Run restore drills, security scans, load tests and incident-response checks before general availability.

## Upgrades and rollback
Back up PostgreSQL and persistent volumes before every release. The SQL file is an idempotent initial schema script, not a full versioned migration runner. Apply future migration scripts in order during a maintenance window; do not rely on container startup to upgrade an existing database. Keep the previous image digest available for rollback. Roll back application images only when the database schema remains backward-compatible.

## Current operational limitations
Local document storage is suitable for a single-node deployment only; use a private object-storage implementation with encryption, malware scanning and retention policies for multi-node production. Data Protection keys are persisted to the configured volume but must be encrypted by the host/platform. Configure the webhook receiver and provider delivery pipeline; the backend does not ship with FCM/APNs/email/SMS credentials.
