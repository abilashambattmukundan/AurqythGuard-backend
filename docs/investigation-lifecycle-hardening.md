# Investigation lifecycle governance

## Implemented workflows

This change extends the existing ticket-linked investigation workflow. Risk signals remain factual, human-reviewed indicators and are not treated as proof of fraud. Case closure is an administrative disposition and does not create a disciplinary decision.

## Manager APIs

All routes are under `/api/v1` and require `permission:support.investigate`, tenant scoping and branch access.

| Method | Route | Request body |
|---|---|---|
| PATCH | `/support/investigations/{id}/close` | `{ disposition, rationale }` |
| PATCH | `/support/investigations/{id}/reopen` | `{ rationale }` |
| POST | `/support/investigation-explanations/{requestId}/cancel` | `{ reason }` |
| POST | `/support/investigation-confirmations/{requestId}/cancel` | `{ reason }` |

Closure and reopening rationales are mandatory. Closure is rejected while pending employee explanations, pending customer confirmations or submitted appeals remain outstanding. New risk signals, employee requests and customer confirmations cannot be created while the case is closed; reopen it first.

Cancellation is only valid for pending requests and records the cancelling manager, timestamp and reason. A response, expiry and cancellation remain separate terminal states. Expiry or non-response is not a negative confirmation.

The existing generic investigation state endpoint supports only `start`; close and reopen must use the governed endpoints.

## History and summary

The authorized investigation detail response includes:
- `investigation.closureDisposition`, `closureRationale`, `reopenRationale`, `lastLifecycleActorUserId`
- `outstandingWork.employeeExplanations`, `customerConfirmations`, `appeals` and `total`
- chronological investigation entries for lifecycle rationale and evidence
- request history with response timestamps and cancellation actor/time/reason

Employee and customer self-service histories expose their own request response and cancellation details only.

## Persistence and validation

Migration `035_investigation_governance.sql` adds closure metadata and cancellation audit fields. It relies on the tenant RLS policies and runtime grants established by the earlier support and investigation migrations. Backend CI applies migration 035 and verifies tenant RLS, policies and runtime privileges.

Domain tests cover required rationales, cancellation reasons, terminal-state behavior and cancellation metadata. API smoke tests verify the new routes are mapped and authentication-protected. PostgreSQL CI runs the full backend test suite, release build, container build and Compose validation. A live browser-to-deployed-API investigation journey still requires a shared test deployment and is not claimed by these tests.
