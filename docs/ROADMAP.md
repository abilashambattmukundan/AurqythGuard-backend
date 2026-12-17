# Backend completion roadmap

1. Identity lifecycle: invitations, password setup/reset, MFA, refresh rotation and reuse detection, session revocation, device trust, lockout.
2. Persisted roles and permissions, branch memberships, scoped admin delegation.
3. Tenant, branch and employee CRUD and lifecycle.
4. Schedules, shift rules, breaks, holidays, overtime, work windows and DST.
5. Attendance check-in/out, QR/PIN/GPS, offline batch sync, event ordering, idempotency, corrections and approvals.
6. Field operations: visits, routes, tasks, geofence rules and evidence.
7. Leave, expenses, advances, payroll and documents.
8. Notifications, reports, exports and audit history.
9. Production hardening: migrations, rate limits, RLS, observability, backup/restore, load tests and deployment.
10. Flutter API integration in a later phase; no Flutter repo is modified here.

Each item needs implementation, tests, documented API contract and a passing release gate.
