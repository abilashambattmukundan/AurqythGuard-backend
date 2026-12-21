#!/usr/bin/env bash
set -euo pipefail

: "${PGHOST:?PGHOST is required}"
: "${PGPORT:?PGPORT is required}"
: "${PGUSER:?PGUSER is required}"
: "${PGPASSWORD:?PGPASSWORD is required}"
: "${PGDATABASE:?PGDATABASE is required}"

command -v pg_dump >/dev/null
command -v pg_restore >/dev/null
command -v createdb >/dev/null
command -v dropdb >/dev/null
command -v psql >/dev/null

work_dir="${RUNNER_TEMP:-/tmp}"
dump_file="$work_dir/aurqythguard-${GITHUB_RUN_ID:-local}-backup.dump"
restore_db="${PGDATABASE}_restore_verify_${GITHUB_RUN_ID:-$$}"
cleanup() {
  dropdb --if-exists --host "$PGHOST" --port "$PGPORT" --username "$PGUSER" "$restore_db" >/dev/null 2>&1 || true
  rm -f "$dump_file"
}
trap cleanup EXIT

echo "Creating custom-format PostgreSQL backup..."
pg_dump --host "$PGHOST" --port "$PGPORT" --username "$PGUSER" --dbname "$PGDATABASE" \
  --format=custom --no-owner --no-privileges --file "$dump_file"
test -s "$dump_file"
pg_restore --list "$dump_file" >/dev/null
sha256sum "$dump_file"

echo "Restoring backup into isolated verification database: $restore_db"
createdb --host "$PGHOST" --port "$PGPORT" --username "$PGUSER" --owner "$PGUSER" "$restore_db"
pg_restore --host "$PGHOST" --port "$PGPORT" --username "$PGUSER" --dbname "$restore_db" \
  --exit-on-error --no-owner --no-privileges "$dump_file"

required_tables=$(psql --host "$PGHOST" --port "$PGPORT" --username "$PGUSER" --dbname "$restore_db" \
  --tuples-only --no-align --command "SELECT count(*) FROM information_schema.tables WHERE table_schema='public' AND table_name IN ('tenants','branches','platform_audit_entries','geofence_alerts','investigation_risk_signals','investigation_explanation_requests','investigation_customer_confirmations','investigation_appeals');")
if [[ "$required_tables" != "8" ]]; then
  echo "Expected 8 critical tables after restore; found $required_tables" >&2
  exit 1
fi

rls_tables=$(psql --host "$PGHOST" --port "$PGPORT" --username "$PGUSER" --dbname "$restore_db" \
  --tuples-only --no-align --command "SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='public' AND c.relkind='r' AND c.relname IN ('geofence_alerts','investigation_risk_signals','investigation_explanation_requests','investigation_customer_confirmations','investigation_appeals') AND c.relrowsecurity AND c.relforcerowsecurity;")
if [[ "$rls_tables" != "5" ]]; then
  echo "Expected RLS and FORCE RLS on 5 tenant-scoped critical tables after restore; found $rls_tables" >&2
  exit 1
fi

platform_audit_rls=$(psql --host "$PGHOST" --port "$PGPORT" --username "$PGUSER" --dbname "$restore_db" \
  --tuples-only --no-align --command "SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='public' AND c.relkind='r' AND c.relname='platform_audit_entries' AND c.relrowsecurity AND EXISTS (SELECT 1 FROM pg_policies p WHERE p.schemaname='public' AND p.tablename='platform_audit_entries' AND p.policyname='platform_audit_platform_scope');")
if [[ "$platform_audit_rls" != "1" ]]; then
  echo "Expected platform audit RLS and platform-only policy after restore; found $platform_audit_rls" >&2
  exit 1
fi

echo "PostgreSQL backup/restore verification PASS (8 critical tables, 5 tenant FORCE-RLS tables and platform audit RLS policy)."
