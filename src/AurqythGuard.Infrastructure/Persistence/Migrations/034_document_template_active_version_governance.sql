-- 034: only one active immutable template version per tenant and template code.
WITH ranked AS (
    SELECT id,
           row_number() OVER (PARTITION BY tenant_id, code ORDER BY version_number DESC, created_at DESC, id DESC) AS position
    FROM document_templates
    WHERE is_active = true
)
UPDATE document_templates AS template
SET is_active = false, updated_at = now(), version = version + 1
FROM ranked
WHERE template.id = ranked.id AND ranked.position > 1;

CREATE UNIQUE INDEX IF NOT EXISTS ux_document_templates_tenant_code_active
    ON document_templates (tenant_id, code)
    WHERE is_active = true;
