-- 036: schedule exception review, amendment and cancellation lifecycle.
-- Existing rows were already effective when created; preserve that behavior as Approved.
ALTER TABLE schedule_exceptions
    ADD COLUMN IF NOT EXISTS status varchar(24) NOT NULL DEFAULT 'Approved',
    ADD COLUMN IF NOT EXISTS reviewed_by uuid NULL REFERENCES users(id) ON DELETE RESTRICT,
    ADD COLUMN IF NOT EXISTS reviewed_at timestamptz NULL,
    ADD COLUMN IF NOT EXISTS review_note varchar(1000) NULL,
    ADD COLUMN IF NOT EXISTS cancelled_by uuid NULL REFERENCES users(id) ON DELETE RESTRICT,
    ADD COLUMN IF NOT EXISTS cancelled_at timestamptz NULL,
    ADD COLUMN IF NOT EXISTS cancellation_reason varchar(1000) NULL;

ALTER TABLE schedule_exceptions
    DROP CONSTRAINT IF EXISTS ck_schedule_exception_status;
ALTER TABLE schedule_exceptions
    ADD CONSTRAINT ck_schedule_exception_status
    CHECK (status IN ('Pending', 'Approved', 'Rejected', 'Cancelled'));

ALTER TABLE schedule_exceptions
    DROP CONSTRAINT IF EXISTS ck_schedule_exception_review;
ALTER TABLE schedule_exceptions
    ADD CONSTRAINT ck_schedule_exception_review
    CHECK (
        (status IN ('Approved', 'Rejected') AND reviewed_by IS NOT NULL AND reviewed_at IS NOT NULL)
        OR (status IN ('Pending', 'Cancelled') AND reviewed_at IS NULL)
    );

ALTER TABLE schedule_exceptions
    DROP CONSTRAINT IF EXISTS ck_schedule_exception_cancelled;
ALTER TABLE schedule_exceptions
    ADD CONSTRAINT ck_schedule_exception_cancelled
    CHECK (
        (status = 'Cancelled' AND cancelled_by IS NOT NULL AND cancelled_at IS NOT NULL AND cancellation_reason IS NOT NULL)
        OR (status <> 'Cancelled' AND cancelled_at IS NULL AND cancellation_reason IS NULL)
    );

CREATE INDEX IF NOT EXISTS ix_schedule_exceptions_tenant_branch_status_date
    ON schedule_exceptions(tenant_id, branch_id, status, date DESC);
