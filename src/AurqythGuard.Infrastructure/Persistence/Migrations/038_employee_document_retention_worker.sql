-- 038: retain soft-deleted employee documents until their configured purge deadline.
ALTER TABLE public.employee_documents
    ADD COLUMN IF NOT EXISTS retention_until timestamptz NULL;

CREATE INDEX IF NOT EXISTS ix_employee_documents_retention_due
    ON public.employee_documents (retention_until, id)
    WHERE deleted_at IS NOT NULL AND retention_until IS NOT NULL;

-- API access remains tenant-scoped by migration 021. The dedicated worker
-- receives only read/delete access to rows whose retention deadline has elapsed.
GRANT SELECT, DELETE ON TABLE public.employee_documents TO aurqythguard_worker;

DROP POLICY IF EXISTS employee_documents_retention_worker_read ON public.employee_documents;
CREATE POLICY employee_documents_retention_worker_read
    ON public.employee_documents
    FOR SELECT TO aurqythguard_worker
    USING (deleted_at IS NOT NULL AND retention_until IS NOT NULL AND retention_until <= now());

DROP POLICY IF EXISTS employee_documents_retention_worker_delete ON public.employee_documents;
CREATE POLICY employee_documents_retention_worker_delete
    ON public.employee_documents
    FOR DELETE TO aurqythguard_worker
    USING (deleted_at IS NOT NULL AND retention_until IS NOT NULL AND retention_until <= now());

COMMENT ON COLUMN public.employee_documents.retention_until IS
    'UTC deadline after which the dedicated retention worker may permanently purge metadata and blob content.';
