CREATE TABLE IF NOT EXISTS employee_push_registrations (
 id uuid PRIMARY KEY,
 created_at timestamptz NOT NULL,
 updated_at timestamptz NOT NULL,
 version bigint NOT NULL DEFAULT 1,
 tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
 employee_id uuid NOT NULL REFERENCES employees(id) ON DELETE CASCADE,
 device_id varchar(128) NOT NULL,
 platform varchar(16) NOT NULL CHECK(platform IN ('android','ios')),
 protected_token varchar(8192) NOT NULL,
 last_registered_at timestamptz NOT NULL,
 revoked_at timestamptz NULL,
 CONSTRAINT uq_employee_push_device UNIQUE(tenant_id,employee_id,device_id)
);
CREATE INDEX IF NOT EXISTS ix_employee_push_active ON employee_push_registrations(tenant_id,employee_id,revoked_at);
