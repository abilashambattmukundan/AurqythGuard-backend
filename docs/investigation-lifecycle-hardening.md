# Investigation lifecycle hardening

This change completes lifecycle controls for the existing investigation workflow without adding duplicate case modules.

## Existing workflows retained
Risk signals remain factual, human-reviewed records. Employee explanations, customer confirmations and appeals remain actor-owned. Evidence continues to use the server-side storage workflow and is never represented by a caller-supplied storage reference.

## Additional controls
- Explanation and customer-confirmation requests can be cancelled by an authorized manager while pending. Cancellation records actor, timestamp and reason and cannot overwrite a response or expiry.
- An investigation can be closed with an explicit disposition and rationale. Closure is not a fraud finding and does not trigger disciplinary action.
- Closing a case is rejected while there are pending employee explanations, customer confirmations or submitted appeals. The reviewer must resolve or cancel outstanding requests first.
- A closed case can be reopened only with a reason; reopening is audited.
- Cancellation and closure operations are tenant- and branch-scoped, audited, and protected by optimistic concurrency.
- The API exposes the lifecycle state and closure/reopen rationale to the authorized investigation queue.

## Validation scope
The unit suite covers cancellation ownership, terminal states and closure eligibility. PostgreSQL CI remains the authoritative validation for the migration and tenant RLS. No production deployment or legal fraud determination is implied.