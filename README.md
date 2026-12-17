# AurqythGuard Backend

Standalone ASP.NET Core backend for AurqythGuard workforce operations.

> Backend-only implementation. The Flutter client is not modified or integrated in this phase.

## Stack
- .NET 10 / ASP.NET Core Web API
- PostgreSQL and Entity Framework Core
- Clean Architecture, feature-oriented application services
- JWT bearer authentication and rotating refresh tokens
- Role- and permission-based authorization
- OpenAPI, health checks, structured logging and validation
- xUnit tests

## Domains
Identity and access, tenants and branches, employees, shifts and work policies, attendance, QR challenges, location evidence, visits, tasks, leave and requests, expenses, payroll documents, notifications, audit, reporting and device registrations.

## Development status
Initial repository scaffold. Implementation and CI are being added on the development branch. This repository is not production-ready until tests, migrations, security review and deployment verification pass.

## Local development
Install the .NET 10 SDK and Docker. Start PostgreSQL with `docker compose up -d`, then run `dotnet restore`, `dotnet test` and `dotnet run --project src/AurqythGuard.Api`.

Read `docs/ARCHITECTURE.md` and `docs/SECURITY.md`.

Never commit signing keys, database passwords, production connection strings or provider secrets.