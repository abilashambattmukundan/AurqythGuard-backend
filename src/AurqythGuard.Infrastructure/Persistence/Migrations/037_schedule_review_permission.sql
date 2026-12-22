-- 037: separate schedule-exception review authority from schedule management.
-- Preserve existing access for roles that already held schedule.manage.
INSERT INTO permissions (id, created_at, updated_at, version, code, description)
VALUES (gen_random_uuid(), now(), now(), 1, 'schedule.review',
        'Approve or reject schedule exceptions within the caller permitted branch scope.')
ON CONFLICT (code) DO NOTHING;

INSERT INTO role_permissions (id, created_at, updated_at, version, role_id, permission_id)
SELECT gen_random_uuid(), now(), now(), 1, role_permission.role_id, review_permission.id
FROM role_permissions AS role_permission
JOIN permissions AS manage_permission ON manage_permission.id = role_permission.permission_id
    AND manage_permission.code = 'schedule.manage'
CROSS JOIN permissions AS review_permission
WHERE review_permission.code = 'schedule.review'
ON CONFLICT (role_id, permission_id) DO NOTHING;
