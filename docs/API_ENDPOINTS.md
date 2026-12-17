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


## Employee mobile self-service API additions

All routes below require a valid application-managed employee session. Tenant and employee IDs are taken from the signed access token; clients cannot select another employee. Manager assignment routes additionally require the listed permission.

| Method | Route | Purpose / access |
|---|---|---|
| GET/POST | /mobile/{category} | List/create own route plans, campaigns, visit evidence metadata, support tickets, notifications (read only), document acknowledgements, onboarding, privacy preference records, reimbursement notes, daily reports, activity, customer verification records and discovery records. Employee-scoped. |
| PATCH | /mobile/{category}/{id} | Transition own workflow record through allowed states. Employee-scoped. |
| GET | /mobile/admin/{category} | List tenant workflow records, optional employeeId filter. request.manage |
| POST | /mobile/admin | Assign a supported workflow item to an active employee in the same tenant. request.manage |
| POST | /notifications | Publish an employee notification and enqueue configured webhook delivery. employee.manage |
| GET/POST | /requests/me | List and submit employee requests. Employee-scoped. |
| GET | /schedules/me | List own weekly schedules and schedule exceptions. Employee-scoped. |
| GET | /reimbursements/me | List approved expense claims eligible for reimbursement. Employee-scoped. |
| GET | /payroll/me/{payrollId}/pdf | Generate a PDF for the employee's own published payroll record. Employee-scoped. |
| GET | /crm/leads/me | List CRM leads assigned to the authenticated employee. Employee-scoped. |
| POST | /crm/leads/{leadId}/follow-ups/me | Create follow-up for a lead assigned to the authenticated employee. Employee-scoped. |
| POST | /customer-verifications/challenges | Create expiring email possession OTP challenge; queues delivery via notification outbox. Employee-scoped. |
| POST | /customer-verifications/{id}/verify | Verify challenge with six-digit code; five-minute expiry, five attempts, single use. Employee-scoped. |
| POST | /visits/me/{visitId}/evidence | Upload PDF/JPEG/PNG evidence (15 MB max) for an employee-owned visit. Employee-scoped. |
| GET | /visits/me/{visitId}/evidence/{evidenceId} | Download evidence only when visit, employee and tenant ownership all match. Employee-scoped. |
| GET/PUT | /privacy/me | Read/update employee app preferences. Employee-scoped. |

### Workflow record categories

Supported categories: route-plans, territory-assignments, campaigns, visit-evidence, support-tickets, notifications, document-signatures, onboarding, privacy-preferences, reimbursement-notes, daily-reports, activity, customer-verifications and customer-discovery.

Generic records provide a tenant-scoped workflow register and are not a substitute for specialist systems such as statutory payroll, route optimization, certified digital signatures, or a CRM customer master. Customer OTP verifies possession of an email inbox only, not a person's legal identity. Email delivery depends on a configured trusted notification webhook. Push token registration and native FCM/APNs delivery are not included in this contract.


Additional employee-scoped endpoints added in this branch:

| Method | Route | Purpose / access |
|---|---|---|
| GET | /attendance/exceptions/me | Own pending-review/rejected attendance events |
| GET | /requests | Tenant employee request queue; request.manage |
| POST | /requests/{requestId}/resolve | Resolve own-tenant employee request; request.manage |
| POST | /expenses/me/{expenseId}/evidence | Upload PDF/JPEG/PNG receipt for own expense claim, max 15 MB |
| GET | /expenses/me/{expenseId}/evidence/{evidenceId} | Download receipt only when claim, document and employee ownership all match |

Customer verification codes are rate-limited, stored as SHA-256 hashes, expire after five minutes, permit at most five attempts, and become unusable after successful verification. The delivery outbox clears message payload after successful delivery; failed delivery remains retryable and must be covered by the configured retention policy.


| Method | Route | Purpose / access |
|---|---|---|
| POST | /devices/push-token | Register or rotate an FCM/APNs device token; token is encrypted with ASP.NET Data Protection and scoped to the authenticated employee. |
| GET | /devices/push-token/me | List own active device registration metadata; never returns token material. |
| DELETE | /devices/push-token/me/{deviceId} | Revoke own device token and clear encrypted token material. |


| Method | Route | Purpose / access |
|---|---|---|
| POST | /visits/me/{visitId}/location | Record GPS coordinates only after the matching start/complete transition on an employee-owned visit; validates coordinate range, accuracy and timestamp. |
