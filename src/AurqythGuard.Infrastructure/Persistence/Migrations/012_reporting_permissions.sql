INSERT INTO permissions (id, created_at, updated_at, version, code, description)
VALUES
    (gen_random_uuid(), now(), now(), 1, 'reports.read', 'Read tenant-scoped operational reports.'),
    (gen_random_uuid(), now(), now(), 1, 'reports.export', 'Export tenant-scoped operational data as audited CSV files.')
ON CONFLICT (code) DO NOTHING;

INSERT INTO role_permissions (id, created_at, updated_at, version, role_id, permission_id)
SELECT gen_random_uuid(), now(), now(), 1, role.id, permission.id
FROM roles AS role
JOIN permissions AS permission ON permission.code IN ('reports.read', 'reports.export')
WHERE role.normalized_name = 'OWNER'
ON CONFLICT (role_id, permission_id) DO NOTHING;
