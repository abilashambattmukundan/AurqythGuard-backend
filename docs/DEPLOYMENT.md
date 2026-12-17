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
- Jwt__Issuer, Jwt__Audience, Jwt__SigningKey (32+ random bytes).
- Bootstrap__EnrollmentKey (32+ random bytes; remove/rotate after first owner bootstrap).
- DataProtection__KeysPath=/var/lib/aurqythguard/keyring; the volume must be encrypted and access restricted to the container identity. For multi-replica deployments use a shared protected key store and a platform key-encryption service.
- Documents__Root=/var/lib/aurqythguard/documents; use encrypted persistent storage and backups.
- Cors__AllowedOrigins__0 and further indexed entries with the exact HTTPS frontend origins.
- ForwardedHeaders__KnownProxies__0 with the actual reverse-proxy IP as seen by the container. Never trust arbitrary forwarded headers from public clients.
- Notifications__WebhookUrl (HTTPS) and Notifications__WebhookSecret; configure the receiver to verify HMAC-SHA256 in X-Aurqyth-Signature and deduplicate Idempotency-Key.

The webhook adapter is provider-neutral. Connect it to a controlled integration service that delivers to FCM/APNs/email/SMS using provider credentials stored in a secret manager. No provider credentials are included in this repository.

## First deployment
1. Provision host, private network, TLS proxy, PostgreSQL backups and encrypted persistent volumes.
2. Copy the environment file and verify every production-required setting.
3. For a fresh PostgreSQL volume, Docker Compose runs schema scripts 001_initial.sql, 002_work_mode_policies.sql, 003_crm_leads_followups.sql, 004_employee_mobile_workspace.sql and 005_employee_push_registrations.sql and 005_employee_push_registrations.sql in filename order.
4. Run docker compose up -d --build.
5. Verify GET /health/ready through the private health route and GET /api/v1/health through the TLS proxy.
6. Bootstrap the first tenant owner once using the server-side enrollment key; never put it in the client app.
7. Set Bootstrap__Enabled=false and remove the bootstrap secret after provisioning; restart the API. Bootstrap is rejected when disabled.
8. Enable MFA for administrators, test password recovery/invitations and verify notification delivery before onboarding staff.
8. Run restore drills, security scans, load tests and incident-response checks before general availability.

## Upgrades and rollback
Back up PostgreSQL and persistent volumes before every release. The SQL scripts are idempotent but are not a fully automated versioned migration/rollback system. A fresh Docker volume runs scripts 001 through 005 from docker-entrypoint-initdb.d. Existing PostgreSQL volumes never rerun those entrypoint scripts: take a verified backup, then apply 002_work_mode_policies.sql, 003_crm_leads_followups.sql and 004_employee_mobile_workspace.sql manually in that order using psql during a maintenance window. Do not delete the production volume to trigger initialization. Keep the previous image digest available for rollback. Roll back application images only when the database schema remains backward-compatible.

## Current operational limitations
Local document storage is suitable for a single-node deployment only; use a private object-storage implementation with encryption, malware scanning and retention policies for multi-node production. Data Protection keys are persisted to the configured volume but must be encrypted by the host/platform. Configure the webhook receiver and provider delivery pipeline; the backend does not ship with FCM/APNs/email/SMS credentials.
