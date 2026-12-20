# API endpoint reference

Base path: `/api/v1`. Authentication uses short-lived JWT bearer access tokens. The refresh token is an HttpOnly cookie scoped to `/api/v1/identity`; login/refresh rotate it and logout revokes it. Tenant and permission policies are enforced server-side.

| Area | Method | Route | Access |
|---|---|---|---|
| Health | GET | /health | Public |
| Bootstrap | POST | /identity/bootstrap-owner | Public + bootstrap key/rate limit |
| Authentication | POST | /identity/login | Public + rate limit; tenant code/email/password and optional MFA code |
| Authentication | POST | /identity/refresh | Public + rate limit + refresh cookie |
| Authentication | POST | /identity/logout | Authenticated; revokes refresh cookie |
| Identity | GET | /identity/me | Authenticated; full web session profile |
| MFA | POST | /identity/mfa/enroll | Authenticated |
| MFA | POST | /identity/mfa/confirm | Authenticated |
| MFA | POST | /identity/mfa/disable | Authenticated + current TOTP/recovery code |
| MFA | POST | /identity/mfa/recovery-codes | Authenticated + current TOTP/recovery code |
| Recovery | POST | /identity/password-reset/request | Public + rate limit; generic response |
| Recovery | POST | /identity/password-reset/complete | Public + rate limit + one-time token |
| Invitations | POST | /employees/{employeeId}/invitations | employee.manage |
| Invitations | POST | /identity/invitations/accept | Public + rate limit + one-time token |
| Organization | POST/GET | /branches | branch.manage |
| Organization | POST/GET | /employees | employee.manage / employee.read |
| Attendance | POST | /attendance/events | attendance.record |
| Attendance | POST | /attendance/sync | attendance.record |
| Attendance | GET | /attendance | attendance.review |
| Attendance | GET | /attendance/me | Authenticated self |
| Attendance | POST | /attendance/qr-challenges | attendance.qr.issue |
| Attendance | POST | /attendance/qr-redeem | attendance.record |
| Attendance | POST | /attendance/corrections | Authenticated self |
| Attendance | GET | /attendance/corrections | attendance.review |
| Attendance | GET | /attendance/corrections/me | Authenticated self |
| Attendance | POST | /attendance/corrections/{correctionId}/review | attendance.review |
| Schedules | POST/GET | /schedules | schedule.manage |
| Schedules | GET | /employees/{employeeId}/schedules | employee.read |
| Geofence | POST/GET | /geofences | branch.manage |
| Geofence | POST | /branches/geofences | branch.manage |
| Geofence | GET | /branches/{branchId}/geofence | branch.manage |
| Location | GET | /locations/live | employee.read; latest GPS attendance point per employee, previous 12 hours |
| Location | GET | /locations/heatmap | employee.read; rounded-coordinate aggregates, 5–1440 minute window |
| Tasks | POST/GET | /tasks | task.manage |
| Tasks | GET | /tasks/me | Authenticated self |
| Tasks | PATCH | /tasks/{taskId}/status | Authenticated owner |
| Leave | POST | /leave | Authenticated self |
| Leave | GET | /leave | leave.review |
| Leave | GET | /leave/me | Authenticated self |
| Leave | POST | /leave/{leaveId}/review | leave.review |
| Visits | POST/GET | /visits | visit.manage |
| Visits | GET | /visits/me | Authenticated self |
| Visits | PATCH | /visits/{visitId} | Authenticated owner |
| Expenses | POST | /expenses | Authenticated self |
| Expenses | GET | /expenses | expense.manage |
| Expenses | GET | /expenses/me | Authenticated self |
| Expenses | POST | /expenses/{expenseId}/review | expense.manage |
| Payroll | POST/GET | /payroll | payroll.manage |
| Payroll | POST | /payroll/{payrollId}/publish | payroll.manage |
| Payroll | GET | /payroll/me | Authenticated self |
| Documents | POST | /employees/{employeeId}/documents | employee.manage |
| Documents | GET | /employees/{employeeId}/documents | employee.read |
| Documents | GET | /documents/me | Authenticated self |
| Documents | GET | /documents/{documentId} | Authenticated owner/employee.read |
| Documents | DELETE | /documents/{documentId} | employee.manage |
| Devices | POST | /devices | Authenticated self |
| Devices | GET | /devices | employee.read |
| Devices | DELETE | /devices/{deviceId} | Authenticated self |
| Audit | GET | /audit | audit.read |
| Dashboard | GET | /dashboard/overview | Authenticated; employee-read or own-employee scope |
| Reports | GET | /reports/overview | reports.read; optional from/to/branchId |
| Reports | GET | /reports/attendance | reports.read; daily and event/status aggregates |
| Reports | GET | /reports/crm | reports.read; lead status, source and consent aggregates |
| Reports | GET | /reports/visits | reports.read; visit-state aggregates |
| CSV exports | GET | /exports/attendance.csv | reports.export; audited; maximum 50,000 rows |
| CSV exports | GET | /exports/employees.csv | reports.export; audited; excludes email and phone |
| CSV exports | GET | /exports/crm-leads.csv | reports.export; audited; excludes contact email and phone |
| CSV exports | GET | /exports/visits.csv | reports.export; audited |
| CSV exports | GET | /exports/expenses.csv | reports.export; audited |

## Important behavior

- Browser clients send `X-Client-Type: web`; their refresh token is returned only in an HttpOnly cookie and the JSON refresh-token fields are null. Native clients that do not send this header retain the existing JSON refresh-token contract. HTTPS web requests use SameSite=None/Secure; local HTTP uses SameSite=Lax.
- Configure `Cors:AllowedOrigins` with exact frontend origins. Credentials are enabled only for configured origins.
- Identity profile resolves user, employee, tenant, branch, normalized frontend role and effective permission claims.
- Public recovery responses do not reveal whether an account exists. Password-reset and invitation tokens are stored as hashes, expire and are consumed atomically; password reset revokes refresh sessions.
- TOTP MFA secrets are protected with ASP.NET Core Data Protection. Recovery codes are returned once and stored as hashes.
- Offline attendance sync accepts 1–50 events and returns per-event accepted/duplicate/rejected results.
- Location live data is derived from recent GPS attendance events; the heatmap aggregates rounded coordinates. It is not a continuous GPS tracking feed.
- Employee document uploads accept PDF, PNG and JPEG only, verify file signatures and enforce a 25 MB maximum. The default filesystem provider is single-node only.
- Notification delivery posts signed JSON to the configured HTTPS webhook. The receiver must verify HMAC-SHA256 and deduplicate the Idempotency-Key header.
- All self-service data routes filter by authenticated tenant and employee. PostgreSQL RLS is not yet enabled.

This is a hand-maintained route list, not a generated OpenAPI document. Request/response schemas are defined in `src/AurqythGuard.Api/Api/Contracts.cs`.

- Reporting and CSV export date filters use UTC calendar dates, default to the current month, and reject ranges longer than 366 calendar days. An optional branchId must belong to the authenticated tenant.
- Reporting and export access is separated: reports.read permits aggregates; reports.export permits row-level CSV exports. CSV exports are capped at 50,000 rows, include spreadsheet-formula injection protection, and create an audit entry. Employee and CRM exports intentionally omit direct contact email and phone fields.



## Public tenant onboarding

| Method | Route | Access | Purpose |
| --- | --- | --- | --- |
| GET | `/api/v1/onboarding/plans` | Public + rate limited | Active plans and public pricing/limits only |
| POST | `/api/v1/onboarding/companies` | Public + rate limited | Submit an application; requires an `Idempotency-Key` header |
| POST | `/api/v1/onboarding/applications/{applicationId}/verify-owner` | Entra API access token with `access_as_user` scope | Bind the application to the authenticated Entra identity; token email must match the submitted owner email |
| GET | `/api/v1/platform/onboarding/applications` | Platform admin | Paginated application queue; optional status/page/pageSize |
| POST | `/api/v1/platform/onboarding/applications/{applicationId}/approve` | Platform admin | Atomically provision tenant, branch, Entra-linked owner, owner role/permissions and subscription |
| POST | `/api/v1/platform/onboarding/applications/{applicationId}/reject` | Platform admin | Reject a pending application with a reason |

Public applications never accept passwords or caller-supplied Entra object IDs. The owner must authenticate with Microsoft Entra and match the application email before a platform administrator can approve it. Approval uses the platform database role and a single transaction; the application state and tenant provisioning either commit together or roll back together. The onboarding application table is global platform data protected by a platform-role-only RLS policy.

## Platform tenant and subscription administration

These routes require a Microsoft Entra access token for the API with the `access_as_user` scope. The Entra `oid` must also appear in the server-side `PlatformAdmin:EntraObjectIds` allowlist. An ordinary Entra administrator login is not sufficient.

| Method | Route | Purpose |
| --- | --- | --- |
| GET | `/api/v1/platform/subscription-plans` | List subscription plans and limits |
| POST | `/api/v1/platform/subscription-plans` | Create a plan |
| POST | `/api/v1/platform/tenants` | Provision a tenant, branch, Entra-linked owner and trial subscription |
| PATCH | `/api/v1/platform/subscription-plans/{planId}` | Update pricing, limits, features or active state |
| GET | `/api/v1/platform/tenants` | Search and page through tenants with usage and subscription summary |
| GET | `/api/v1/platform/usage` | Platform admin | Tenant employee/branch usage and subscription plan capacity utilization |
| GET | `/api/v1/platform/tenants/{tenantId}` | Tenant, branch, employee and subscription detail |
| POST | `/api/v1/platform/tenants/{tenantId}/subscription` | Assign a plan and start a trial or paid period |
| PATCH | `/api/v1/platform/tenants/{tenantId}/subscription` | Activate, mark past due, suspend, cancel, expire or change plan |
| GET | `/api/v1/platform/audit` | Read platform-administration audit history |
| GET | `/api/v1/subscription/me` | Read the authenticated tenant's plan, status and current usage |

Tenant API access is gated by subscription state and period dates. Trial and active subscriptions are allowed until their respective end dates; past-due subscriptions remain allowed only through the configured grace period. Suspended, cancelled, expired or missing subscriptions are blocked. Branch and active-employee creation checks the plan limits.

The initial one-time `/api/v1/identity/bootstrap-owner` request also requires `EntraTenantId` and `EntraObjectId`; the owner is linked to that verified directory identity and does not receive an application password. The platform tenant-provisioning route creates subsequent tenant owners the same way.\n\nThe included plans are starter defaults and must be reviewed before commercial use. Payment collection, invoicing, tax calculation, provider webhooks and automated recurring billing are not implemented by these endpoints; external billing references can be stored for a future payment-provider integration.


## Platform billing and tenant invoices (migration 024)

Platform routes require the Entra-backed `platform-admin` policy:

- `GET /api/v1/platform/billing/invoices?tenantId=&status=&page=&pageSize=` — paginated cross-tenant invoice register.
- `POST /api/v1/platform/billing/invoices` — issue an invoice from the selected tenant subscription. Body: `{ "tenantId": "...", "subscriptionId": null, "dueDays": 14, "taxAmount": 0, "idempotencyKey": "client-generated-unique-value" }`. The API snapshots the plan price and currency, applies the explicitly supplied tax amount, and stores a SHA-256 idempotency hash. Replays with the same key return the original invoice; reuse for another tenant/subscription conflicts.
- `GET /api/v1/platform/billing/invoices/{invoiceId}` — invoice detail and outstanding balance.
- `POST /api/v1/platform/billing/invoices/{invoiceId}/void` — void an unpaid invoice. Invoices with captured payments cannot be voided; refunds/credit notes require a separate workflow.

Tenant routes require the `tenant.manage` permission:

- `GET /api/v1/billing/invoices?page=&pageSize=` — invoices belonging to the caller's tenant only.
- `GET /api/v1/billing/invoices/{invoiceId}` — tenant-scoped invoice detail.

Migration `024_platform_billing_invoice_ledger.sql` adds immutable invoice price snapshots and a provider-neutral payment ledger. Tenant API access is read-only for invoices; payment rows are restricted to the separately credentialed platform role. This increment does **not** integrate a payment gateway, accept payment confirmations, calculate GST, or issue legally compliant tax invoices. Payment capture must only be recorded by a future verified provider webhook after signature, amount, currency, invoice and idempotency checks.
