# Security baseline and current controls

## Implemented controls
- JWT bearer access tokens with issuer, audience, signing-key and lifetime validation when a 32-byte-or-longer signing key is configured.
- Refresh tokens are stored as SHA-256 hashes. Rotation replaces the old token; replay detection revokes active sessions for that user.
- Passwords use versioned PBKDF2-HMAC-SHA256 hashes with random salts and fixed-time verification.
- First-tenant bootstrap requires a server-side enrollment secret, fixed-time comparison, a PostgreSQL transaction advisory lock, rate limiting and permanent closure after a tenant exists.
- Permission claims are resolved from tenant role/permission joins. Tenant scope for employee operations is derived from validated claims.
- Attendance idempotency is enforced by a tenant/employee unique key. QR challenge tokens are high entropy and only token hashes are stored.
- GPS attendance requires coordinates and accuracy; configured branch geofences are checked. Location is requested only for explicit attendance actions.
- Login/refresh, bootstrap and QR endpoints have per-IP fixed-window rate limits; baseline anti-sniffing, framing and referrer headers are set.
- Refresh-token revocation is scoped to the authenticated tenant and user.

## Remaining security work
- MFA/TOTP, password recovery, invitations, account lockout and device-bound session enforcement are not yet implemented.
- PostgreSQL row-level security and cross-tenant integration tests are still required; application query filters alone are not defense in depth.
- `AuditWriter` exists, but not every sensitive mutation writes an audit entry yet.
- The outbox worker retries messages, but its configured sender only logs metadata; real FCM/APNs/email/SMS adapters and secret-store credentials remain to be added.
- Add HTTPS redirection/HSTS and an environment-specific CORS allowlist before public deployment.
- Validate QR/session concurrency, offline sync races, schedules and geofences against PostgreSQL integration tests.
- Define location/evidence retention and deletion policy. No background location tracking or OS-wide mobile application lockout is implemented.
- Perform secret/dependency scanning, threat modeling, penetration testing, encrypted backup and restore drills before production.

Never store plaintext passwords, raw refresh tokens, signing keys, enrollment secrets or provider credentials in source control or application logs.
