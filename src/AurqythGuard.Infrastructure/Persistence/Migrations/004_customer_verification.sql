-- Customer directory and one-time OTP/QR visit verification.
-- Secrets are stored only as keyed hashes; raw OTP/QR values are never persisted in the challenge table.
CREATE TABLE IF NOT EXISTS customers (
    id uuid PRIMARY KEY,
    created_at timestamptz NOT NULL,
    updated_at timestamptz NOT NULL,
    version bigint NOT NULL,
    tenant_id uuid NOT NULL REFERENCES tenants(id),
    branch_id uuid NOT NULL REFERENCES branches(id),
    customer_code varchar(40) NOT NULL,
    full_name varchar(160) NOT NULL,
    email varchar(254),
    phone varchar(32),
    status varchar(24) NOT NULL,
    email_verified_at timestamptz,
    phone_verified_at timestamptz,
    CONSTRAINT uq_customers_tenant_code UNIQUE (tenant_id, customer_code)
);
CREATE INDEX IF NOT EXISTS ix_customers_tenant_branch_status
    ON customers(tenant_id, branch_id, status);
CREATE INDEX IF NOT EXISTS ix_customers_tenant_email
    ON customers(tenant_id, email) WHERE email IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_customers_tenant_phone
    ON customers(tenant_id, phone) WHERE phone IS NOT NULL;

CREATE TABLE IF NOT EXISTS customer_verification_challenges (
    id uuid PRIMARY KEY,
    created_at timestamptz NOT NULL,
    updated_at timestamptz NOT NULL,
    version bigint NOT NULL,
    tenant_id uuid NOT NULL REFERENCES tenants(id),
    customer_id uuid NOT NULL REFERENCES customers(id),
    visit_id uuid REFERENCES visits(id),
    method varchar(16) NOT NULL CHECK (method IN ('Otp', 'Qr')),
    channel varchar(16) NOT NULL,
    secret_hash varchar(64) NOT NULL,
    state varchar(16) NOT NULL CHECK (state IN ('Pending', 'Verified', 'Locked', 'Expired', 'Revoked')),
    expires_at timestamptz NOT NULL,
    verified_at timestamptz,
    failed_attempts integer NOT NULL DEFAULT 0 CHECK (failed_attempts BETWEEN 0 AND 5)
);
CREATE INDEX IF NOT EXISTS ix_customer_verification_tenant_customer_created
    ON customer_verification_challenges(tenant_id, customer_id, created_at DESC);
CREATE INDEX IF NOT EXISTS ix_customer_verification_pending_expiry
    ON customer_verification_challenges(state, expires_at);
