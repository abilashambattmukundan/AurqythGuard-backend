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
1. Apply the ordered PostgreSQL migrations to each operator-managed database and verify RLS policies, grants, migration state, backups and restore. CI validates migrations 001–027 and selected tenant-isolation cases on disposable PostgreSQL; it does not upgrade an existing production database.
2. Complete the remaining PostgreSQL race/concurrency tests for MFA recovery, invitation acceptance, QR redemption, attendance sync, onboarding approval and payroll/expense transitions.
3. Configure Razorpay Test Mode credentials and webhook secret, then validate real successful/failed test transactions and webhook reconciliation. CI does not use merchant credentials or prove a real provider transaction.
4. Configure real FCM/APNs/email/SMS providers and delivery receipts behind the signed notification webhook adapter.
5. Replace local document storage for multi-node use with private object storage, malware scanning, retention/deletion controls and encrypted backups.
6. Extend privileged-mutation, authentication/security and administrative-read audit coverage.
7. Publish/version OpenAPI and complete paired React and Flutter API contract/E2E validation.
8. Provision production secrets/KMS, shared encrypted Data Protection keys, TLS/proxy, backups, monitoring, restore drills, load tests and independent penetration testing.

See [docs/ROADMAP.md](docs/ROADMAP.md) and [docs/SECURITY.md](docs/SECURITY.md). The repository must not be described as production-ready until these gates are completed and verified.

## Local development

1. Install the .NET 10 SDK and Docker.
2. Copy `.env.example` to `.env` and replace all placeholders with unique secrets. Never commit `.env`.
3. Start PostgreSQL with `docker compose up -d`.
4. Apply the ordered SQL migrations and provision the three least-privilege runtime roles exactly as described in [docs/DEPLOYMENT.md](docs/DEPLOYMENT.md).
5. Run:

```bash
dotnet restore AurqythGuard.sln
dotnet build AurqythGuard.sln -c Release
dotnet test AurqythGuard.sln -c Release
dotnet run --project src/AurqythGuard.Api
```

The schema is maintained as ordered SQL migration files, not an automatically tracked EF migration runner. Fresh-volume initialization applies migrations 001–018; migrations 019–027 and upgrades to existing databases require a deliberate schema-owner procedure, backup and migration-state verification.

## Notification delivery

The default sender is a logging adapter and does not deliver end-user push, email or SMS. The webhook adapter requires a trusted receiver that verifies HMAC signatures, handles provider credentials, deduplicates idempotency keys and reports delivery outcomes. Store all provider credentials in a secret manager, never in source control.

## Mobile application boundary

The Flutter client is maintained separately in the AurqythGuard-Flutter repository. This backend PR adds server-side API contracts only; Flutter integration and paired client/API release validation remain separate work.
