CREATE TABLE IF NOT EXISTS customer_refresh_tokens (
    id uuid PRIMARY KEY,
    tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE RESTRICT,
    customer_id uuid NOT NULL REFERENCES customers(id) ON DELETE RESTRICT,
    token_hash varchar(64) NOT NULL,
    expires_at timestamptz NOT NULL,
    revoked_at timestamptz NULL,
    replaced_by_token_hash varchar(64) NULL,
    device_id varchar(128) NULL,
    user_agent varchar(512) NULL,
    ip_address varchar(64) NULL,
    created_at timestamptz NOT NULL,
    updated_at timestamptz NOT NULL,
    version bigint NOT NULL DEFAULT 1,
    CONSTRAINT ck_customer_refresh_token_hash CHECK (length(token_hash)=64),
    CONSTRAINT ck_customer_refresh_replacement_hash CHECK (replaced_by_token_hash IS NULL OR length(replaced_by_token_hash)=64)
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_customer_refresh_tokens_hash ON customer_refresh_tokens(token_hash);
CREATE INDEX IF NOT EXISTS ix_customer_refresh_tokens_owner_expiry ON customer_refresh_tokens(tenant_id,customer_id,expires_at);
