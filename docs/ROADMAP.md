# Backend completion and release gates

## Implemented in the current development branch
- Tenant, branch, employee and user models; one-time owner bootstrap; tenant-scoped login; role/permission policies.
- JWT access tokens, hashed rotating refresh sessions, replay revocation, logout and password-reset session revocation.
- PBKDF2 password hashing, 15-minute account lockout after repeated failed logins, TOTP MFA and one-time recovery codes.
- Employee invitations and acceptance, generic password-reset request/completion, rate limiting and baseline security headers.
- Attendance events and idempotent offline batch sync; QR issue/redeem; branch geofence checks; timezone/overnight schedules; correction review.
- Employee tasks, leave, visits, employee requests/expense approval, payroll draft/publication and audit-history APIs.
- Employee document upload/list/download/soft-delete with strict content types, size limit and local storage provider abstraction.
- Signed HTTPS notification webhook adapter, idempotent outbox delivery, PostgreSQL row claiming and stale-lease recovery.
- PostgreSQL schema initialization, EF model query tests, API smoke tests, Docker image and Compose deployment configuration.
- GitHub Actions restore, NuGet audit, PostgreSQL schema apply, Release build, tests and Docker build; GHCR publish workflow on main/tags.

## Remaining before production release
1. Validate the migration-021 PostgreSQL RLS policies with adversarial cross-tenant integration tests using the real non-owner API, worker and platform roles; retain least-privilege and no-role-membership checks.
2. Replace local document storage with private object storage for multi-node deployment; add malware scanning, retention and deletion workflows.
3. Configure the signed webhook receiver and real FCM/APNs/email/SMS providers using secrets stored outside the repository.
4. Extend audit coverage to every privileged mutation, authentication event and administrative access required by policy.
5. Convert the initial SQL script to versioned automated migrations and test forward/rollback upgrades against existing data.
6. Add PostgreSQL concurrency/race tests for MFA recovery consumption, invitation acceptance, password reset, QR single-use redemption, attendance sync and payroll/expense approvals.
7. Provision production host/platform, TLS reverse proxy, encrypted Data Protection key storage, secrets, backups, monitoring, restore drills, load testing and penetration testing.
8. Publish and version the OpenAPI contract; integrate the Flutter client only in a separate phase after backend review.

The repository is not declared production-ready until these gates are completed and a real deployment environment is validated.
