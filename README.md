# AurqythGuard Backend

ASP.NET Core API for AurqythGuard workforce operations. This repository is maintained independently from the Flutter client.

## Stack

- .NET 10 / ASP.NET Core Minimal API
- PostgreSQL 17, EF Core and Npgsql
- Domain / Application / Infrastructure / API projects
- JWT access tokens and hashed rotating refresh sessions
- PBKDF2-SHA256 password hashing, tenant-owner bootstrap, MFA and permission grants
- Attendance, QR, GPS geofence, schedules, offline batch sync and correction workflows
- Employee tasks, visits, leave, expenses, payroll records, employee documents and audit history
- Employee-scoped CRM lead follow-ups, route/campaign/report work records, support tickets, onboarding, schedule views, privacy preferences, document acknowledgements and notification inbox
- Expiring email possession verification, visit evidence upload/download, reimbursement views and employee payslip PDF output
- Notification outbox and signed HTTPS webhook adapter

## Implemented API capabilities

The current API includes tenant bootstrap and identity/session workflows; employee and branch management; attendance events, offline sync, QR redemption and correction review; schedules and geofences; tasks, visits, leave, expenses and payroll record publication; employee document upload/list/download; device registration; notification outbox dispatch; dashboard and audit endpoints.

The exact routes and access policies are documented in [docs/API_ENDPOINTS.md](docs/API_ENDPOINTS.md). Not every domain model or UI concept is a complete business workflow. In particular, payroll records do not constitute a statutory payroll engine, and a webhook adapter does not constitute configured push/email/SMS delivery.

## Known product and production gaps

The mobile API now provides an employee-scoped foundation for assigned CRM leads/follow-ups, email possession OTP, route/territory/campaign records, daily reports, support requests, onboarding records, schedule and attendance exception views, privacy preferences, notification inbox, visit evidence, reimbursement views, payslip PDF output and document-version acknowledgements. These are not equivalent to a complete CRM customer master, geospatial route optimizer, SMS/WhatsApp/QR identity verification, native FCM/APNs delivery, certified electronic signatures, statutory payroll engine, document retention/legal hold, analytics warehouse, fraud investigation suite, or full HR lifecycle. Those remain product gaps and must not be represented as complete.

Production release gates remain open:
1. PostgreSQL row-level security and adversarial tenant-isolation tests.
2. Versioned automated database migrations and tested upgrades/rollback.
3. Private multi-node object storage, malware scanning, retention and deletion controls.
4. Configured real notification providers and delivery receipts.
5. Complete privileged-mutation and identity/security audit coverage.
6. PostgreSQL race/concurrency tests for security tokens, QR, approvals and payroll.
7. Production secrets/KMS, shared encrypted Data Protection keys, TLS/proxy, backups and restore drills.
8. Monitoring, load testing, penetration testing and validation against a deployed environment.

See [docs/ROADMAP.md](docs/ROADMAP.md) and [docs/SECURITY.md](docs/SECURITY.md). The repository must not be described as production-ready until these gates are completed and verified.

## Local development

1. Install the .NET 10 SDK and Docker.
2. Copy `.env.example` to `.env` and replace all placeholders with unique secrets. Never commit `.env`.
3. Start PostgreSQL with `docker compose up -d`.
4. Apply the initial schema to a new database as described in [docs/DEPLOYMENT.md](docs/DEPLOYMENT.md).
5. Run:

```bash
dotnet restore AurqythGuard.sln
dotnet build AurqythGuard.sln -c Release
dotnet test AurqythGuard.sln -c Release
dotnet run --project src/AurqythGuard.Api
```

Fresh Docker volumes apply SQL scripts 001 through 005 in order. Existing PostgreSQL volumes do not rerun entrypoint scripts: take a verified backup, then apply the additive 002, 003, 004 and 005 scripts in order using the deployment runbook. This SQL-script approach is still not a fully automated versioned migration/rollback system.

## Notification delivery

The default sender is a logging adapter and does not deliver end-user push, email or SMS. The webhook adapter requires a trusted receiver that verifies HMAC signatures, handles provider credentials, deduplicates idempotency keys and reports delivery outcomes. Store all provider credentials in a secret manager, never in source control.

## Mobile application boundary

The Flutter client is maintained in the separate AurqythGuard-Flutter repository. Keep its mobile API contract and release checks synchronized with this backend branch; do not merge either branch until both repositories' CI and integration checks pass.
