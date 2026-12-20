-- 019: narrowly scoped pre-authentication tenant resolution.
-- Apply as the schema/table owner (aurqythguard), not as aurqythguard_app.
-- The functions return only a tenant UUID; they never return token hashes or user data.
-- Keep the function owner as the table owner and do not FORCE RLS on these lookup tables.
CREATE OR REPLACE FUNCTION public.app_resolve_refresh_tenant(p_token_hash text)
RETURNS uuid
LANGUAGE sql STABLE SECURITY DEFINER
SET search_path = pg_catalog, public
AS $$
    SELECT tenant_id FROM public.refresh_tokens
    WHERE token_hash = p_token_hash
    LIMIT 1
$$;

CREATE OR REPLACE FUNCTION public.app_resolve_customer_refresh_tenant(p_token_hash text)
RETURNS uuid
LANGUAGE sql STABLE SECURITY DEFINER
SET search_path = pg_catalog, public
AS $
    SELECT tenant_id FROM public.customer_refresh_tokens
    WHERE token_hash = p_token_hash
    LIMIT 1
$;

REVOKE ALL ON FUNCTION public.app_resolve_customer_refresh_tenant(text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION public.app_resolve_customer_refresh_tenant(text) TO aurqythguard_app;

CREATE OR REPLACE FUNCTION public.app_resolve_invitation_tenant(p_token_hash text)
RETURNS uuid
LANGUAGE sql STABLE SECURITY DEFINER
SET search_path = pg_catalog, public
AS $$
    SELECT tenant_id FROM public.employee_invitations
    WHERE token_hash = p_token_hash
    LIMIT 1
$$;

CREATE OR REPLACE FUNCTION public.app_resolve_password_reset_tenant(p_token_hash text)
RETURNS uuid
LANGUAGE sql STABLE SECURITY DEFINER
SET search_path = pg_catalog, public
AS $$
    SELECT tenant_id FROM public.password_reset_tokens
    WHERE token_hash = p_token_hash
    LIMIT 1
$$;

CREATE OR REPLACE FUNCTION public.app_resolve_customer_challenge_tenant(p_challenge_id uuid, p_method text)
RETURNS uuid
LANGUAGE sql STABLE SECURITY DEFINER
SET search_path = pg_catalog, public
AS $$
    SELECT tenant_id FROM public.customer_verification_challenges
    WHERE id = p_challenge_id AND method = p_method
    LIMIT 1
$$;

CREATE OR REPLACE FUNCTION public.app_resolve_entra_tenant(p_entra_tenant_id text, p_object_id text)
RETURNS uuid
LANGUAGE sql STABLE SECURITY DEFINER
SET search_path = pg_catalog, public
AS $$
    SELECT tenant_id FROM public.users
    WHERE entra_tenant_id = p_entra_tenant_id
      AND entra_object_id = p_object_id
      AND is_active
    LIMIT 1
$$;

REVOKE ALL ON FUNCTION public.app_resolve_customer_refresh_tenant(text) FROM PUBLIC;
REVOKE ALL ON FUNCTION public.app_resolve_refresh_tenant(text) FROM PUBLIC;
REVOKE ALL ON FUNCTION public.app_resolve_invitation_tenant(text) FROM PUBLIC;
REVOKE ALL ON FUNCTION public.app_resolve_password_reset_tenant(text) FROM PUBLIC;
REVOKE ALL ON FUNCTION public.app_resolve_customer_challenge_tenant(uuid, text) FROM PUBLIC;
REVOKE ALL ON FUNCTION public.app_resolve_entra_tenant(text, text) FROM PUBLIC;

GRANT EXECUTE ON FUNCTION public.app_resolve_refresh_tenant(text) TO aurqythguard_app;
GRANT EXECUTE ON FUNCTION public.app_resolve_invitation_tenant(text) TO aurqythguard_app;
GRANT EXECUTE ON FUNCTION public.app_resolve_password_reset_tenant(text) TO aurqythguard_app;
GRANT EXECUTE ON FUNCTION public.app_resolve_customer_challenge_tenant(uuid, text) TO aurqythguard_app;
GRANT EXECUTE ON FUNCTION public.app_resolve_entra_tenant(text, text) TO aurqythguard_app;
