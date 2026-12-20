CREATE TABLE IF NOT EXISTS subscription_plans (
    id uuid PRIMARY KEY, created_at timestamptz NOT NULL, updated_at timestamptz NOT NULL, version bigint NOT NULL,
    code varchar(32) NOT NULL UNIQUE, name varchar(120) NOT NULL, description varchar(1000) NOT NULL,
    currency char(3) NOT NULL, monthly_price numeric(18,2) NOT NULL CHECK (monthly_price >= 0),
    annual_price numeric(18,2) NOT NULL CHECK (annual_price >= 0),
    max_employees integer NOT NULL CHECK (max_employees > 0),
    max_branches integer NOT NULL CHECK (max_branches > 0),
    trial_days integer NOT NULL CHECK (trial_days BETWEEN 0 AND 90),
    features_json jsonb NOT NULL DEFAULT '{}'::jsonb CHECK (jsonb_typeof(features_json) = 'object'),
    is_active boolean NOT NULL DEFAULT true
);
CREATE TABLE IF NOT EXISTS tenant_subscriptions (
    id uuid PRIMARY KEY, created_at timestamptz NOT NULL, updated_at timestamptz NOT NULL, version bigint NOT NULL,
    tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE RESTRICT,
    plan_id uuid NOT NULL REFERENCES subscription_plans(id) ON DELETE RESTRICT,
    billing_cycle varchar(16) NOT NULL CHECK (billing_cycle IN ('Monthly','Annual')),
    status varchar(16) NOT NULL CHECK (status IN ('Trial','Active','PastDue','Suspended','Cancelled','Expired')),
    starts_at timestamptz NOT NULL, current_period_ends_at timestamptz NOT NULL,
    trial_ends_at timestamptz, grace_period_ends_at timestamptz, cancelled_at timestamptz,
    cancel_at_period_end boolean NOT NULL DEFAULT false,
    external_customer_reference varchar(200), external_subscription_reference varchar(200),
    CHECK (current_period_ends_at > starts_at),
    CHECK (trial_ends_at IS NULL OR (trial_ends_at > starts_at AND trial_ends_at <= current_period_ends_at))
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_tenant_subscriptions_tenant ON tenant_subscriptions(tenant_id);
CREATE INDEX IF NOT EXISTS ix_tenant_subscriptions_status_period ON tenant_subscriptions(status,current_period_ends_at);
CREATE TABLE IF NOT EXISTS platform_audit_entries (
    id uuid PRIMARY KEY, created_at timestamptz NOT NULL, updated_at timestamptz NOT NULL, version bigint NOT NULL,
    actor_entra_tenant_id varchar(128) NOT NULL, actor_entra_object_id varchar(128) NOT NULL,
    action varchar(100) NOT NULL, resource_type varchar(100) NOT NULL, resource_id varchar(128) NOT NULL,
    details_json jsonb NOT NULL DEFAULT '{}'::jsonb, correlation_id varchar(128)
);
CREATE INDEX IF NOT EXISTS ix_platform_audit_created ON platform_audit_entries(created_at);
CREATE INDEX IF NOT EXISTS ix_platform_audit_actor ON platform_audit_entries(actor_entra_tenant_id,actor_entra_object_id,created_at);

INSERT INTO subscription_plans
(id,created_at,updated_at,version,code,name,description,currency,monthly_price,annual_price,max_employees,max_branches,trial_days,features_json,is_active)
VALUES
(gen_random_uuid(),now(),now(),1,'TRIAL','Trial','Time-limited evaluation plan','INR',0,0,10,1,14,'{"reports":true,"crm":true,"routePlanning":true,"payroll":false}'::jsonb,true),
(gen_random_uuid(),now(),now(),1,'STARTER','Starter','Core workforce and attendance management','INR',1999,19990,25,3,14,'{"reports":true,"crm":true,"routePlanning":true,"payroll":true}'::jsonb,true),
(gen_random_uuid(),now(),now(),1,'GROWTH','Growth','Advanced workforce and operations management','INR',4999,49990,100,10,14,'{"reports":true,"crm":true,"routePlanning":true,"payroll":true,"campaigns":true}'::jsonb,true),
(gen_random_uuid(),now(),now(),1,'ENTERPRISE','Enterprise','Configurable multi-branch enterprise plan','INR',14999,149990,1000,100,0,'{"reports":true,"crm":true,"routePlanning":true,"payroll":true,"campaigns":true,"prioritySupport":true}'::jsonb,true)
ON CONFLICT (code) DO NOTHING;

-- Existing tenants are given a 14-day trial only if they do not already have a subscription.
INSERT INTO tenant_subscriptions
(id,created_at,updated_at,version,tenant_id,plan_id,billing_cycle,status,starts_at,current_period_ends_at,trial_ends_at)
SELECT gen_random_uuid(),now(),now(),1,t.id,p.id,'Monthly','Trial',now(),now()+interval '14 days',now()+interval '14 days'
FROM tenants t CROSS JOIN subscription_plans p
WHERE p.code='TRIAL' AND NOT EXISTS (SELECT 1 FROM tenant_subscriptions s WHERE s.tenant_id=t.id);