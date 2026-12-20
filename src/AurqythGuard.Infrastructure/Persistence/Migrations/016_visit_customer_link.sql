-- Link field visits to a customer within the same tenant/branch.
ALTER TABLE visits ADD COLUMN IF NOT EXISTS customer_id uuid NULL;
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'fk_visits_customer') THEN
        ALTER TABLE visits ADD CONSTRAINT fk_visits_customer
            FOREIGN KEY (customer_id) REFERENCES customers(id) ON DELETE RESTRICT;
    END IF;
END $$;
CREATE INDEX IF NOT EXISTS ix_visits_tenant_customer_planned
    ON visits (tenant_id, customer_id, planned_at)
    WHERE customer_id IS NOT NULL;
