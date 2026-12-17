# Security baseline

- Require HTTPS outside local development.
- Inject JWT signing keys and all credentials from an external secret store; never commit production secrets.
- Access tokens are short-lived. Refresh tokens must be stored hashed, rotated on every use, and revoked on reuse. The current scaffold issues refresh tokens but does not yet persist or rotate them; login is not production-ready until that lifecycle is implemented.
- Add MFA, lockout, recovery controls, rate limiting and risk-based step-up authentication before public rollout.
- Tenant, employee and user scopes must come from validated claims, never client-supplied tenant IDs.
- Scope data queries by tenant and branch; evaluate PostgreSQL row-level security as defense in depth.
- Record audit entries for privileged writes without persisting credentials or raw tokens.
- Collect precise location only during explicit attendance or visit actions. No background employee tracking is included.
- Apply retention/deletion policy to location and evidence data. Encrypt backups and test restoration.
- Run dependency, secret, threat-model and penetration reviews before production.
