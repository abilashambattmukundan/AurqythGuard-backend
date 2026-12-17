-- Additive CRM lead and follow-up schema.
CREATE TABLE IF NOT EXISTS crm_leads (
 id uuid PRIMARY KEY, created_at timestamptz NOT NULL, updated_at timestamptz NOT NULL, version bigint NOT NULL,
 tenant_id uuid NOT NULL REFERENCES tenants(id), branch_id uuid NOT NULL REFERENCES branches(id),
 assigned_employee_id uuid NOT NULL REFERENCES employees(id), company_name varchar(180) NOT NULL,
 contact_name varchar(160) NOT NULL, email varchar(254), phone varchar(32), source varchar(80) NOT NULL,
 notes varchar(2000) NOT NULL, status varchar(24) NOT NULL CHECK (status IN ('New','Qualified','Contacted','Converted','Lost'))
);
CREATE INDEX IF NOT EXISTS ix_crm_leads_tenant_status_created ON crm_leads(tenant_id,status,created_at);
CREATE INDEX IF NOT EXISTS ix_crm_leads_tenant_assignee ON crm_leads(tenant_id,assigned_employee_id);
CREATE TABLE IF NOT EXISTS crm_lead_follow_ups (
 id uuid PRIMARY KEY, created_at timestamptz NOT NULL, updated_at timestamptz NOT NULL, version bigint NOT NULL,
 tenant_id uuid NOT NULL REFERENCES tenants(id), lead_id uuid NOT NULL REFERENCES crm_leads(id),
 employee_id uuid NOT NULL REFERENCES employees(id), scheduled_at timestamptz NOT NULL,
 notes varchar(2000) NOT NULL, outcome varchar(1000)
);
CREATE INDEX IF NOT EXISTS ix_crm_lead_follow_ups_tenant_lead_time
 ON crm_lead_follow_ups(tenant_id,lead_id,scheduled_at);
