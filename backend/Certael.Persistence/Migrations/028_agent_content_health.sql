-- Existing signatures and sessions remain valid during a rolling upgrade.
ALTER TABLE certael_agent_policies
    DROP CONSTRAINT IF EXISTS certael_agent_policies_signature_check;
ALTER TABLE certael_agent_policies
    ADD CONSTRAINT certael_agent_policies_signature_check
    CHECK (octet_length(signature) IN (64, 3374));

ALTER TABLE certael_agent_sessions ADD COLUMN IF NOT EXISTS content_status text
    CHECK (content_status IN ('pending','matched','changed','unavailable'));
