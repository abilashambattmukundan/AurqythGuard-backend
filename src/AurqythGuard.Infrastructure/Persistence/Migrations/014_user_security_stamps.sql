-- Add a per-user security stamp so credential and employment changes revoke
-- already-issued access JWTs immediately on the next API request.
ALTER TABLE users
    ADD COLUMN security_stamp varchar(64);

UPDATE users
SET security_stamp = md5(random()::text || clock_timestamp()::text || id::text)
WHERE security_stamp IS NULL;

ALTER TABLE users
    ALTER COLUMN security_stamp SET NOT NULL;

ALTER TABLE users
    ADD CONSTRAINT ck_users_security_stamp_nonempty
    CHECK (length(security_stamp) BETWEEN 1 AND 64);
