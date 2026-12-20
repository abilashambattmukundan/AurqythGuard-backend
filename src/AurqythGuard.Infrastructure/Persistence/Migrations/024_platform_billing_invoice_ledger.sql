-- 024: platform billing invoice and payment ledger.
-- No payment provider credentials or payment confirmation are introduced here.
-- Payment rows are written only by a future verified provider webhook integration.
CREATE TABLE IF NOT EXISTS billing_invoices (
    id uuid PRIMARY KEY,
    created_at timestamptz NOT NULL,
    updated_at timestamptz NOT NULL,
    version bigint NOT NULL,
    tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE RESTRICT,
    subscription_id uuid NOT NULL REFERENCES tenant_subscriptions(id) ON DELETE RESTRICT,
    invoice_number varchar(48) NOT NULL UNIQUE,
    idempotency_key_hash char(64) NOT NULL UNIQUE,
    currency char(3) NOT NULL,
    description varchar(500) NOT NULL,
    subtotal numeric(18,2) NOT NULL CHECK (subtotal >= 0),
    tax_amount numeric(18,2) NOT NULL CHECK (tax_amount >= 0),
    total numeric(18,2) NOT NULL CHECK (total = subtotal + tax_amount),
    paid_amount numeric(18,2) NOT NULL DEFAULT 0 CHECK (paid_amount >= 0 AND paid_amount <= total),
    issued_at timestamptz NOT NULL,
    due_at timestamptz NOT NULL,
    paid_at timestamptz,
    voided_at timestamptz,
    status varchar(20) NOT NULL CHECK (status IN ('Draft','Issued','PartiallyPaid','Paid','Overdue','Void')),
    CHECK (due_at > issued_at)
);
CREATE INDEX IF NOT EXISTS ix_billing_invoices_tenant_issued
    ON billing_invoices(tenant_id, issued_at DESC);
CREATE INDEX IF NOT EXISTS ix_billing_invoices_tenant_status_due
    ON billing_invoices(tenant_id, status, due_at);

CREATE TABLE IF NOT EXISTS billing_payments (
    id uuid PRIMARY KEY,
    created_at timestamptz NOT NULL,
    updated_at timestamptz NOT NULL,
    version bigint NOT NULL,
    invoice_id uuid NOT NULL REFERENCES billing_invoices(id) ON DELETE RESTRICT,
    provider varchar(40) NOT NULL,
    provider_payment_reference varchar(200) NOT NULL,
    amount numeric(18,2) NOT NULL CHECK (amount > 0),
    currency char(3) NOT NULL,
    status varchar(16) NOT NULL CHECK (status IN ('Pending','Captured','Failed','Refunded')),
    created_at_provider timestamptz NOT NULL,
    captured_at timestamptz,
    failed_at timestamptz,
    failure_code varchar(100),
    CONSTRAINT ux_billing_payments_provider_reference UNIQUE(provider, provider_payment_reference)
);
CREATE INDEX IF NOT EXISTS ix_billing_payments_invoice_status
    ON billing_payments(invoice_id, status);

ALTER TABLE billing_invoices ENABLE ROW LEVEL SECURITY;
ALTER TABLE billing_payments ENABLE ROW LEVEL SECURITY;

DROP POLICY IF EXISTS billing_invoices_tenant_scope ON billing_invoices;
CREATE POLICY billing_invoices_tenant_scope ON billing_invoices
    FOR SELECT TO aurqythguard_app
    USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

DROP POLICY IF EXISTS billing_invoices_platform_scope ON billing_invoices;
CREATE POLICY billing_invoices_platform_scope ON billing_invoices
    FOR ALL TO aurqythguard_platform USING (true) WITH CHECK (true);

DROP POLICY IF EXISTS billing_payments_platform_scope ON billing_payments;
CREATE POLICY billing_payments_platform_scope ON billing_payments
    FOR ALL TO aurqythguard_platform USING (true) WITH CHECK (true);

GRANT SELECT ON TABLE billing_invoices TO aurqythguard_app;
GRANT SELECT, INSERT, UPDATE ON TABLE billing_invoices TO aurqythguard_platform;
GRANT SELECT, INSERT, UPDATE ON TABLE billing_payments TO aurqythguard_platform;
REVOKE ALL ON TABLE billing_payments FROM aurqythguard_app, aurqythguard_worker;
REVOKE DELETE, TRUNCATE, REFERENCES, TRIGGER ON TABLE billing_invoices, billing_payments
    FROM aurqythguard_platform;
