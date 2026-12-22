-- Operator-controlled backfill for legacy soft-deleted employee documents.
-- This script intentionally refuses to run unless an approved retention period
-- is supplied for this execution. It does not invent a legal retention policy.
BEGIN;

DO $$
DECLARE
    configured_days text := current_setting('aurqythguard.document_retention_days', true);
    parsed_days integer;
BEGIN
    IF configured_days IS NULL OR configured_days !~ '^[0-9]+$' THEN
        RAISE EXCEPTION 'Set aurqythguard.document_retention_days to the approved whole-number retention period before running this script.';
    END IF;

    parsed_days := configured_days::integer;
    IF parsed_days < 1 OR parsed_days > 36500 THEN
        RAISE EXCEPTION 'Approved document retention period must be between 1 and 36500 days.';
    END IF;
END $$;

-- Record the exact affected population before updating it.
SELECT count(*) AS legacy_deleted_documents,
       min(deleted_at) AS oldest_deleted_at,
       max(deleted_at) AS newest_deleted_at
FROM public.employee_documents
WHERE deleted_at IS NOT NULL
  AND retention_until IS NULL;

-- Deadline is measured from the original deletion timestamp. Rows whose
-- approved deadline is already elapsed become eligible for the normal worker.
UPDATE public.employee_documents
SET retention_until = deleted_at
    + make_interval(days => current_setting('aurqythguard.document_retention_days')::integer),
    updated_at = now(),
    version = version + 1
WHERE deleted_at IS NOT NULL
  AND retention_until IS NULL;

COMMIT;
