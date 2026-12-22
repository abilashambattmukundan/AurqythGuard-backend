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
| Identity sessions | GET | /identity/sessions | Authenticated self; latest 100 refresh sessions with safe device/network metadata only |
| Identity sessions | DELETE | /identity/sessions/{sessionId} | Authenticated self; revoke one owned session |
| Identity sessions | POST | /identity/sessions/revoke-all | Authenticated self; atomically revoke all active refresh sessions |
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
| Schedule exceptions | GET | /schedule-exceptions | schedule.manage |
| Schedule exceptions | POST | /schedule-exceptions | schedule.manage; creates Pending review item |
| Schedule exceptions | PUT | /schedule-exceptions/{exceptionId} | schedule.manage; Pending only |
| Schedule exceptions | POST | /schedule-exceptions/{exceptionId}/review | schedule.manage; approve/reject Pending item |
| Schedule exceptions | POST | /schedule-exceptions/{exceptionId}/cancel | schedule.manage; cancel Pending or Approved item |
| Schedules | GET | /employees/{employeeId}/schedules | employee.read |
| Geofence | POST/GET | /geofences | branch.manage |
| Geofence | POST | /branches/geofences | branch.manage |
| Geofence alerts | PATCH | /branches/{branchId}/geofence/alert-policy | branch.manage; configure breach distance and cooldown |
| Geofence alerts | GET | /geofences/alerts | attendance.review; branch-scoped alert queue |
| Geofence alerts | POST | /geofences/alerts/{alertId}/acknowledge, /resolve | attendance.review; audited human acknowledgement/resolution |
| Investigation risk signals | GET/POST | /support/investigations/{investigationId}/risk-signals | support.investigate; factual signals are manually recorded and reviewed |
| Investigation risk signals | PATCH | /support/investigations/{investigationId}/risk-signals/{signalId}/review | support.investigate; acknowledge, dismiss or resolve with a review note |
| Employee explanations | POST | /support/investigations/{investigationId}/explanation-requests | support.investigate; branch-matched employee and due date |
| Employee explanations | GET/POST | /support/investigation-explanations/me, /{requestId}/response | Authenticated employee self; employee-scoped response |
| Customer confirmations | POST | /support/investigations/{investigationId}/customer-confirmations | support.investigate; tenant customer and due date |
| Customer confirmations | GET/POST | /customer/investigation-confirmations, /{requestId}/response | customer-portal; customer-owned confirmation |
| Investigation appeals | POST | /support/investigations/{investigationId}/appeals | Authenticated employee self; appeal must reference a finding in the same investigation |
| Investigation appeals | GET | /support/investigations/{investigationId}/appeals | support.investigate; branch-scoped review queue |
| Investigation appeals | POST | /support/investigation-appeals/{appealId}/review | support.investigate; accept/reject with reason |
| Investigation appeals | GET | /support/investigation-appeals/me | Authenticated employee self; own appeal history |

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
| Customer portal | GET | /customer/profile, /customer/visits, /customer/locations, /customer/summary | customer-portal |
| Customer portal | PATCH | /customer/profile/contact | customer-portal |
| Customer visit verification | POST | /customer/visits/{visitId}/verification/otp | customer-portal + rate limit |
| Customer visit verification | POST | /customer/visits/{visitId}/verification/confirm-otp | customer-portal + rate limit |
| Customer visit verification | POST | /customer/visits/{visitId}/verification/confirm-qr | customer-portal + QR rate limit |
| Customer visit response | POST/GET | /customer/visits/{visitId}/reject, /feedback, /report, /responses | customer-portal |
| Expenses | POST | /expenses | Authenticated self |
| Expenses | GET | /expenses | expense.manage |
| Expenses | GET | /expenses/me | Authenticated self |
| Expenses | POST | /expenses/{expenseId}/review | expense.manage |
| Payroll | GET/POST | /payroll | payroll.manage |
| Payroll structures | GET/POST | /payroll/salary-structures | payroll.structure.manage; effective-dated versioned structures and employee overrides |
| Payroll structures | POST | /payroll/salary-structures/{structureId}/deactivate | payroll.structure.manage |
| Payroll tax | GET/POST | /payroll/tax-configurations | payroll.tax.manage; branch statutory configuration |
| Payroll tax | POST | /payroll/tax-configurations/{configurationId}/deactivate | payroll.tax.manage |
| Payroll | POST | /payroll/calculate | payroll.manage; immutable calculation snapshot |
| Payroll | POST | /payroll/{payrollId}/publish | payroll.manage; concurrency-safe publication |
| Payroll | GET | /payroll/{payrollId}/breakdown, /payroll/{payrollId}/payslip.pdf | payroll.manage |
| Payroll self-service | GET | /payroll/me, /payroll/me/{payrollId}/pdf, /payroll/me/{payrollId}/breakdown | Authenticated self |
| Documents | POST | /employees/{employeeId}/documents | documents.manage; multipart PDF/PNG/JPEG upload, 25 MB maximum, signature validation |
| Documents | GET | /employees/{employeeId}/documents | documents.read; tenant/branch scoped |
| Documents | GET | /documents/me | Authenticated self |
| Documents | GET | /documents/{documentId} | Authenticated owner/employee.read |
| Documents | DELETE | /documents/{documentId} | employee.manage |
| Document templates | GET/POST | /document-templates | documents.read / documents.manage |
| Document templates | POST | /document-templates/{templateId}/deactivate | documents.manage; retire an immutable version |
| Document assignments | POST | /employees/{employeeId}/document-assignments | documents.manage |
| Document assignments | GET | /document-assignments | documents.read |
| Document assignments | GET | /document-assignments/me | Authenticated self |
| Document assignments | POST | /document-assignments/{assignmentId}/acknowledge | Authenticated owner |
| Document retention | POST | /documents/retention/execute | documents.manage |
| Devices | POST | /devices | Authenticated self |
| Devices | GET | /devices | employee.read |
| Devices | DELETE | /devices/{deviceId} | Authenticated self |
| Audit | GET | /audit | audit.read |
| CRM campaigns | GET/POST | /crm/campaigns | campaign.read / campaign.manage |
| CRM campaigns | GET | /crm/campaigns/{campaignId}, /audience-preview, /recipients | campaign.read |
| CRM campaigns | POST/PATCH | /crm/campaigns/{campaignId}/activate, /state; /recipients/{recipientId} | campaign.manage |
| CRM consent | PUT | /leads/{leadId}/marketing-consent | Authenticated + lead permission |
| Territories | GET/POST | /territories | route.read / route.manage |
| Territory lifecycle | POST | /territories/{territoryId}/deactivate | route.manage |
| Routes | GET/POST | /routes | route.read / route.manage |
| Route stops | GET/POST | /routes/{routeId}/stops | route.read / route.manage |
| Route lifecycle | PATCH | /routes/{routeId}/state, /stops/{stopId}/state | Authenticated + route permissions |
| Support tickets | GET/POST | /support/tickets, /support/tickets/me | Authenticated; queue requires support.read |
| Support ticket detail | GET | /support/tickets/{ticketId} | Authenticated + tenant/branch scope |
| Support ticket messages | POST | /support/tickets/{ticketId}/messages | Authenticated + ticket scope |
| Support ticket workflow | PATCH | /support/tickets/{ticketId}/assignment, /state | support.manage |
| Support investigations | POST | /support/tickets/{ticketId}/investigations | support.investigate |
| Support investigations | GET | /support/investigations, /support/investigations/{investigationId} | support.investigate |
| Investigation entries | POST | /support/investigations/{investigationId}/entries | support.investigate |
| Investigation lifecycle | PATCH | /support/investigations/{investigationId}/state | support.investigate |
| Dashboard | GET | /dashboard/overview | Authenticated; employee-read or own-employee scope |
| Notifications | GET | /notifications/inbox, /notifications/inbox/unread-count | Authenticated self |
| Notifications | PATCH/POST | /notifications/inbox/{notificationId}/read, /acknowledgement, /archive | Authenticated owner; acknowledgement is idempotent |
| Notifications | POST | /notifications/inbox/read-all | Authenticated self |
| Notifications | GET/PUT | /notifications/preferences | Authenticated self; per-user channel/category preferences |
| Notifications | GET | /notifications/delivery-receipts | notifications.manage |
| Notifications | POST | /notifications/provider-receipts | Signed provider callback; rate limited |
| Reports | GET | /reports/overview | reports.read; optional from/to/branchId |
| Reports | GET | /reports/attendance | reports.read; daily and event/status aggregates |
| Reports | GET | /reports/crm | reports.read; lead status, source and consent aggregates |
| Reports | GET | /reports/visits | reports.read; visit-state aggregates |
| CSV exports | GET | /exports/attendance.csv | reports.export; audited; maximum 50,000 rows |
| CSV exports | GET | /exports/employees.csv | reports.export; audited; excludes email and phone |
| CSV exports | GET | /exports/crm-leads.csv | reports.export; audited; excludes contact email and phone |
| CSV exports | GET | /exports/visits.csv | reports.export; audited |
| CSV exports | GET | /exports/expenses.csv | reports.export; audited |
| XLSX exports | GET | /exports/attendance.xlsx, /exports/employees.xlsx, /exports/crm-leads.xlsx, /exports/visits.xlsx, /exports/expenses.xlsx | reports.export; audited Open XML workbooks; same tenant/branch scope and 50,000-row cap |

## Important behavior

- Browser clients send `X-Client-Type: web`; their refresh token is returned only in an HttpOnly cookie and the JSON refresh-token fields are null. Native clients that do not send this header retain the existing JSON refresh-token contract. HTTPS web requests use SameSite=None/Secure; local HTTP uses SameSite=Lax.
- Configure `Cors:AllowedOrigins` with exact frontend origins. Credentials are enabled only for configured origins.
- Identity profile resolves user, employee, tenant, branch, normalized frontend role and effective permission claims.
- Session history returns only session ID, device ID, user-agent, IP address, creation/expiry/revocation timestamps and active status. Raw refresh tokens and token hashes are never returned. Single-session and revoke-all updates are scoped by both authenticated tenant and user and are atomic/idempotent.
- Public recovery responses do not reveal whether an account exists. Password-reset and invitation tokens are stored as hashes, expire and are consumed atomically; password reset revokes refresh sessions.
- TOTP MFA secrets are protected with ASP.NET Core Data Protection. Recovery codes are returned once and stored as hashes.
- Offline attendance sync accepts 1–50 events and returns per-event accepted/duplicate/rejected results.
- Location live data is derived from recent GPS attendance events; the heatmap aggregates rounded coordinates. It is not a continuous GPS tracking feed. Geofence breach alerts are disabled by default and require an explicit branch policy; qualifying GPS breaches are deduplicated by employee/branch cooldown window, without persisting the reported coordinates.
- Employee document uploads accept PDF, PNG and JPEG only, verify file signatures and enforce a 25 MB maximum. HR upload/list and employee self-service/download are tenant/branch/employee scoped and audited. The default filesystem provider is single-node only.
- Payroll salary structures and tax configurations are effective-dated; calculation results are persisted as immutable snapshots and published payslips are available only to authorized HR users and the owning employee.
- Notification preferences are derived from the authenticated user. The isolated worker receives column-level SELECT on notification preference fields only; it cannot read password hashes or MFA secrets.
- Notification delivery posts signed JSON to the configured HTTPS webhook. The receiver must verify HMAC-SHA256 and deduplicate the Idempotency-Key header.
- Employee self-service endpoints derive tenant and employee identity from the authenticated session; callers cannot choose another employee. Tenant-scoped database access is additionally protected by PostgreSQL RLS. The employee mobile workspace and push-token tables receive explicit tenant policies in migrations 026–031; custom tenant GUCs are defense-in-depth filters, not a substitute for parameterization and authorization.

This is a hand-maintained route list, not a generated OpenAPI document. Request/response schemas are defined in `src/AurqythGuard.Api/Api/Contracts.cs`.

- Reporting and CSV export date filters use UTC calendar dates, default to the current month, and reject ranges longer than 366 calendar days. An optional branchId must belong to the authenticated tenant.
- Reporting and export access is separated: reports.read permits aggregates; reports.export permits row-level CSV exports. CSV exports are capped at 50,000 rows, include spreadsheet-formula injection protection, and create an audit entry. Employee and CRM exports intentionally omit direct contact email and phone fields.



## Public tenant onboarding

| Method | Route | Access | Purpose |
| --- | --- | --- | --- |
| GET | `/api/v1/onboarding/plans` | Public + rate limited (10 requests/minute/IP) | Active plans and public pricing/limits only |
| POST | `/api/v1/onboarding/companies` | Public + rate limited | Submit an application; requires an `Idempotency-Key` header |
| POST | `/api/v1/onboarding/applications/{applicationId}/verify-owner` | Entra API access token with `access_as_user` scope + rate limited (10 requests/minute/IP) | Bind the application to the authenticated Entra identity; token email must match the submitted owner email |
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
| GET | `/api/v1/platform/audit/events` | Platform admin | Paginated, filterable platform audit events; excludes details JSON and tenant-private audit records |
| GET | `/api/v1/platform/audit/summary` | Platform admin | 90-day-bounded action/resource counts, active actor count and daily event volume |
| GET | `/api/v1/subscription/me` | Read the authenticated tenant's plan, status and current usage |

Tenant API access is gated by subscription state and period dates. Trial and active subscriptions are allowed until their respective end dates; past-due subscriptions remain allowed only through the configured grace period. Suspended, cancelled, expired or missing subscriptions are blocked. Branch and active-employee creation checks the plan limits.

The initial one-time `/api/v1/identity/bootstrap-owner` request also requires `EntraTenantId` and `EntraObjectId`; the owner is linked to that verified directory identity and does not receive an application password. The platform tenant-provisioning route creates subsequent tenant owners the same way.\n\nThe included plans are starter defaults and must be reviewed before commercial use. Razorpay checkout and signed webhook reconciliation are documented in the billing integration section below; tax calculation and automated recurring billing remain separate capabilities.


## Platform billing and tenant invoices (migration 024)

Platform routes require the Entra-backed `platform-admin` policy:

- `GET /api/v1/platform/billing/invoices?tenantId=&status=&page=&pageSize=` — paginated cross-tenant invoice register.
- `POST /api/v1/platform/billing/invoices` — issue an invoice from the selected tenant subscription. Body: `{ "tenantId": "...", "subscriptionId": null, "dueDays": 14, "taxAmount": 0, "idempotencyKey": "client-generated-unique-value" }`. The API snapshots the plan price and currency, applies the explicitly supplied tax amount, and stores a SHA-256 idempotency hash. Replays with the same key return the original invoice; reuse for another tenant/subscription conflicts.
- `GET /api/v1/platform/billing/invoices/{invoiceId}` — invoice detail and outstanding balance.
- `POST /api/v1/platform/billing/invoices/{invoiceId}/void` — void an unpaid invoice. Invoices with captured payments cannot be voided; refunds/credit notes require a separate workflow.

Tenant routes require the `tenant.manage` permission:

- `GET /api/v1/billing/invoices?page=&pageSize=` — invoices belonging to the caller's tenant only.
- `GET /api/v1/billing/invoices/{invoiceId}` — tenant-scoped invoice detail.

Migration `024_platform_billing_invoice_ledger.sql` adds immutable invoice price snapshots and a provider-neutral payment ledger. Tenant API access is read-only for invoices; payment rows are restricted to the separately credentialed platform role. GST calculation and legally compliant tax-invoice certification remain outside this API; tax values are supplied explicitly by an authorized platform administrator.


## Razorpay payment gateway (migration 025)

Configure these server-side environment variables or secret-manager references; never commit live values:

- `Razorpay__KeyId`
- `Razorpay__KeySecret`
- `Razorpay__WebhookSecret`

Tenant routes require `tenant.manage` and an authenticated tenant identity. Billing routes remain accessible during subscription lapse so an outstanding invoice can be paid:

- `POST /api/v1/billing/invoices/{invoiceId}/razorpay/order` — body `{ "idempotencyKey": "client-generated-unique-value" }`. The server calculates the exact outstanding invoice balance in paise and creates the Razorpay order using server credentials. Response includes `keyId`, `orderId`, `amount`, `currency`, and invoice identifiers for Checkout.
- `POST /api/v1/billing/razorpay/verify` — body `{ "orderId": "order_...", "paymentId": "pay_...", "signature": "..." }`. The server verifies the Checkout HMAC using its stored Razorpay order ID, fetches the payment from Razorpay, requires `captured` status and exact order/amount/currency matches, then reconciles the invoice.
- `GET /api/v1/billing/invoices/{invoiceId}/payments` — tenant-scoped payment-attempt history. Provider references are not exposed.
- `POST /api/v1/webhooks/razorpay` — public Razorpay endpoint. Verifies `X-Razorpay-Signature` over the exact raw request bytes, requires `x-razorpay-event-id`, enforces a 1 MiB request limit, and deduplicates event deliveries. Subscribe to `payment.captured`, `payment.failed`, and `order.paid` events in the Razorpay Dashboard.

Only captured payments with matching order, invoice amount and currency update invoice balances. Order creation is idempotent within AurqythGuard using a SHA-256 idempotency-key digest and PostgreSQL advisory lock. Payment reconciliation is serialized per Razorpay order. Webhook event IDs and payload digests are persisted in the platform-only inbox. `payment.failed` records a failed attempt but does not irreversibly fail the order, allowing a later successful attempt.

Razorpay order amounts use currency subunits (paise for INR). Checkout currently rejects non-INR invoices. Configure a HTTPS webhook URL in Razorpay Dashboard using the same webhook secret stored in `Razorpay__WebhookSecret`. Use test-mode keys and a test-mode webhook before enabling live credentials. See [Razorpay order creation and payment signature verification](https://razorpay.com/docs/payments/payment-gateway/quick-integration/integration-steps) and [Razorpay webhook signature, retries and idempotency guidance](https://razorpay.com/docs/webhooks).


## Employee mobile self-service APIs

All employee routes below require an authenticated application session. Tenant and employee IDs are derived from the validated actor context; clients cannot submit another employee's identity. Manager routes also require the listed permission.

| Method | Route | Access / behavior |
|---|---|---|
| GET/POST | /mobile/{category} | List own workspace records by category. Generic creation is limited to supported categories; notifications, document-signatures, privacy-preferences, visit-evidence and customer-verifications must use their dedicated secure workflows. |
| PATCH | /mobile/{category}/{id} | Transition an owned workspace record through allowed lifecycle states. |
| GET | /mobile/admin/{category} | List workflow records within resolved branch scope (optional employeeId filter); request.manage |
| POST | /mobile/admin | Assign a supported workflow item to an active employee within the actor's resolved branch scope; request.manage |
| PATCH | /mobile/admin/{category}/{id} | Transition manager-controlled workflow records within resolved branch scope; request.manage |
| POST | /notifications | Publish an employee notification and queue webhook delivery; employee.manage |
| GET/POST | /requests/me | Read or submit own employee requests. |
| GET | /requests | List tenant employee requests; request.manage |
| POST | /requests/{requestId}/resolve | Resolve a tenant employee request; request.manage |
| GET | /schedules/me | Read own schedules and schedule exceptions. |
| GET | /attendance/exceptions/me | Read own attendance exceptions. |
| GET | /reimbursements/me | Read own approved expense claims eligible for reimbursement. |
| GET | /payroll/me/{payrollId}/pdf | Download own published payroll record as a PDF. |
| GET | /crm/leads/me | Read CRM leads assigned to the authenticated employee. |
| POST | /crm/leads/{leadId}/follow-ups/me | Create a follow-up for an assigned lead. |
| POST | /customer-verifications/challenges | Create an expiring email-possession OTP challenge; rate limited. |
| POST | /customer-verifications/{id}/verify | Verify a six-digit code; five-minute expiry, five attempts and single use. |
| POST | /visits/me/{visitId}/evidence | Upload PDF/JPEG/PNG evidence for an owned visit; max 15 MB. |
| GET | /visits/me/{visitId}/evidence/{evidenceId} | Download evidence only when visit, document, tenant and employee ownership match. |
| POST | /visits/me/{visitId}/location | Record explicit visit-start/complete GPS evidence after the matching visit state transition. |
| POST | /expenses/me/{expenseId}/evidence | Upload a receipt for an owned expense claim. |
| GET | /expenses/me/{expenseId}/evidence/{evidenceId} | Download a receipt only when claim, document, tenant and employee ownership match. |
| POST | /documents/me/{documentId}/acknowledge | Acknowledge the current employee document version with explicit consent. |
| GET/PUT | /privacy/me | Read or update employee location, push and product-update preferences. |
| POST | /devices/push-token | Register or rotate an Android/iOS push token; token material is protected with ASP.NET Core Data Protection. |
| GET | /devices/push-token/me | List own active device metadata; token material is never returned. |
| DELETE | /devices/push-token/me/{deviceId} | Revoke own push registration and clear protected token material. |

Workspace categories are workflow records, not substitutes for specialist systems. Email OTP verifies inbox possession only, not legal identity. Push-token registration stores protected device tokens but does not itself provide FCM/APNs credentials or delivery. Visit and expense evidence accepts PDF, PNG and JPEG up to 15 MB and verifies file signatures. The default document storage provider remains single-node only.

Employee workspace and push-registration data are stored in the tenant-scoped tables created by migrations 026 and 027. Apply those migrations as the schema owner after migrations 019–025; they grant the tenant API role only the required table operations and enable row-level security with the authenticated tenant GUC.


Document template governance: versions are immutable and sequential per tenant/code. Creating a new version atomically retires the previous active version; a partial unique index permits at most one active version per tenant/code. Retired versions remain available for existing assignment snapshots and audit history.
