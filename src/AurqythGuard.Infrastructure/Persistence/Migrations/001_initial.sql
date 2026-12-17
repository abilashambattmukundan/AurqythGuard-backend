-- Operator-controlled initial PostgreSQL schema (idempotent create statements).
CREATE TABLE IF NOT EXISTS tenants (id uuid PRIMARY KEY,created_at timestamptz NOT NULL,updated_at timestamptz NOT NULL,version bigint NOT NULL,name varchar(160) NOT NULL,code varchar(32) NOT NULL UNIQUE,is_active boolean NOT NULL);
CREATE TABLE IF NOT EXISTS branches (id uuid PRIMARY KEY,created_at timestamptz NOT NULL,updated_at timestamptz NOT NULL,version bigint NOT NULL,tenant_id uuid NOT NULL REFERENCES tenants(id),name varchar(160) NOT NULL,code varchar(32) NOT NULL,time_zone_id varchar(80) NOT NULL,is_active boolean NOT NULL,UNIQUE(tenant_id,code));
CREATE TABLE IF NOT EXISTS employees (id uuid PRIMARY KEY,created_at timestamptz NOT NULL,updated_at timestamptz NOT NULL,version bigint NOT NULL,tenant_id uuid NOT NULL REFERENCES tenants(id),branch_id uuid NOT NULL REFERENCES branches(id),employee_code varchar(32) NOT NULL,first_name varchar(100) NOT NULL,last_name varchar(100) NOT NULL,email varchar(254) NOT NULL,phone varchar(32) NOT NULL,status varchar(32) NOT NULL,joining_date date,UNIQUE(tenant_id,employee_code));
CREATE INDEX IF NOT EXISTS ix_employees_tenant_email ON employees(tenant_id,email);
CREATE TABLE IF NOT EXISTS users (id uuid PRIMARY KEY,created_at timestamptz NOT NULL,updated_at timestamptz NOT NULL,version bigint NOT NULL,tenant_id uuid NOT NULL REFERENCES tenants(id),employee_id uuid NOT NULL REFERENCES employees(id),email varchar(254) NOT NULL,normalized_email varchar(254) NOT NULL,password_hash varchar(512) NOT NULL,display_name varchar(160) NOT NULL,is_active boolean NOT NULL,mfa_enabled boolean NOT NULL,last_login_at timestamptz,UNIQUE(tenant_id,normalized_email),UNIQUE(tenant_id,employee_id));
CREATE TABLE IF NOT EXISTS roles (id uuid PRIMARY KEY,created_at timestamptz NOT NULL,updated_at timestamptz NOT NULL,version bigint NOT NULL,tenant_id uuid NOT NULL REFERENCES tenants(id),name varchar(100) NOT NULL,normalized_name varchar(100) NOT NULL,description varchar(500) NOT NULL,UNIQUE(tenant_id,normalized_name));
CREATE TABLE IF NOT EXISTS permissions (id uuid PRIMARY KEY,created_at timestamptz NOT NULL,updated_at timestamptz NOT NULL,version bigint NOT NULL,code varchar(128) NOT NULL UNIQUE,description varchar(500) NOT NULL);
CREATE TABLE IF NOT EXISTS user_roles (id uuid PRIMARY KEY,created_at timestamptz NOT NULL,updated_at timestamptz NOT NULL,version bigint NOT NULL,tenant_id uuid NOT NULL REFERENCES tenants(id),user_id uuid NOT NULL REFERENCES users(id),role_id uuid NOT NULL REFERENCES roles(id),UNIQUE(tenant_id,user_id,role_id));
CREATE TABLE IF NOT EXISTS role_permissions (id uuid PRIMARY KEY,created_at timestamptz NOT NULL,updated_at timestamptz NOT NULL,version bigint NOT NULL,role_id uuid NOT NULL REFERENCES roles(id),permission_id uuid NOT NULL REFERENCES permissions(id),UNIQUE(role_id,permission_id));
CREATE TABLE IF NOT EXISTS refresh_tokens (id uuid PRIMARY KEY,created_at timestamptz NOT NULL,updated_at timestamptz NOT NULL,version bigint NOT NULL,tenant_id uuid NOT NULL REFERENCES tenants(id),user_id uuid NOT NULL REFERENCES users(id),token_hash varchar(64) NOT NULL UNIQUE,expires_at timestamptz NOT NULL,revoked_at timestamptz,replaced_by_token_hash varchar(64),device_id varchar(128),user_agent varchar(512),ip_address varchar(64));
CREATE INDEX IF NOT EXISTS ix_refresh_tokens_user_active ON refresh_tokens(tenant_id,user_id,expires_at) WHERE revoked_at IS NULL;
CREATE TABLE IF NOT EXISTS attendance_records (id uuid PRIMARY KEY,created_at timestamptz NOT NULL,updated_at timestamptz NOT NULL,version bigint NOT NULL,tenant_id uuid NOT NULL REFERENCES tenants(id),branch_id uuid NOT NULL REFERENCES branches(id),employee_id uuid NOT NULL REFERENCES employees(id),event_type varchar(32) NOT NULL,occurred_at timestamptz NOT NULL,received_at timestamptz NOT NULL,source varchar(32) NOT NULL,idempotency_key varchar(128) NOT NULL,latitude double precision,longitude double precision,accuracy_meters double precision,evidence_reference varchar(512),status varchar(32) NOT NULL,review_reason varchar(500),UNIQUE(tenant_id,employee_id,idempotency_key));
CREATE INDEX IF NOT EXISTS ix_attendance_tenant_employee_time ON attendance_records(tenant_id,employee_id,occurred_at);
CREATE TABLE IF NOT EXISTS qr_challenges (id uuid PRIMARY KEY,created_at timestamptz NOT NULL,updated_at timestamptz NOT NULL,version bigint NOT NULL,tenant_id uuid NOT NULL REFERENCES tenants(id),branch_id uuid NOT NULL REFERENCES branches(id),token_hash varchar(128) NOT NULL UNIQUE,expires_at timestamptz NOT NULL,redeemed_at timestamptz,redeemed_by_employee_id uuid REFERENCES employees(id));
CREATE INDEX IF NOT EXISTS ix_qr_challenges_scope_expiry ON qr_challenges(tenant_id,branch_id,expires_at);
CREATE TABLE IF NOT EXISTS work_schedules (id uuid PRIMARY KEY,created_at timestamptz NOT NULL,updated_at timestamptz NOT NULL,version bigint NOT NULL,tenant_id uuid NOT NULL REFERENCES tenants(id),branch_id uuid NOT NULL REFERENCES branches(id),employee_id uuid NOT NULL REFERENCES employees(id),day_of_week integer NOT NULL,start_time time NOT NULL,end_time time NOT NULL,time_zone_id varchar(80) NOT NULL,crosses_midnight boolean NOT NULL);
CREATE INDEX IF NOT EXISTS ix_work_schedules_employee_day ON work_schedules(tenant_id,employee_id,day_of_week);
CREATE TABLE IF NOT EXISTS visits (id uuid PRIMARY KEY,created_at timestamptz NOT NULL,updated_at timestamptz NOT NULL,version bigint NOT NULL,tenant_id uuid NOT NULL REFERENCES tenants(id),employee_id uuid NOT NULL REFERENCES employees(id),title varchar(180) NOT NULL,planned_at timestamptz NOT NULL,state varchar(32) NOT NULL);
CREATE INDEX IF NOT EXISTS ix_visits_employee_planned ON visits(tenant_id,employee_id,planned_at);
CREATE TABLE IF NOT EXISTS employee_requests (id uuid PRIMARY KEY,created_at timestamptz NOT NULL,updated_at timestamptz NOT NULL,version bigint NOT NULL,tenant_id uuid NOT NULL REFERENCES tenants(id),employee_id uuid NOT NULL REFERENCES employees(id),category varchar(80) NOT NULL,description varchar(2000) NOT NULL,state varchar(32) NOT NULL,resolved_by uuid,resolution_note varchar(1000));
CREATE INDEX IF NOT EXISTS ix_employee_requests_state ON employee_requests(tenant_id,employee_id,state);
CREATE TABLE IF NOT EXISTS expense_claims (id uuid PRIMARY KEY,created_at timestamptz NOT NULL,updated_at timestamptz NOT NULL,version bigint NOT NULL,tenant_id uuid NOT NULL REFERENCES tenants(id),employee_id uuid NOT NULL REFERENCES employees(id),amount numeric(18,2) NOT NULL,currency char(3) NOT NULL,description varchar(1000) NOT NULL,state varchar(32) NOT NULL);
CREATE INDEX IF NOT EXISTS ix_expense_claims_state ON expense_claims(tenant_id,employee_id,state);
CREATE TABLE IF NOT EXISTS audit_entries (id uuid PRIMARY KEY,created_at timestamptz NOT NULL,updated_at timestamptz NOT NULL,version bigint NOT NULL,tenant_id uuid NOT NULL REFERENCES tenants(id),actor_user_id uuid,action varchar(100) NOT NULL,resource_type varchar(100) NOT NULL,resource_id varchar(128) NOT NULL,correlation_id varchar(128));
CREATE INDEX IF NOT EXISTS ix_audit_entries_tenant_created ON audit_entries(tenant_id,created_at);

CREATE TABLE IF NOT EXISTS geofences (
 id uuid PRIMARY KEY,created_at timestamptz NOT NULL,updated_at timestamptz NOT NULL,version bigint NOT NULL,
 tenant_id uuid NOT NULL REFERENCES tenants(id),branch_id uuid NOT NULL REFERENCES branches(id),
 latitude double precision NOT NULL,longitude double precision NOT NULL,radius_meters double precision NOT NULL,
 max_accuracy_meters double precision NOT NULL,is_enabled boolean NOT NULL,UNIQUE(tenant_id,branch_id)
);
CREATE TABLE IF NOT EXISTS attendance_correction_requests (
 id uuid PRIMARY KEY,created_at timestamptz NOT NULL,updated_at timestamptz NOT NULL,version bigint NOT NULL,
 tenant_id uuid NOT NULL REFERENCES tenants(id),employee_id uuid NOT NULL REFERENCES employees(id),
 attendance_record_id uuid NOT NULL REFERENCES attendance_records(id),proposed_time timestamptz NOT NULL,
 reason varchar(1000) NOT NULL,state varchar(32) NOT NULL,reviewed_by uuid,reviewed_at timestamptz,review_note varchar(1000)
);
CREATE INDEX IF NOT EXISTS ix_attendance_corrections_employee_state ON attendance_correction_requests(tenant_id,employee_id,state);
CREATE TABLE IF NOT EXISTS task_assignments (
 id uuid PRIMARY KEY,created_at timestamptz NOT NULL,updated_at timestamptz NOT NULL,version bigint NOT NULL,
 tenant_id uuid NOT NULL REFERENCES tenants(id),branch_id uuid NOT NULL REFERENCES branches(id),employee_id uuid NOT NULL REFERENCES employees(id),
 title varchar(180) NOT NULL,description varchar(2000) NOT NULL,due_at timestamptz,status varchar(32) NOT NULL,completed_at timestamptz
);
CREATE INDEX IF NOT EXISTS ix_task_assignments_employee_status_due ON task_assignments(tenant_id,employee_id,status,due_at);
CREATE TABLE IF NOT EXISTS leave_requests (
 id uuid PRIMARY KEY,created_at timestamptz NOT NULL,updated_at timestamptz NOT NULL,version bigint NOT NULL,
 tenant_id uuid NOT NULL REFERENCES tenants(id),employee_id uuid NOT NULL REFERENCES employees(id),
 start_date date NOT NULL,end_date date NOT NULL,leave_type varchar(80) NOT NULL,reason varchar(2000) NOT NULL,
 state varchar(32) NOT NULL,reviewed_by uuid,reviewed_at timestamptz,review_note varchar(1000)
);
CREATE INDEX IF NOT EXISTS ix_leave_requests_employee_state ON leave_requests(tenant_id,employee_id,state);
CREATE TABLE IF NOT EXISTS device_registrations (
 id uuid PRIMARY KEY,created_at timestamptz NOT NULL,updated_at timestamptz NOT NULL,version bigint NOT NULL,
 tenant_id uuid NOT NULL REFERENCES tenants(id),employee_id uuid NOT NULL REFERENCES employees(id),
 device_id varchar(128) NOT NULL,platform varchar(32) NOT NULL,public_key_hash varchar(128) NOT NULL,
 last_seen_at timestamptz NOT NULL,revoked_at timestamptz,UNIQUE(tenant_id,employee_id,device_id)
);
CREATE TABLE IF NOT EXISTS notification_outbox (
 id uuid PRIMARY KEY,created_at timestamptz NOT NULL,updated_at timestamptz NOT NULL,version bigint NOT NULL,
 tenant_id uuid NOT NULL REFERENCES tenants(id),user_id uuid,channel varchar(40) NOT NULL,template varchar(120) NOT NULL,
 payload jsonb NOT NULL,state varchar(32) NOT NULL,attempt_count integer NOT NULL,next_attempt_at timestamptz NOT NULL,
 delivered_at timestamptz,last_error varchar(2000)
);
CREATE INDEX IF NOT EXISTS ix_notification_outbox_state_next_attempt ON notification_outbox(state,next_attempt_at);

CREATE TABLE IF NOT EXISTS password_reset_tokens (
 id uuid PRIMARY KEY, created_at timestamptz NOT NULL, updated_at timestamptz NOT NULL, version bigint NOT NULL,
 tenant_id uuid NOT NULL REFERENCES tenants(id), user_id uuid NOT NULL REFERENCES users(id),
 token_hash varchar(64) NOT NULL UNIQUE, expires_at timestamptz NOT NULL, used_at timestamptz
);
CREATE INDEX IF NOT EXISTS ix_password_reset_user_expiry ON password_reset_tokens(tenant_id,user_id,expires_at);
CREATE TABLE IF NOT EXISTS employee_invitations (
 id uuid PRIMARY KEY, created_at timestamptz NOT NULL, updated_at timestamptz NOT NULL, version bigint NOT NULL,
 tenant_id uuid NOT NULL REFERENCES tenants(id), employee_id uuid NOT NULL REFERENCES employees(id),
 email varchar(254) NOT NULL, token_hash varchar(64) NOT NULL UNIQUE, expires_at timestamptz NOT NULL,
 invited_by uuid NOT NULL, accepted_at timestamptz
);
CREATE INDEX IF NOT EXISTS ix_employee_invitation_scope ON employee_invitations(tenant_id,employee_id,expires_at);
CREATE TABLE IF NOT EXISTS mfa_recovery_codes (
 id uuid PRIMARY KEY, created_at timestamptz NOT NULL, updated_at timestamptz NOT NULL, version bigint NOT NULL,
 tenant_id uuid NOT NULL REFERENCES tenants(id), user_id uuid NOT NULL REFERENCES users(id),
 code_hash varchar(64) NOT NULL, used_at timestamptz, UNIQUE(tenant_id,user_id,code_hash)
);
CREATE TABLE IF NOT EXISTS payroll_records (
 id uuid PRIMARY KEY, created_at timestamptz NOT NULL, updated_at timestamptz NOT NULL, version bigint NOT NULL,
 tenant_id uuid NOT NULL REFERENCES tenants(id), employee_id uuid NOT NULL REFERENCES employees(id),
 year integer NOT NULL, month integer NOT NULL, gross_amount numeric(18,2) NOT NULL,
 deduction_amount numeric(18,2) NOT NULL, net_amount numeric(18,2) NOT NULL,
 currency char(3) NOT NULL, reference varchar(120) NOT NULL, state varchar(24) NOT NULL, published_at timestamptz,
 UNIQUE(tenant_id,employee_id,year,month)
);
CREATE TABLE IF NOT EXISTS employee_documents (
 id uuid PRIMARY KEY, created_at timestamptz NOT NULL, updated_at timestamptz NOT NULL, version bigint NOT NULL,
 tenant_id uuid NOT NULL REFERENCES tenants(id), employee_id uuid NOT NULL REFERENCES employees(id),
 name varchar(240) NOT NULL, content_type varchar(120) NOT NULL, storage_key varchar(512) NOT NULL,
 size_bytes bigint NOT NULL, uploaded_by uuid NOT NULL, deleted_at timestamptz
);
CREATE INDEX IF NOT EXISTS ix_employee_documents_scope ON employee_documents(tenant_id,employee_id,deleted_at);

ALTER TABLE users ADD COLUMN IF NOT EXISTS mfa_secret_protected varchar(2048);
ALTER TABLE users ADD COLUMN IF NOT EXISTS entra_object_id varchar(128);
ALTER TABLE users ADD COLUMN IF NOT EXISTS entra_tenant_id varchar(128);
CREATE UNIQUE INDEX IF NOT EXISTS ux_users_entra_identity ON users(entra_tenant_id, entra_object_id) WHERE entra_object_id IS NOT NULL;
ALTER TABLE expense_claims ADD COLUMN IF NOT EXISTS reviewed_by uuid;
ALTER TABLE expense_claims ADD COLUMN IF NOT EXISTS reviewed_at timestamptz;
ALTER TABLE expense_claims ADD COLUMN IF NOT EXISTS review_note varchar(1000);

ALTER TABLE users ADD COLUMN IF NOT EXISTS failed_login_attempts integer NOT NULL DEFAULT 0;
ALTER TABLE users ADD COLUMN IF NOT EXISTS locked_until timestamptz;

CREATE TABLE IF NOT EXISTS schedule_exceptions (
 id uuid PRIMARY KEY, created_at timestamptz NOT NULL, updated_at timestamptz NOT NULL, version bigint NOT NULL,
 tenant_id uuid NOT NULL REFERENCES tenants(id), branch_id uuid NOT NULL REFERENCES branches(id),
 employee_id uuid NOT NULL REFERENCES employees(id), date date NOT NULL, type varchar(32) NOT NULL,
 reason varchar(1000) NOT NULL, start_time time, end_time time, created_by uuid NOT NULL REFERENCES users(id),
 CHECK ((type = 'ShiftOverride' AND start_time IS NOT NULL AND end_time IS NOT NULL AND end_time > start_time)
     OR (type <> 'ShiftOverride' AND start_time IS NULL AND end_time IS NULL))
);
CREATE INDEX IF NOT EXISTS ix_schedule_exceptions_tenant_employee_date
 ON schedule_exceptions(tenant_id, employee_id, date);
