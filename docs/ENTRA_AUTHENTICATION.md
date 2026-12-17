# Microsoft Entra ID administrator authentication

## Provider policy

The following internal roles must use Microsoft Entra ID: Company Owner (`Owner`), Company Admin, HR Admin, and FieldGuard Super Admin (`Super Admin`). Field Manager, Regional Manager, Finance Manager, Auditor, Field Employee and Customer continue to use application-managed tenant-code/email/password authentication (with optional MFA).

## Azure app registration

1. Create a single-tenant Microsoft Entra application registration for AurqythGuard's web client.
2. Configure the SPA redirect URI to the deployed frontend origin (and the local development origin when needed).
3. Use OpenID Connect `openid profile email` scopes. Do not create a client secret in the browser.
4. Create a separate API app registration and expose a delegated `access_as_user` scope. Configure backend `Entra:TenantId` with the directory tenant GUID and `Entra:ApiClientId` with the API app registration's client ID. Configure frontend `VITE_ENTRA_TENANT_ID`, `VITE_ENTRA_CLIENT_ID` (SPA client ID), and `VITE_ENTRA_API_SCOPE` (for example `api://<api-client-id>/access_as_user`). Authorize the SPA registration for that delegated API scope.
5. Keep the API HTTPS-only in production and configure the exact frontend origin in CORS.

## Link administrator directory identities

The API intentionally does not auto-link by email. A trusted deployment operator must verify the administrator's directory object ID (`oid`) and directory tenant ID (`tid`) and link them to the existing internal user. Apply the following statement through the controlled database deployment process, substituting verified identifiers:

```sql
UPDATE users
SET entra_object_id = '<verified-oid>', entra_tenant_id = '<verified-tid>', updated_at = now()
WHERE id = '<internal-user-id>' AND tenant_id = '<aurqyth-tenant-id>'
  AND EXISTS (
    SELECT 1 FROM user_roles ur JOIN roles r ON r.id = ur.role_id
    WHERE ur.user_id = users.id AND ur.tenant_id = users.tenant_id
      AND upper(r.normalized_name) IN ('OWNER','COMPANY OWNER','COMPANY ADMIN','HR ADMIN','SUPER ADMIN','FIELDGUARD SUPER ADMIN')
  );
```

Verify exactly one row was updated. The database enforces uniqueness of each Entra tenant/object pair. Never map identities using an unverified email address or accept Entra role claims as AurqythGuard permissions.

## Exchange flow

The frontend obtains an Entra access token for the exposed API scope using MSAL and sends it as a bearer token to `POST /api/v1/identity/entra` with `X-Client-Type: web`. The API validates issuer, audience, signature, lifetime, `oid` and `tid`, resolves the pre-linked user, verifies that the internal role is Entra-only, and issues an AurqythGuard access token plus an HttpOnly refresh cookie. Subsequent API calls use AurqythGuard tokens and existing tenant-scoped permission policies.

The legacy password endpoint rejects all Entra-only administrator roles. Employees and customers continue using `POST /identity/login`; no Entra login is required for those users.