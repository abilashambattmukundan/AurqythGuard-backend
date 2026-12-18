-- Payroll calculation snapshots preserve the exact component values and statutory configuration
-- used at calculation time. Rates remain tenant-configured and are not hard-coded here.
ALTER TABLE payroll_records
    ADD COLUMN IF NOT EXISTS breakdown_json jsonb;

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conname = 'ck_payroll_records_breakdown_object'
          AND conrelid = 'payroll_records'::regclass
    ) THEN
        ALTER TABLE payroll_records
            ADD CONSTRAINT ck_payroll_records_breakdown_object
            CHECK (breakdown_json IS NULL OR jsonb_typeof(breakdown_json) = 'object');
    END IF;
END $$;
