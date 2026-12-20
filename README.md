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
- Employee-scoped mobile self-service APIs for schedules, attendance exceptions, requests, CRM follow-ups, visit/expense evidence, privacy preferences, document acknowledgements and protected push-token registration
- Notification outbox and signed HTTPS webhook adapter

## Implemented API capabilities

The current API includes tenant bootstrap and identity/session workflows; employee and branch management; attendance events, offline sync, QR redemption and correction review; schedules and geofences; tasks, visits, leave, expenses and payroll record publication; employee document upload/list/download; device registration; notification outbox dispatch; dashboard and audit endpoints.

The exact routes and access policies are documented in [docs/API_ENDPOINTS.md](docs/API_ENDPOINTS.md). Not every domain model or UI concept is a complete business workflow. In particular, payroll records do not constitute a statutory payroll engine, and a webhook adapter does not constitute configured push/email/SMS delivery.

## Known product and production gaps

The employee mobile API now provides a tenant- and employee-scoped self-service foundation for assigned CRM lead follow-ups, email possession OTP, route/territory/campaign/report work records, support and onboarding requests, schedule and attendance exception views, privacy preferences, notification publishing, visit/expense evidence, published payslip PDF output, document-version acknowledgements and protected push-token registration. These foundations are not a complete CRM customer master, geospatial route optimizer, legal-identity verification, native FCM/APNs delivery pipeline, certified electronic signature service, statutory payroll engine, document retention/legal-hold system, analytics warehouse, fraud investigation suite or full HR lifecycle.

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

The initial SQL script is not a versioned migration system. Existing databases require a backup and a deliberate schema-upgrade procedure.

## Notification delivery

The default sender is a logging adapter and does not deliver end-user push, email or SMS. The webhook adapter requires a trusted receiver that verifies HMAC signatures, handles provider credentials, deduplicates idempotency keys and reports delivery outcomes. Store all provider credentials in a secret manager, never in source control.

## Mobile application boundary

The Flutter client is maintained separately in the AurqythGuard-Flutter repository. This backend PR adds server-side API contracts only; Flutter integration and paired client/API release validation remain separate work.
