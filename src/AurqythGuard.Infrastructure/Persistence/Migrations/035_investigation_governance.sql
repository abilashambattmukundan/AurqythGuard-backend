-- 035: governed investigation closure/reopening and cancellation metadata for response requests.
ALTER TABLE support_investigations
    ADD COLUMN IF NOT EXISTS closure_disposition varchar(80) NULL,
    ADD COLUMN IF NOT EXISTS closure_rationale varchar(2000) NULL,
    ADD COLUMN IF NOT EXISTS reopen_rationale varchar(2000) NULL,
    ADD COLUMN IF NOT EXISTS last_lifecycle_actor_user_id uuid NULL REFERENCES users(id) ON DELETE RESTRICT;

ALTER TABLE investigation_explanation_requests
    ADD COLUMN IF NOT EXISTS cancelled_by_user_id uuid NULL REFERENCES users(id) ON DELETE RESTRICT,
    ADD COLUMN IF NOT EXISTS cancelled_at timestamptz NULL,
    ADD COLUMN IF NOT EXISTS cancellation_reason varchar(1000) NULL;

ALTER TABLE investigation_customer_confirmations
    ADD COLUMN IF NOT EXISTS cancelled_by_user_id uuid NULL REFERENCES users(id) ON DELETE RESTRICT,
    ADD COLUMN IF NOT EXISTS cancelled_at timestamptz NULL,
    ADD COLUMN IF NOT EXISTS cancellation_reason varchar(1000) NULL;

ALTER TABLE investigation_explanation_requests
    DROP CONSTRAINT IF EXISTS ck_investigation_explanation_cancelled;
ALTER TABLE investigation_explanation_requests
    ADD CONSTRAINT ck_investigation_explanation_cancelled
    CHECK ((status = 'Cancelled' AND cancelled_by_user_id IS NOT NULL AND cancelled_at IS NOT NULL AND cancellation_reason IS NOT NULL)
        OR (status <> 'Cancelled' AND cancelled_at IS NULL));

ALTER TABLE investigation_customer_confirmations
    DROP CONSTRAINT IF EXISTS ck_investigation_confirmation_cancelled;
ALTER TABLE investigation_customer_confirmations
    ADD CONSTRAINT ck_investigation_confirmation_cancelled
    CHECK ((status = 'Cancelled' AND cancelled_by_user_id IS NOT NULL AND cancelled_at IS NOT NULL AND cancellation_reason IS NOT NULL)
        OR (status <> 'Cancelled' AND cancelled_at IS NULL));

CREATE INDEX IF NOT EXISTS ix_investigation_explanations_case_pending_due
    ON investigation_explanation_requests(tenant_id, investigation_id, due_at) WHERE status = 'Pending';
CREATE INDEX IF NOT EXISTS ix_investigation_confirmations_case_pending_due
    ON investigation_customer_confirmations(tenant_id, investigation_id, due_at) WHERE status = 'Pending';
