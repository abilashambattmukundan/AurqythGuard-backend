# AurqythGuard Backend

Standalone ASP.NET Core backend for AurqythGuard workforce operations. This repository is developed independently; no Flutter client is modified or integrated in this phase.

## Stack
- .NET 10 / ASP.NET Core Minimal API
- PostgreSQL 17, EF Core and Npgsql
- Domain / Application / Infrastructure / API projects
- JWT bearer access tokens, hashed rotating refresh tokens and persisted role/permission grants
- PBKDF2-SHA256 password hashing, one-time tenant-owner bootstrap and per-IP rate limits
- Attendance, QR, GPS geofence, schedule enforcement, offline batch sync and correction workflows
- Employee tasks, leave, visits/requests/expenses domain models, device registration, audit writer and notification outbox
- GitHub Actions audited restore, Release build and unit tests

## Development status
The development branch contains the backend foundation and selected workflows: tenant-owner bootstrap, tenant-scoped login, refresh/logout, employee/branch, attendance event and batch sync, QR issue/redeem, schedules, geofence, attendance corrections, leave, tasks, device registration and outbox persistence. Not every listed domain has a complete management API.

Open work includes MFA/TOTP, password recovery/invitations, payroll/documents, full visits and expense workflows, complete audit coverage, real notification provider delivery, versioned automated migrations, PostgreSQL integration/race tests, row-level security and deployment hardening. This branch is not production-ready.

The default notification sender is a safe logging adapter. It does not deliver push, email or SMS. Implement provider-specific adapters and configure credentials via a secret manager before enabling end-user notifications.

## Identity and workforce workflows

The API includes TOTP MFA enrollment/verification, single-use recovery codes, login lockout, invitation acceptance, generic password-reset requests and session revocation. It also exposes visits, expense approval, payroll publication, audit history and employee document upload/download. Documents are restricted to PDF/PNG/JPEG, size-limited and stored behind an abstraction; the default local provider is single-node only. Notifications are dispatched through a signed HTTPS webhook adapter with an idempotency key.

## Local development
1. Install the .NET 10 SDK and Docker.
2. Copy `.env.example` to `.env` and replace each placeholder with a unique secret. Never commit `.env`.
3. Start PostgreSQL with `docker compose up -d`.
4. Export the environment variables to the API process. Compose currently starts PostgreSQL only.
5. Run `dotnet restore AurqythGuard.sln`, `dotnet build AurqythGuard.sln -c Release` and `dotnet test AurqythGuard.sln -c Release`.
6. Run `dotnet run --project src/AurqythGuard.Api`.

The SQL script is mounted into PostgreSQL's `/docker-entrypoint-initdb.d` and runs only when a database volume is first initialized. For an existing volume, apply `src/AurqythGuard.Infrastructure/Persistence/Migrations/001_initial.sql` manually with `psql` after taking a backup.

## Bootstrap the first tenant owner
Configure `Bootstrap__EnrollmentKey` on the API server with at least 32 random bytes. Send it in the `X-Bootstrap-Key` header to `POST /api/v1/identity/bootstrap-owner`. The route is rate-limited, uses a PostgreSQL transaction advisory lock and closes permanently after the first tenant exists. Never put the enrollment key in a mobile app, source control or logs. After successful bootstrap, set `Bootstrap__Enabled=false`, remove the enrollment key from the host environment and restart the API. Bootstrap is rejected while disabled. Then sign in using tenant code, email and password.

See `docs/ARCHITECTURE.md`, `docs/SECURITY.md`, `docs/ROADMAP.md` and `docs/DEPLOYMENT.md`. Use HTTPS outside local development. Never commit signing keys, database passwords, raw refresh tokens, personal data or provider secrets.
