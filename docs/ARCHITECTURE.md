# Architecture

- Domain contains entities and invariants and has no infrastructure dependency.
- Application defines use-case contracts and actor/token abstractions.
- Infrastructure contains EF Core PostgreSQL persistence and security adapters.
- API contains HTTP endpoint adapters, DTOs, auth middleware and composition root.

All tenant-scoped rows contain TenantId. Read endpoints must scope by authenticated claims. Privileged cross-tenant access requires explicit audited administrative policy. Attendance is append-oriented and uses a tenant/employee/idempotency unique index. QR values are high-entropy and only hashes are persisted. Strict one-time redemption still requires an atomic conditional update/concurrency strategy in production; the initial transaction is not a substitute for a race-tested database constraint.

This is the initial foundation, not a fully feature-complete release.
