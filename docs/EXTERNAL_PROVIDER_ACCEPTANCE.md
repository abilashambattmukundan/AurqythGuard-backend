# External provider and production acceptance

This runbook separates repository/CI validation from acceptance that requires real organisation credentials and infrastructure. Never replace a live provider with a fake success response in production.

## Backend configuration

| Integration | Required configuration | Acceptance evidence |
|---|---|---|
| Microsoft Entra | `Entra__TenantId`, `Entra__ApiClientId`, exact platform-admin object IDs | Validate issuer, audience, tenant and object ID; verify non-allowlisted users cannot access platform administration. |
| Azure Blob | `Documents__Provider=azure`, `Documents__Azure__ConnectionString`, `Documents__Azure__Container` | Upload/download a benign PDF, confirm private container access, verify API identity cannot enumerate unrelated containers, and confirm blob encryption and backup policy. |
| ClamAV | `Documents__MalwareScan__Host`, `Documents__MalwareScan__Port` | Submit EICAR in a non-production environment and verify HTTP 422 with no blob/metadata persisted. Stop the scanner and verify HTTP 503 with no persistence. Keep signature database updates monitored. |
| Document retention | `Documents__RetentionDays` (1–3650) | Soft-delete a document, verify it is unavailable to users but remains stored before the deadline, advance a test deadline, and verify the worker deletes blob and metadata. |
| Notification receiver | `Notifications__WebhookUrl`, `Notifications__WebhookSecret` (32+ random bytes) | Verify HMAC-SHA256 over the exact request body in `X-Aurqyth-Signature`, persist/deduplicate `Idempotency-Key`, return 2xx only after durable acceptance, and test 429/5xx/timeout retries. |
| PostgreSQL | Three separate runtime roles and connection strings | Run migrations 001–038, RLS/least-privilege tests, backup and restore, and tenant/branch integration tests. |

The notification receiver is provider-neutral. It must own FCM/APNs/email/SMS credentials in a secret manager and must not log raw notification payloads or credentials. A 2xx response means durable acceptance, not merely that a request reached the receiver.

## Mobile provider acceptance

- Firebase project must be owned by the organisation.
- Android `google-services.json` must match the production Firebase project and package ID.
- iOS `GoogleService-Info.plist`, APNs authentication key/team ID and bundle ID must match the production app.
- Verify push token registration, rotation, revocation, invalid-token handling and delivery receipts on physical devices.
- Verify notification preferences and category suppression before external delivery.
- Do not add provider secrets or service-account JSON files to Git.

## Deployment validation

1. Provision the production host/container platform, PostgreSQL, private Azure Blob container, ClamAV service, TLS proxy, secret manager and monitoring.
2. Inject the production environment variables. Keep the Azure connection string and webhook secret out of Git and client applications.
3. Run `docker compose config --quiet` with the actual environment file.
4. Apply migrations 019–038 as the schema owner after initial schema 001–018. Never run migrations as runtime roles.
5. Deploy the pinned API image digest and verify `/health/ready` through the private network.
6. Run authenticated tenant/branch smoke tests, document EICAR/clean-file tests, notification delivery/retry tests and push-provider tests.
7. Verify logs, alerts, backups, restore and retention worker metrics before general availability.

## Current boundary

GitHub CI can validate compilation, tests, migration SQL, runtime grants, container build and Compose syntax. It cannot prove that the organisation's Azure account, Entra tenant, notification receiver, Firebase/APNs credentials, DNS/TLS, registry or production host are configured correctly. Those remain live deployment acceptance gates and must be evidenced by provider responses and environment-specific test records.
