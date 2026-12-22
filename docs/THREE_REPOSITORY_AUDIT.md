# AurqythGuard — consolidated three-repository audit

**Audit date:** 22 December 2026  
**Scope:** React web frontend, ASP.NET Core/PostgreSQL backend, Flutter employee application.  
**Audit type:** Repository/static review, branch and PR topology review, API-contract review, CI evidence review. This is not a live penetration test, cloud-provider acceptance, or production deployment certification.

## 1. Executive summary

The three repositories have a sound architectural direction and meaningful automated coverage. The web client uses in-memory access tokens and an HttpOnly refresh-cookie flow; the backend has separate runtime database roles, tenant RLS, permission policies and branch-scope checks; the mobile app has secure token storage and an encrypted, ordered attendance outbox. The current feature branches also add PostgreSQL attendance replay tests, document malware scanning/retention and notification retry tests.

**The system is not yet one merged, releasable mainline.** The Flutter application exists on an open feature PR while its default branch contains only a README. Backend PR #56 is still a draft and contains the manager branch-scope, schedule lifecycle and document-retention additions. Two staging deployment PRs target feature branches rather than main. Android CI is green, but iOS and live provider acceptance remain outstanding.

### Mainline and PR evidence

| Repository | Default branch state | Feature/release branch state | Latest relevant CI |
|---|---|---|---|
| AurqythGuard-Frontend | `main` at `7c138eb`; application code present | PR #18 is a draft staging-container PR targeting `feature/razorpay-payment-checkout`, not main | [51055540479](https://github.com/abilashambattmukundan/AurqythGuard-Frontend/actions/runs/51055540479) — passed |
| AurqythGuard-backend | `main` at `e152e29`; backend/API and migrations 001–035 | PR #56 is draft, 72 commits ahead, 36 changed files; head `cd03f8d` | [51056404741](https://github.com/abilashambattmukundan/AurqythGuard-backend/actions/runs/51056404741) — passed |
| AurqythGuard-Flutter | `main` contains only README-level content; no Flutter CI runs on main | PR #2 is open, 453 commits ahead, 136 changed files; head `60c8c56` | [51054322265](https://github.com/abilashambattmukundan/AurqythGuard-Flutter/actions/runs/51054322265) — Android validation passed; iOS job skipped |

Backend PR #25 is also a draft staging configuration PR, but targets `feature/razorpay-payment-gateway`, not main. Do not treat either staging PR as a production deployment path until the final deployment changes are rebased onto the selected mainline and tested together.

## 2. Severity-ranked findings

### P1 — release blockers

#### AG-001 — Mobile application and backend mobile dependencies are not merged into mainline

**Affected:** Flutter PR #2; backend PR #56; all three applications at release level.

The Flutter default branch has only a README. The complete 136-file application is on PR #2 and is not merged. Backend PR #56 is also open and draft; it contains 72 commits and 36 changed files, including manager branch-scope/schedule lifecycle and employee document retention migration 038. The mobile traceability document itself states that manager schedule exception contracts are not available on backend main until PR #56 is merged.

**Risk:** A build from the three default branches does not represent the tested three-application system. The Android CI result for Flutter and the backend PR CI result cannot be represented as a mainline integration pass.

**Required action:** Review and merge the backend dependency first after final PR review; merge the Flutter app against the merged backend contract; run cross-repository tests against the resulting mainline SHAs. Review the 453-commit Flutter PR history and 72-commit backend PR history for provenance and unnecessary commits before merging.

Evidence: [Flutter PR #2](https://github.com/abilashambattmukundan/AurqythGuard-Flutter/pull/2), [Backend PR #56](https://github.com/abilashambattmukundan/AurqythGuard-backend/pull/56).

#### AG-002 — Release builds can explicitly enable mobile demo mode

**Affected:** Flutter `lib/core/config/app_config.dart`.

`validateRuntimeConfig()` returns immediately when `demoMode` is true, before enforcing the production HTTPS API URL. The demo interceptor then returns local sample responses and fake successful actions. The default is false, but a release build can still be compiled with `--dart-define=DEMO_MODE=true`. Existing tests cover HTTPS validation but do not test rejection of demo mode in a release build.

**Risk:** An incorrectly configured release artifact could appear to accept attendance or workflow actions while never contacting the real backend.

**Required action:** Fail startup/build validation when `kReleaseMode && demoMode`; add a release-mode regression test and a CI release-build configuration that explicitly sets demo mode false.

#### AG-003 — Existing soft-deleted employee documents are not assigned a retention deadline

**Affected:** Backend PR #56 migration 038 and retention worker.

Migration 038 adds nullable `retention_until`, but does not backfill it for rows already carrying `deleted_at`. The retention worker selects only rows with a non-null, expired `retention_until`. Any documents soft-deleted before migration 038 remain invisible to the purge worker indefinitely.

**Risk:** Previously deleted employee document blobs and metadata can be retained forever, contrary to the intended retention policy.

**Required action:** Add a migration backfill for existing soft-deleted rows using an explicitly approved legacy-retention rule (for example, a documented grace period from `deleted_at`), or produce a reviewed exception report and explicitly handle legacy rows. Add a PostgreSQL integration test proving pre-migration deleted rows are eventually purged. Do not silently choose a legal retention period without the data controller's approval.

#### AG-004 — Production Compose allows mandatory webhook settings to be empty and fails later at application startup

**Affected:** Backend PR #56 `.env.example`, `docker-compose.yml`, `Program.cs`.

Production startup requires a valid HTTPS `Notifications:WebhookUrl` and a 32+ character `Notifications:WebhookSecret`. However, Compose maps both with empty fallbacks (`:-`) and `.env.example` leaves both blank. `Bootstrap:Enabled` defaults to true in Compose while `Bootstrap:EnrollmentKey` also falls back to empty; production startup rejects an enabled bootstrap with an empty/placeholder key. `docker compose config --quiet` can therefore succeed while the API process later exits during production configuration validation.

**Risk:** Deployment preflight reports success but the API does not start when the operator follows the example file without supplying the webhook configuration.

**Required action:** Make Compose use required-variable expressions for both settings, or deliberately make the webhook optional with a documented, tested delivery-disabled mode. Keep CI populated with non-production test values. Add a negative Compose/preflight test for missing values.

### P2 — high-priority hardening and integration gaps

#### AG-005 — Frontend dependency audit is informational, not a blocking security gate

**Affected:** Frontend `.github/workflows/dependency-audit.yml`.

Both `npm audit --json` and `npm audit` are followed by `|| true`. The job uploads a report but succeeds regardless of high/critical vulnerabilities. It only runs manually or for selected dependency-file pull requests.

**Risk:** Vulnerable dependencies do not block a PR or release and the green status can be misread as a clean dependency audit.

**Required action:** Set an explicit severity threshold and fail the job above it; run on main and dependency-changing PRs. Record accepted exceptions with owner and expiry. Add secret scanning and SAST/code scanning to the required checks.

#### AG-006 — Manager-only Flutter routes are not included in the route-module gate

**Affected:** Flutter `lib/features/shell/app_shell.dart`.

The `routeModules` map includes employee routes but not `/manager-dashboard`, `/manager-approvals`, `/manager-workforce`, `/manager-assignments`, `/manager-schedules` or `/manager-schedule-exceptions`. For these routes, `requiredModule` is null and `hasAccess` becomes true. Backend authorization remains authoritative, so this is not evidence of a backend data leak, but direct navigation can expose manager UI to non-manager users and create confusing 403 experiences.

**Required action:** Map every manager route to a server-provided manager module/permission and add route-gate tests for employee, manager and unauthorized roles. Keep backend permission checks unchanged.

#### AG-007 — iOS and release-artifact validation are not part of the current required mobile CI

**Affected:** Flutter `.github/workflows/flutter-validation.yml`.

The iOS job runs only when repository variable `ENABLE_IOS_CI=true`; the latest successful run skipped it. The required Android job builds a debug APK with `DEMO_MODE=true`, not a production release artifact. There is no demonstrated signed Android/iOS release pipeline in the audited branch.

**Risk:** Android debug success does not validate production release flags, iOS compilation, Firebase/APNs integration, signing or store distribution.

**Required action:** Add a dedicated release-validation workflow: demo mode false, HTTPS API URL, Android release build/signing validation, iOS simulator build and an organisation-owned signing/distribution pipeline. Keep signing credentials in GitHub environment secrets or an external secret manager.

#### AG-008 — Mobile notification interaction and provider acceptance are incomplete

**Affected:** Flutter push registration and backend notification adapter.

The mobile app registers FCM tokens and displays foreground messages. The current client does not wire an `onMessageOpenedApp`/initial-message navigation flow. The backend sender is a provider-neutral signed webhook adapter, not a direct FCM/APNs/email/SMS provider implementation. The runbook correctly states that real provider credentials and a trusted receiver are external requirements.

**Risk:** Delivery, token invalidation, notification tap navigation, background handling and provider retries are not proven end-to-end.

**Required action:** Implement notification-open routing, test foreground/background/terminated states on physical devices, and complete provider receiver idempotency, invalid-token revocation, retry/dead-letter and delivery-receipt acceptance tests.

#### AG-009 — Retention worker purge path lacks an end-to-end expired-row deletion test

**Affected:** Backend retention worker and tests.

Current tests cover soft-delete deadline semantics and confirm the blob remains before expiry. They do not exercise an expired row through the worker, including blob deletion, metadata deletion, retry after blob deletion/DB failure, and worker RLS behavior under the actual worker connection.

**Required action:** Add PostgreSQL-backed worker integration tests for expired and not-yet-expired rows, blob-delete failure, repeated runs, and multiple worker instances.

#### AG-010 — Azure Blob container provisioning is performed by the runtime adapter

**Affected:** Backend `AzureBlobEmployeeDocumentStorage`.

The adapter calls `CreateIfNotExistsAsync` during uploads. This means the runtime identity may need container-creation permissions, broader than an application identity that only needs blob read/write/delete in a pre-provisioned private container.

**Required action:** Provision the private container through infrastructure deployment and remove container creation from the request path. Use a managed identity and least-privilege data-plane role scoped to that container.

#### AG-011 — Readiness health check does not validate the full runtime dependency set

**Affected:** Backend `Program.cs`.

The configured readiness check verifies the primary `AppDbContext` database. It does not establish that the worker/platform connections, Azure Blob, ClamAV, or notification receiver are available. Some failures are intentionally fail-closed at request time, but the health status can still be green while document scanning or background delivery is unavailable.

**Required action:** Add separately classified readiness/liveness checks and worker-health telemetry. Avoid making an external webhook outage take down all API readiness if the product can safely queue notifications; expose degraded dependency status instead.

#### AG-012 — Frontend Entra configuration example is incomplete

**Affected:** Frontend `.env.example`.

The code requires `VITE_ENTRA_API_SCOPE` for MSAL API access, and README documentation mentions it, but the example environment file does not include it.

**Required action:** Add the variable with a non-secret placeholder and document the exact delegated API scope format.

#### AG-013 — Cross-repository documentation has stale or contradictory integration references

**Affected:** Frontend README and API inventory; Flutter traceability docs.

- Frontend README still lists several workflows as not end-to-end even though the current main branch contains their UI/API adapters and corresponding backend workflows (including CRM, customer, reports, investigations and notifications). Reconcile claims against the current API contract.
- `frontend-api-inventory.txt` contains a machine-specific Windows path (`C:\Users\HP\Downloads\guard\...`) and should be regenerated with repository-relative paths or removed.
- Flutter `docs/FEATURE_TRACEABILITY.md` references the old backend branch `feature/flutter-mobile-api-completion`, while `docs/MOBILE_API_GAPS.md` correctly points to backend PR #56. Consolidate the source of truth and update the traceability matrix.

**Required action:** Maintain one generated, versioned contract inventory with repository SHAs, route owners and test references.

#### AG-014 — The offline attendance envelope authenticates payload bytes but not all queue metadata

**Affected:** Flutter attendance outbox.

AES-GCM protects the JSON payload, but the SQLite `event` and `idempotency_key` columns are stored outside the authenticated envelope. Local database tampering could alter those values without triggering GCM authentication failure. The server still validates the request and enforces idempotency, but the event metadata is not cryptographically bound to the ciphertext.

**Required action:** Include event type and idempotency key as AES-GCM associated data (AAD), or put them inside the authenticated payload and verify they match the indexed columns before replay. Add metadata-tampering tests.

#### AG-015 — Frontend E2E coverage is narrower than the application surface

**Affected:** Frontend CI.

The browser E2E workflow runs company onboarding coverage. Most other workflows have unit/adapter/policy tests, but there is no equivalent browser-level smoke suite for employee self-service, HR, customer portal, investigations, reporting and platform administration.

**Required action:** Add a small role-based browser smoke matrix against deterministic test fixtures and a deployed-backend contract environment. Prioritize login/session refresh, tenant switching/isolation, employee self-service, document download, manager approvals and customer verification.

#### AG-016 — Backend staging deployment PR is not based on main

**Affected:** Backend PR #25 and Frontend PR #18.

Both open staging PRs target feature branches rather than main. They do not constitute a deployable mainline release path.

**Required action:** After the final backend/frontend integration branch is selected, rebase or recreate deployment changes on main and run the complete container/Compose checks on those exact release commits. Close superseded staging PRs after confirming their changes are incorporated.

## 3. Controls verified

The following controls were found in the inspected code and/or validated by CI. Their presence does not replace production acceptance:

- **Web:** access token held in memory; refresh token handled as an HttpOnly cookie; centralized Axios client; Zod session validation; static PWA precache with API navigation fallback denied; UI permissions are not treated as backend authorization.
- **Backend:** production configuration validation for Entra, JWT, CORS, trusted proxies and separate PostgreSQL runtime roles; tenant RLS migrations; branch-scope resolver and permission policies; audit writer; PostgreSQL backup/restore CI; notification outbox with stable idempotency; ClamAV fail-closed scanning; Azure Blob private-access configuration; retention worker restricted by RLS.
- **Mobile:** platform secure storage for tokens; rotating refresh-token flow; release HTTPS URL validation; AES-256-GCM payload encryption; SQLite transactional outbox; ordered replay and server idempotency; location requested for explicit employee actions rather than continuous background tracking.
- **Automated evidence:** frontend main validation passed; backend PR #56 final-head CI passed Release build, complete tests, migrations through 038, PostgreSQL backup/restore, container build and Compose validation; Flutter PR #2 Android analysis/tests/debug build passed.

## 4. Cross-application contract and release matrix

| Workflow | Web | Backend main | Backend PR #56 | Flutter PR #2 | Release conclusion |
|---|---|---|---|---|---|
| Employee authentication/session | Present | Present | Present | Present | Contract tests pass; deployed identity provider acceptance remains |
| Attendance and offline replay | Present | Present | PostgreSQL replay tests present | Encrypted SQLite outbox present | Automated replay/idempotency tests pass; physical-device offline acceptance remains |
| Manager branch scope/schedule exceptions | Web workflow present | Earlier contract only | Added and tested | Manager screens present | Do not release until backend PR #56 is merged/deployed and paired contract is tested |
| Employee documents | Present | Earlier storage adapter | Azure/ClamAV/retention added | Download/acknowledgement present | Live Azure/ClamAV and retention-expiry acceptance remain |
| Notifications | Inbox/preferences | Outbox + webhook | Retry tests added | FCM token registration/foreground display | Real provider, background/tap and delivery-receipt acceptance remain |
| Payroll | HR/payroll UI | Payroll records and PDF summary | No statutory payroll claim | Payslip view | Statutory payroll/tax compliance is not established by this audit |
| Investigations | Governance UI | Lifecycle/governance APIs | Branch scope regression coverage | Employee-facing response workflows are limited | Human-reviewed workflow only; no automated fraud score or legal determination |
| Deployment | Web staging PR targets feature branch | Backend staging PR targets feature branch | Compose and API CI pass | No production release pipeline verified | No production deployment certified |

## 5. Consolidated remediation order

1. **Release branch governance:** agree the exact release SHAs; review/squash PR history; merge backend PR #56 and Flutter PR #2 in dependency order; rebase deployment PRs onto main.
2. **Mobile production safety:** reject demo mode in release; add manager route gating; authenticate queue metadata with AES-GCM AAD; run iOS and release-mode CI.
3. **Document retention:** backfill legacy soft-deleted documents; test real expiry purge and retry; provision Azure container outside the API runtime.
4. **Deployment preflight:** make mandatory webhook configuration fail fast in Compose; add dependency health and worker telemetry; pin ClamAV image digest.
5. **Security CI:** make npm audit blocking at an agreed threshold; add SAST, secret scanning and container image scanning.
6. **Cross-app contracts:** update the traceability inventory and add role-based E2E tests across web/mobile/backend.
7. **External acceptance:** validate Entra, Azure, ClamAV EICAR, notification receiver, FCM/APNs, TLS, DNS, backups/restore and monitoring with organisation-owned credentials.

## 6. Acceptance boundary

**Not established by repository CI:** live Entra tenant configuration, Azure account permissions and private networking, ClamAV signature currency/EICAR test in the production-like network, notification receiver durability and provider delivery, Firebase/APNs physical-device delivery, production TLS/DNS, real secret-manager configuration, mobile store signing, load testing and independent penetration testing.

The repositories should be considered **engineering-CI validated, but not production accepted**, until the P1 findings are closed and the external acceptance evidence is attached to the release record.
