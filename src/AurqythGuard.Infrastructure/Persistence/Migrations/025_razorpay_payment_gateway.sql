-- 025: Razorpay order correlation and verified webhook inbox.
-- All writes occur through the separately credentialed platform database context.
ALTER TABLE billing_payments
    ADD COLUMN IF NOT EXISTS provider_order_reference varchar(64);

CREATE UNIQUE INDEX IF NOT EXISTS ux_billing_payments_provider_order_payment
    ON billing_payments(provider, provider_order_reference, provider_payment_reference)
    WHERE provider_order_reference IS NOT NULL;

CREATE TABLE IF NOT EXISTS razorpay_payment_orders (
    id uuid PRIMARY KEY,
    created_at timestamptz NOT NULL,
    updated_at timestamptz NOT NULL,
    version bigint NOT NULL,
    invoice_id uuid NOT NULL REFERENCES billing_invoices(id) ON DELETE RESTRICT,
    razorpay_order_id varchar(64) NOT NULL UNIQUE,
    amount_minor bigint NOT NULL CHECK (amount_minor > 0),
    currency char(3) NOT NULL CHECK (currency = 'INR'),
    idempotency_key_hash char(64) NOT NULL UNIQUE,
    status varchar(16) NOT NULL CHECK (status IN ('Created','Paid','Failed')),
    razorpay_payment_id varchar(64),
    paid_at timestamptz,
    CHECK ((status = 'Paid' AND razorpay_payment_id IS NOT NULL AND paid_at IS NOT NULL)
        OR status <> 'Paid')
);
CREATE INDEX IF NOT EXISTS ix_razorpay_orders_invoice_status
    ON razorpay_payment_orders(invoice_id, status);
CREATE UNIQUE INDEX IF NOT EXISTS ux_razorpay_orders_one_active_per_invoice
    ON razorpay_payment_orders(invoice_id) WHERE status = 'Created';

CREATE TABLE IF NOT EXISTS razorpay_webhook_events (
    id uuid PRIMARY KEY,
    created_at timestamptz NOT NULL,
    updated_at timestamptz NOT NULL,
    version bigint NOT NULL,
    event_id varchar(128) NOT NULL UNIQUE,
    event_type varchar(100) NOT NULL,
    payload_sha256 char(64) NOT NULL,
    received_at timestamptz NOT NULL,
    processed_at timestamptz,
    processing_error varchar(100)
);
CREATE INDEX IF NOT EXISTS ix_razorpay_webhook_events_processed
    ON razorpay_webhook_events(processed_at);

ALTER TABLE razorpay_payment_orders ENABLE ROW LEVEL SECURITY;
ALTER TABLE razorpay_webhook_events ENABLE ROW LEVEL SECURITY;

CREATE POLICY razorpay_payment_orders_platform_scope ON razorpay_payment_orders
    FOR ALL TO aurqythguard_platform USING (true) WITH CHECK (true);
CREATE POLICY razorpay_webhook_events_platform_scope ON razorpay_webhook_events
    FOR ALL TO aurqythguard_platform USING (true) WITH CHECK (true);

GRANT SELECT, INSERT, UPDATE ON TABLE razorpay_payment_orders, razorpay_webhook_events TO aurqythguard_platform;
REVOKE ALL ON TABLE razorpay_payment_orders, razorpay_webhook_events FROM aurqythguard_app, aurqythguard_worker;
REVOKE DELETE, TRUNCATE, REFERENCES, TRIGGER ON TABLE razorpay_payment_orders, razorpay_webhook_events
    FROM aurqythguard_platform;
