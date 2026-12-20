CREATE TABLE IF NOT EXISTS customer_visit_responses (
    id uuid PRIMARY KEY,
    tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE RESTRICT,
    customer_id uuid NOT NULL REFERENCES customers(id) ON DELETE RESTRICT,
    visit_id uuid NOT NULL REFERENCES visits(id) ON DELETE RESTRICT,
    type varchar(24) NOT NULL,
    message varchar(2000) NOT NULL,
    created_at timestamptz NOT NULL,
    updated_at timestamptz NOT NULL,
    version bigint NOT NULL DEFAULT 1,
    CONSTRAINT ck_customer_visit_response_type CHECK (type IN ('Rejection','Feedback','Report')),
    CONSTRAINT ck_customer_visit_response_message CHECK (length(trim(message)) BETWEEN 3 AND 2000)
);
CREATE INDEX IF NOT EXISTS ix_customer_visit_responses_tenant_customer_created
    ON customer_visit_responses (tenant_id, customer_id, created_at DESC);
CREATE INDEX IF NOT EXISTS ix_customer_visit_responses_tenant_visit
    ON customer_visit_responses (tenant_id, visit_id);