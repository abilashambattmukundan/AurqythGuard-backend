-- 033: auditable investigation signals, employee explanations, customer confirmations and appeals.
CREATE TABLE IF NOT EXISTS investigation_risk_signals (
    id uuid PRIMARY KEY,
    tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE RESTRICT,
    investigation_id uuid NOT NULL REFERENCES support_investigations(id) ON DELETE RESTRICT,
    branch_id uuid NOT NULL REFERENCES branches(id) ON DELETE RESTRICT,
    category varchar(80) NOT NULL,
    severity varchar(16) NOT NULL CHECK (severity IN ('Low','Medium','High','Critical')),
    description varchar(2000) NOT NULL,
    source varchar(120) NOT NULL,
    status varchar(24) NOT NULL CHECK (status IN ('Open','Acknowledged','Dismissed','Resolved')),
    reviewed_by_user_id uuid NULL REFERENCES users(id) ON DELETE RESTRICT,
    reviewed_at timestamptz NULL,
    review_note varchar(1000) NULL,
    created_at timestamptz NOT NULL,
    updated_at timestamptz NOT NULL,
    version bigint NOT NULL DEFAULT 1,
    CHECK ((status = 'Open' AND reviewed_at IS NULL) OR (status <> 'Open' AND reviewed_at IS NOT NULL))
);
CREATE TABLE IF NOT EXISTS investigation_explanation_requests (
    id uuid PRIMARY KEY,
    tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE RESTRICT,
    investigation_id uuid NOT NULL REFERENCES support_investigations(id) ON DELETE RESTRICT,
    employee_id uuid NOT NULL REFERENCES employees(id) ON DELETE RESTRICT,
    requested_by_user_id uuid NOT NULL REFERENCES users(id) ON DELETE RESTRICT,
    question varchar(2000) NOT NULL,
    due_at timestamptz NOT NULL,
    status varchar(24) NOT NULL CHECK (status IN ('Pending','Responded','Expired','Cancelled')),
    response varchar(5000) NULL,
    responded_at timestamptz NULL,
    created_at timestamptz NOT NULL,
    updated_at timestamptz NOT NULL,
    version bigint NOT NULL DEFAULT 1,
    CHECK ((status = 'Responded' AND response IS NOT NULL AND responded_at IS NOT NULL) OR (status <> 'Responded' AND responded_at IS NULL))
);
CREATE TABLE IF NOT EXISTS investigation_customer_confirmations (
    id uuid PRIMARY KEY,
    tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE RESTRICT,
    investigation_id uuid NOT NULL REFERENCES support_investigations(id) ON DELETE RESTRICT,
    customer_id uuid NOT NULL REFERENCES customers(id) ON DELETE RESTRICT,
    requested_by_user_id uuid NOT NULL REFERENCES users(id) ON DELETE RESTRICT,
    question varchar(2000) NOT NULL,
    due_at timestamptz NOT NULL,
    status varchar(24) NOT NULL CHECK (status IN ('Pending','Responded','Expired','Cancelled')),
    confirmed boolean NULL,
    response varchar(2000) NULL,
    responded_at timestamptz NULL,
    created_at timestamptz NOT NULL,
    updated_at timestamptz NOT NULL,
    version bigint NOT NULL DEFAULT 1,
    CHECK ((status = 'Responded' AND confirmed IS NOT NULL AND responded_at IS NOT NULL) OR (status <> 'Responded' AND responded_at IS NULL))
);
CREATE TABLE IF NOT EXISTS investigation_appeals (
    id uuid PRIMARY KEY,
    tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE RESTRICT,
    investigation_id uuid NOT NULL REFERENCES support_investigations(id) ON DELETE RESTRICT,
    finding_entry_id uuid NOT NULL REFERENCES support_investigation_entries(id) ON DELETE RESTRICT,
    employee_id uuid NOT NULL REFERENCES employees(id) ON DELETE RESTRICT,
    grounds varchar(5000) NOT NULL,
    status varchar(24) NOT NULL CHECK (status IN ('Submitted','Accepted','Rejected')),
    reviewed_by_user_id uuid NULL REFERENCES users(id) ON DELETE RESTRICT,
    reviewed_at timestamptz NULL,
    review_note varchar(2000) NULL,
    created_at timestamptz NOT NULL,
    updated_at timestamptz NOT NULL,
    version bigint NOT NULL DEFAULT 1,
    CHECK ((status = 'Submitted' AND reviewed_at IS NULL) OR (status <> 'Submitted' AND reviewed_at IS NOT NULL))
);
CREATE INDEX IF NOT EXISTS ix_investigation_risk_signals_tenant_case_status ON investigation_risk_signals(tenant_id, investigation_id, status);
CREATE INDEX IF NOT EXISTS ix_investigation_risk_signals_tenant_branch_created ON investigation_risk_signals(tenant_id, branch_id, created_at DESC);
CREATE INDEX IF NOT EXISTS ix_investigation_explanations_tenant_employee_status_due ON investigation_explanation_requests(tenant_id, employee_id, status, due_at);
CREATE INDEX IF NOT EXISTS ix_investigation_explanations_tenant_case ON investigation_explanation_requests(tenant_id, investigation_id);
CREATE INDEX IF NOT EXISTS ix_investigation_confirmations_tenant_customer_status_due ON investigation_customer_confirmations(tenant_id, customer_id, status, due_at);
CREATE INDEX IF NOT EXISTS ix_investigation_confirmations_tenant_case ON investigation_customer_confirmations(tenant_id, investigation_id);
CREATE INDEX IF NOT EXISTS ix_investigation_appeals_tenant_case_status ON investigation_appeals(tenant_id, investigation_id, status);
CREATE UNIQUE INDEX IF NOT EXISTS ux_investigation_appeals_employee_finding ON investigation_appeals(tenant_id, investigation_id, finding_entry_id, employee_id);
CREATE INDEX IF NOT EXISTS ix_investigation_appeals_tenant_employee_created ON investigation_appeals(tenant_id, employee_id, created_at DESC);

GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE public.investigation_risk_signals, public.investigation_explanation_requests,
    public.investigation_customer_confirmations, public.investigation_appeals TO aurqythguard_app;
DO $$
DECLARE table_name text;
BEGIN
    FOREACH table_name IN ARRAY ARRAY['investigation_risk_signals','investigation_explanation_requests',
        'investigation_customer_confirmations','investigation_appeals']
    LOOP
        EXECUTE format('ALTER TABLE public.%I ENABLE ROW LEVEL SECURITY', table_name);
        EXECUTE format('ALTER TABLE public.%I FORCE ROW LEVEL SECURITY', table_name);
        EXECUTE format('DROP POLICY IF EXISTS tenant_scope_app ON public.%I', table_name);
        EXECUTE format('CREATE POLICY tenant_scope_app ON public.%I FOR ALL TO aurqythguard_app USING (tenant_id = NULLIF(current_setting(''app.tenant_id'', true), '''')::uuid) WITH CHECK (tenant_id = NULLIF(current_setting(''app.tenant_id'', true), '''')::uuid)', table_name);
    END LOOP;
END $$;
