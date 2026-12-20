-- Public onboarding applications are global platform records, not tenant-scoped data.
-- Only the separately credentialed platform role can read or mutate them.
CREATE TABLE public.tenant_onboarding_applications (
    id uuid PRIMARY KEY,
    company_name varchar(160) NOT NULL,
    industry varchar(100) NOT NULL,
    website varchar(512) NULL,
    owner_name varchar(160) NOT NULL,
    owner_email varchar(254) NOT NULL,
    owner_phone varchar(32) NULL,
    plan_id uuid NOT NULL REFERENCES public.subscription_plans(id) ON DELETE RESTRICT,
    billing_cycle varchar(16) NOT NULL,
    status varchar(16) NOT NULL,
    idempotency_key_hash varchar(64) NOT NULL,
    reviewed_at timestamptz NULL,
    reviewed_by_entra_tenant_id varchar(128) NULL,
    reviewed_by_entra_object_id varchar(128) NULL,
    review_reason varchar(1000) NULL,
    provisioned_tenant_id uuid NULL REFERENCES public.tenants(id) ON DELETE RESTRICT,
    verified_owner_entra_tenant_id varchar(128) NULL,
    verified_owner_entra_object_id varchar(128) NULL,
    owner_verified_at timestamptz NULL,
    created_at timestamptz NOT NULL,
    updated_at timestamptz NOT NULL,
    version bigint NOT NULL DEFAULT 1,
    CONSTRAINT ck_tenant_onboarding_billing_cycle CHECK (billing_cycle IN ('Monthly', 'Annual')),
    CONSTRAINT ck_tenant_onboarding_status CHECK (status IN ('Pending', 'Approved', 'Rejected')),
    CONSTRAINT ck_tenant_onboarding_owner_verification CHECK (
        (verified_owner_entra_tenant_id IS NULL AND verified_owner_entra_object_id IS NULL AND owner_verified_at IS NULL) OR
        (verified_owner_entra_tenant_id IS NOT NULL AND verified_owner_entra_object_id IS NOT NULL AND owner_verified_at IS NOT NULL)
    ),
    CONSTRAINT ck_tenant_onboarding_review_state CHECK (
        (status = 'Pending' AND reviewed_at IS NULL AND provisioned_tenant_id IS NULL) OR
        (status = 'Approved' AND reviewed_at IS NOT NULL AND provisioned_tenant_id IS NOT NULL) OR
        (status = 'Rejected' AND reviewed_at IS NOT NULL AND provisioned_tenant_id IS NULL)
    )
);

CREATE UNIQUE INDEX ux_tenant_onboarding_idempotency_hash
    ON public.tenant_onboarding_applications (idempotency_key_hash);
CREATE INDEX ix_tenant_onboarding_status_created
    ON public.tenant_onboarding_applications (status, created_at DESC);
CREATE INDEX ix_tenant_onboarding_owner_email_status
    ON public.tenant_onboarding_applications (owner_email, status);
CREATE UNIQUE INDEX ux_tenant_onboarding_provisioned_tenant
    ON public.tenant_onboarding_applications (provisioned_tenant_id)
    WHERE provisioned_tenant_id IS NOT NULL;

ALTER TABLE public.tenant_onboarding_applications ENABLE ROW LEVEL SECURITY;
ALTER TABLE public.tenant_onboarding_applications FORCE ROW LEVEL SECURITY;
GRANT SELECT, INSERT, UPDATE ON TABLE public.tenant_onboarding_applications TO aurqythguard_platform;
DROP POLICY IF EXISTS tenant_onboarding_platform_scope ON public.tenant_onboarding_applications;
CREATE POLICY tenant_onboarding_platform_scope
    ON public.tenant_onboarding_applications
    FOR ALL TO aurqythguard_platform
    USING (true) WITH CHECK (true);

REVOKE ALL ON TABLE public.tenant_onboarding_applications FROM PUBLIC, aurqythguard_app, aurqythguard_worker;
