-- CRM campaigns, recipient snapshots and auditable lead marketing consent.
ALTER TABLE crm_leads
    ADD COLUMN IF NOT EXISTS marketing_consent boolean NOT NULL DEFAULT false,
    ADD COLUMN IF NOT EXISTS marketing_consent_at timestamptz,
    ADD COLUMN IF NOT EXISTS marketing_consent_revoked_at timestamptz,
    ADD COLUMN IF NOT EXISTS marketing_consent_source varchar(120);

CREATE INDEX IF NOT EXISTS ix_crm_leads_tenant_marketing_consent
    ON crm_leads(tenant_id, marketing_consent);

CREATE TABLE IF NOT EXISTS crm_campaigns (
    id uuid PRIMARY KEY,
    created_at timestamptz NOT NULL,
    updated_at timestamptz NOT NULL,
    version bigint NOT NULL,
    tenant_id uuid NOT NULL REFERENCES tenants(id),
    name varchar(160) NOT NULL,
    channel varchar(16) NOT NULL CHECK (channel IN ('Email', 'Sms')),
    subject varchar(200) NOT NULL,
    body varchar(10000) NOT NULL,
    branch_id uuid REFERENCES branches(id),
    target_lead_status varchar(24),
    scheduled_at timestamptz,
    activated_at timestamptz,
    completed_at timestamptz,
    status varchar(24) NOT NULL CHECK (status IN ('Draft', 'Active', 'Paused', 'Completed', 'Cancelled'))
);
CREATE INDEX IF NOT EXISTS ix_crm_campaigns_tenant_status_created
    ON crm_campaigns(tenant_id, status, created_at DESC);

CREATE TABLE IF NOT EXISTS crm_campaign_recipients (
    id uuid PRIMARY KEY,
    created_at timestamptz NOT NULL,
    updated_at timestamptz NOT NULL,
    version bigint NOT NULL,
    tenant_id uuid NOT NULL REFERENCES tenants(id),
    campaign_id uuid NOT NULL REFERENCES crm_campaigns(id),
    lead_id uuid NOT NULL REFERENCES crm_leads(id),
    destination varchar(254) NOT NULL,
    status varchar(24) NOT NULL CHECK (status IN ('Pending', 'Sent', 'Delivered', 'Failed', 'Skipped')),
    sent_at timestamptz,
    delivered_at timestamptz,
    failure_reason varchar(500),
    CONSTRAINT uq_crm_campaign_recipient UNIQUE (tenant_id, campaign_id, lead_id)
);
CREATE INDEX IF NOT EXISTS ix_crm_campaign_recipients_tenant_campaign_status
    ON crm_campaign_recipients(tenant_id, campaign_id, status);
