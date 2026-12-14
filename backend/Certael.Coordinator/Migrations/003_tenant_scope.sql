BEGIN;

ALTER TABLE certael_match_leases ENABLE ROW LEVEL SECURITY;
ALTER TABLE certael_match_leases FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS tenant_scope ON certael_match_leases;
CREATE POLICY tenant_scope ON certael_match_leases
 USING (tenant_id = current_setting('certael.tenant_id', true))
 WITH CHECK (tenant_id = current_setting('certael.tenant_id', true));

ALTER TABLE certael_region_transfer_grants ENABLE ROW LEVEL SECURITY;
ALTER TABLE certael_region_transfer_grants FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS tenant_scope ON certael_region_transfer_grants;
CREATE POLICY tenant_scope ON certael_region_transfer_grants
 USING (tenant_id = current_setting('certael.tenant_id', true))
 WITH CHECK (tenant_id = current_setting('certael.tenant_id', true));

ALTER TABLE certael_coordinator_audit ENABLE ROW LEVEL SECURITY;
ALTER TABLE certael_coordinator_audit FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS tenant_scope ON certael_coordinator_audit;
CREATE POLICY tenant_scope ON certael_coordinator_audit
 USING (tenant_id = current_setting('certael.tenant_id', true))
 WITH CHECK (tenant_id = current_setting('certael.tenant_id', true));
COMMIT;
