-- Tenant-scoped territory and field route planning.
CREATE TABLE IF NOT EXISTS territories (
    id uuid PRIMARY KEY,
    created_at timestamptz NOT NULL,
    updated_at timestamptz NOT NULL,
    version bigint NOT NULL,
    tenant_id uuid NOT NULL REFERENCES tenants(id),
    branch_id uuid NOT NULL REFERENCES branches(id),
    name varchar(120) NOT NULL,
    code varchar(32) NOT NULL,
    description varchar(1000),
    is_active boolean NOT NULL DEFAULT true
);
CREATE UNIQUE INDEX IF NOT EXISTS ix_territories_tenant_branch_code
    ON territories(tenant_id, branch_id, code);

CREATE TABLE IF NOT EXISTS route_plans (
    id uuid PRIMARY KEY,
    created_at timestamptz NOT NULL,
    updated_at timestamptz NOT NULL,
    version bigint NOT NULL,
    tenant_id uuid NOT NULL REFERENCES tenants(id),
    branch_id uuid NOT NULL REFERENCES branches(id),
    employee_id uuid NOT NULL REFERENCES employees(id),
    territory_id uuid REFERENCES territories(id),
    name varchar(160) NOT NULL,
    planned_date date NOT NULL,
    status varchar(24) NOT NULL CHECK (status IN ('Draft', 'Published', 'InProgress', 'Completed', 'Cancelled')),
    published_at timestamptz,
    started_at timestamptz,
    completed_at timestamptz
);
CREATE INDEX IF NOT EXISTS ix_route_plans_tenant_date_employee
    ON route_plans(tenant_id, planned_date, employee_id);

CREATE TABLE IF NOT EXISTS route_stops (
    id uuid PRIMARY KEY,
    created_at timestamptz NOT NULL,
    updated_at timestamptz NOT NULL,
    version bigint NOT NULL,
    tenant_id uuid NOT NULL REFERENCES tenants(id),
    route_plan_id uuid NOT NULL REFERENCES route_plans(id) ON DELETE CASCADE,
    sequence integer NOT NULL CHECK (sequence BETWEEN 1 AND 500),
    title varchar(160) NOT NULL,
    address varchar(500) NOT NULL,
    latitude double precision NOT NULL CHECK (latitude BETWEEN -90 AND 90),
    longitude double precision NOT NULL CHECK (longitude BETWEEN -180 AND 180),
    customer_id uuid REFERENCES customers(id),
    lead_id uuid REFERENCES crm_leads(id),
    planned_arrival timestamptz,
    arrived_at timestamptz,
    completed_at timestamptz,
    status varchar(24) NOT NULL CHECK (status IN ('Pending', 'Arrived', 'Completed', 'Skipped')),
    CONSTRAINT ck_route_stop_single_target CHECK (customer_id IS NULL OR lead_id IS NULL),
    CONSTRAINT uq_route_stop_sequence UNIQUE (tenant_id, route_plan_id, sequence)
);
CREATE INDEX IF NOT EXISTS ix_route_stops_tenant_route_status
    ON route_stops(tenant_id, route_plan_id, status);
