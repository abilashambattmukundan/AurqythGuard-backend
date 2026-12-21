# Backend completion and release gates

## Implemented and validated in the current main branch

- Tenant, branch, employee and user models; Entra-only owner bootstrap; tenant-scoped login; role/permission policies.
- JWT access tokens, hashed rotating refresh sessions, replay revocation, logout, password-reset session revocation, PBKDF2 password hashing, TOTP MFA and one-time recovery codes.
- Employee invitations, password-reset flows, rate limiting and baseline security headers.
- Attendance events, idempotent offline sync, QR issue/redeem, geofence checks, timezone/overnight schedules and correction review.
- Employee tasks, leave, visits, requests and expense approval with audit history. Payroll administration now includes versioned salary structures, employee overrides, statutory deduction configurations, deterministic calculation snapshots, concurrent-safe publication, authorized PDF payslips and employee self-service retrieval.
- Employee document upload/list/download/soft-delete with content validation, tenant/branch authorization and audit; document templates, employee assignments, acknowledgements and retention controls.
- Tenant onboarding application submission, Entra owner binding, platform review and transactional tenant provisioning.
- Platform subscription lifecycle, invoice ledger and Razorpay order creation, server-side checkout verification, signed webhook reconciliation and payment history.
- Employee mobile self-service APIs and protected push-token registration. The separate Flutter client still needs paired integration validation.
- Notification inbox, unread/read/archive/acknowledgement, user channel/category preferences, preference-aware dispatch suppression and delivery receipt handling. Real provider adapters and credentials remain operator configuration.
- PostgreSQL RLS and least-privilege runtime roles through ordered migrations 019–031. CI applies the complete migration chain, checks tenant RLS/runtime grants and notification-worker column-level access, runs tenant-isolation and selected concurrency tests, builds Release, runs the complete test suite, builds the production container and validates Compose.
- Docker/Compose configuration and GHCR image publishing. Publishing an image does not deploy it to an environment.

## Remaining before production release

1. Apply migrations 019–031 to each operator-managed database as the schema owner; verify migration state, grants, RLS policies, backup and restore before enabling the API. Existing database upgrades remain a controlled manual operation; a migration ledger/automated upgrade and rollback workflow is not yet provided.
2. Complete the PostgreSQL concurrency/race-test matrix for MFA recovery consumption, invitation acceptance, QR single-use redemption, attendance sync, session revocation, geofence alert deduplication and payroll/expense transitions. Existing tests cover selected concurrency and tenant-isolation cases, not every workflow.
3. Configure Razorpay Test Mode credentials and webhook secret in a secure environment; execute and record successful, failed, duplicate-webhook and reconciliation-conflict test transactions before considering Live Mode.
4. Configure a trusted notification receiver and real FCM/APNs/email/SMS providers, credentials, delivery receipts and privacy-safe payload rendering.
5. Replace local document storage for multi-node deployments with private object storage, malware scanning, retention/deletion controls and encrypted backups.
6. Extend audit coverage to every privileged mutation, authentication/security event and administrative read required by policy.
7. Publish and version the OpenAPI contract, then complete paired API contract and end-to-end validation for the React frontend and separate Flutter client.
8. Provision production infrastructure, secrets/KMS, shared encrypted Data Protection keys, TLS/reverse proxy, backups, monitoring, restore drills, load tests and independent security/penetration testing.

The repository is not declared production-ready until these gates are completed and a real deployment environment is validated.
