# Legacy employee-document retention backfill

Migration 038 deliberately leaves `retention_until` NULL for documents that were soft-deleted before the retention lifecycle was introduced. The retention worker only purges rows with a non-null, elapsed deadline, so these legacy blobs are preserved until an operator applies an approved policy.

## Required approval

Do not choose a retention period from this runbook. Obtain written approval from the organisation's legal/privacy owner for the applicable employee-document category, jurisdiction, contractual requirements and litigation-hold rules. If different categories require different periods, do not use this single-period script; prepare a category-aware mapping and review it first.

## Preflight

1. Confirm the applicable retention policy and the date from which the period is measured.
2. Take and verify a PostgreSQL backup and ensure Azure Blob soft-delete/version recovery is configured according to the organisation's policy.
3. Pause or disable the employee-document retention worker for the maintenance window.
4. Run the population query below and retain the output in the change record:

```sql
SELECT count(*) AS legacy_deleted_documents,
       min(deleted_at) AS oldest_deleted_at,
       max(deleted_at) AS newest_deleted_at
FROM public.employee_documents
WHERE deleted_at IS NOT NULL AND retention_until IS NULL;
```

## Apply

The script aborts unless the approved number of days is supplied. Replace `APPROVED_DAYS` only with the value authorised by the policy owner.

```bash
psql "$ConnectionStrings__TestSetup" -v ON_ERROR_STOP=1 \
  -c "SET aurqythguard.document_retention_days = 'APPROVED_DAYS'" \
  -f ops/backfill_employee_document_retention.sql
```

Use the production database connection through the approved secret-management path; do not place credentials in shell history or commit them to source control.

The backfill sets each deadline to `deleted_at + approved retention days`. Documents whose deadline has elapsed become eligible for the normal retention worker after it is re-enabled. This is a destructive eligibility change: review the affected count and oldest/newest timestamps before applying it.

## Verify

```sql
SELECT count(*) AS legacy_rows_remaining
FROM public.employee_documents
WHERE deleted_at IS NOT NULL AND retention_until IS NULL;

SELECT count(*) AS now_purge_eligible
FROM public.employee_documents
WHERE deleted_at IS NOT NULL AND retention_until <= now();
```

Expected `legacy_rows_remaining` is zero for the rows included in the backfill. Investigate any rows still null rather than bypassing the worker's retention predicate.

## Safety

- The script updates only soft-deleted rows whose deadline is currently null.
- Re-running it is idempotent and does not extend or shorten already assigned deadlines.
- It does not delete database rows or blobs; the existing worker performs purge after the deadline.
- Keep the worker paused until the approved population and purge-eligible count have been reviewed.
- Retain the approval, backup identifier, query outputs, operator and execution timestamp in the change record.
