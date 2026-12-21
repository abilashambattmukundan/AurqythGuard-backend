-- 030:
-- per-user notification channel/category preferences and explicit inbox acknowledgements.
ALTER TABLE users
    ADD COLUMN IF NOT EXISTS notification_preferences_json jsonb NOT NULL DEFAULT '{}'::jsonb;

ALTER TABLE notification_inbox
    ADD COLUMN IF NOT EXISTS acknowledged_at timestamptz NULL;
