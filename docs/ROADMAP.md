# Backend completion and release gates

## Implemented in the current development branch
- Tenant, branch, employee and user domain models; one-time owner bootstrap; tenant-scoped login.
- JWT access tokens, persisted hashed refresh sessions, rotation, replay revocation and logout.
- Persisted tenant roles/permissions and policy-based authorization.
- PBKDF2 password hashing, API rate limits and baseline security headers.
- Attendance events and idempotent offline batch sync; QR issue/redeem; branch geofence checks; schedule timezone and overnight-shift rules; attendance correction review.
- Employee task state transitions, leave submission/review, device registration/revocation, audit writer and notification outbox worker.
- PostgreSQL initial schema script, Docker Compose PostgreSQL and GitHub Actions restore/build/test.

## Remaining before production release
1. Finish all CRUD and lifecycle APIs for branches, employees, visits, routes, requests, expenses, payroll, documents and reporting.
2. Implement TOTP MFA, invitations, password recovery, lockout, step-up verification, device-trust enforcement and admin session management.
3. Apply the audit writer to all privileged mutations and provide audit-history APIs.
4. Implement real notification adapters for FCM/APNs/email/SMS with external secret configuration, delivery receipts and provider-specific retry handling.
5. Make SQL migrations versioned and automated for existing databases; test EF model/schema parity and migration upgrades against PostgreSQL.
6. Add PostgreSQL integration tests for session rotation/replay, QR single-use redemption, offline idempotency/concurrency, schedules/DST, geofence, permissions and tenant isolation.
7. Complete PostgreSQL RLS, HTTPS/HSTS, CORS allowlist, deployment, observability, backup/restore, load tests and security review.
8. Publish an API contract, then integrate the Flutter client in a separate phase.

No Flutter project is modified in this phase. The backend is not production-ready until these release gates pass.
