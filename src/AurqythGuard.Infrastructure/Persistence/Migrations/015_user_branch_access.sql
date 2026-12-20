CREATE TABLE IF NOT EXISTS user_branch_access (
    id uuid PRIMARY KEY,
    created_at timestamptz NOT NULL,
    updated_at timestamptz NOT NULL,
    version bigint NOT NULL,
    tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE RESTRICT,
    user_id uuid NOT NULL REFERENCES users(id) ON DELETE RESTRICT,
    branch_id uuid NOT NULL REFERENCES branches(id) ON DELETE RESTRICT,
    granted_by_user_id uuid NOT NULL REFERENCES users(id) ON DELETE RESTRICT,
    revoked_at timestamptz,
    revoked_by_user_id uuid REFERENCES users(id) ON DELETE RESTRICT
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_user_branch_access_active
    ON user_branch_access(tenant_id, user_id, branch_id)
    WHERE revoked_at IS NULL;
CREATE INDEX IF NOT EXISTS ix_user_branch_access_branch_user
    ON user_branch_access(tenant_id, branch_id, user_id);

-- Existing tenant owners receive the permission to administer selected-branch grants.
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM tenants) THEN
        INSERT INTO permissions (id, created_at, updated_at, version, code, description)
        VALUES
            (gen_random_uuid(), now(), now(), 1, 'branch.access.manage',
                'Grant and revoke explicit additional branch access for tenant users.'),
            (gen_random_uuid(), now(), now(), 1, 'branch.access.all',
                'Access all branches within the tenant.')
        ON CONFLICT (code) DO NOTHING;

        INSERT INTO role_permissions (id, created_at, updated_at, version, role_id, permission_id)
        SELECT gen_random_uuid(), now(), now(), 1, role.id, permission.id
        FROM roles AS role
        JOIN permissions AS permission ON permission.code IN ('branch.access.manage', 'branch.access.all')
        WHERE role.normalized_name = 'OWNER'
        ON CONFLICT (role_id, permission_id) DO NOTHING;
    END IF;
END $$;
