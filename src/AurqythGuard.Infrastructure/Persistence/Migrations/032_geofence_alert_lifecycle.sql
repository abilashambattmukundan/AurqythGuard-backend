-- 032: tenant/branch-scoped geofence breach alerts with cooldown deduplication.
CREATE TABLE IF NOT EXISTS geofence_alerts (
    id uuid PRIMARY KEY,
    tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE RESTRICT,
    branch_id uuid NOT NULL REFERENCES branches(id) ON DELETE RESTRICT,
    geofence_id uuid NOT NULL REFERENCES geofences(id) ON DELETE RESTRICT,
    employee_id uuid NOT NULL REFERENCES employees(id) ON DELETE RESTRICT,
    deduplication_key varchar(64) NOT NULL,
    observed_at timestamptz NOT NULL,
    distance_outside_meters double precision NOT NULL CHECK (distance_outside_meters >= 0 AND distance_outside_meters <= 100000),
    status varchar(24) NOT NULL CHECK (status IN ('Open', 'Acknowledged', 'Resolved')),
    acknowledged_by_user_id uuid NULL REFERENCES users(id) ON DELETE RESTRICT,
    acknowledged_at timestamptz NULL,
    resolved_by_user_id uuid NULL REFERENCES users(id) ON DELETE RESTRICT,
    resolved_at timestamptz NULL,
    resolution_note varchar(1000) NULL,
    created_at timestamptz NOT NULL,
    updated_at timestamptz NOT NULL,
    version bigint NOT NULL DEFAULT 1,
    CONSTRAINT uq_geofence_alerts_tenant_dedup UNIQUE (tenant_id, deduplication_key),
    CONSTRAINT ck_geofence_alerts_ack_state CHECK (
        (status = 'Open' AND acknowledged_at IS NULL AND resolved_at IS NULL) OR
        (status = 'Acknowledged' AND acknowledged_at IS NOT NULL AND resolved_at IS NULL) OR
        (status = 'Resolved' AND resolved_at IS NOT NULL)
    )
);
CREATE INDEX IF NOT EXISTS ix_geofence_alerts_tenant_branch_status_observed
    ON geofence_alerts (tenant_id, branch_id, status, observed_at DESC);
CREATE INDEX IF NOT EXISTS ix_geofence_alerts_tenant_employee_observed
    ON geofence_alerts (tenant_id, employee_id, observed_at DESC);

ALTER TABLE geofences
    ADD COLUMN IF NOT EXISTS alert_enabled boolean NOT NULL DEFAULT false,
    ADD COLUMN IF NOT EXISTS alert_minimum_outside_meters double precision NOT NULL DEFAULT 25
        CHECK (alert_minimum_outside_meters >= 0 AND alert_minimum_outside_meters <= 10000),
    ADD COLUMN IF NOT EXISTS alert_cooldown_minutes integer NOT NULL DEFAULT 30
        CHECK (alert_cooldown_minutes BETWEEN 1 AND 1440);

GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE public.geofence_alerts TO aurqythguard_app;
ALTER TABLE public.geofence_alerts ENABLE ROW LEVEL SECURITY;
ALTER TABLE public.geofence_alerts FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS tenant_scope_app ON public.geofence_alerts;
CREATE POLICY tenant_scope_app ON public.geofence_alerts
    FOR ALL TO aurqythguard_app
    USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
