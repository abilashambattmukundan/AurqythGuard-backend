-- Add an optimistic concurrency token so only one concurrent payroll publish can win.
ALTER TABLE payroll_records
    ADD COLUMN IF NOT EXISTS version integer NOT NULL DEFAULT 1;
