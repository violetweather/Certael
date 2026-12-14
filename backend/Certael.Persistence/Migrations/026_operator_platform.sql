-- Tenant, game, and environment registry.
ALTER TABLE certael_tenant_catalog
    ADD COLUMN IF NOT EXISTS display_name text NULL,
    ADD COLUMN IF NOT EXISTS updated_by text NULL;

DO $$
BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'certael_tenant_catalog_display_name') THEN
    ALTER TABLE certael_tenant_catalog ADD CONSTRAINT certael_tenant_catalog_display_name
      CHECK (display_name IS NULL OR char_length(display_name) BETWEEN 1 AND 128);
  END IF;
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'certael_tenant_catalog_identifier') THEN
    ALTER TABLE certael_tenant_catalog ADD CONSTRAINT certael_tenant_catalog_identifier
      CHECK (tenant_id ~ '^[A-Za-z0-9._-]{1,128}$') NOT VALID;
  END IF;
END
$$;

CREATE TABLE IF NOT EXISTS certael_tenant_games (
    tenant_id text NOT NULL CHECK (tenant_id ~ '^[A-Za-z0-9._-]{1,128}$'),
    game_id text NOT NULL CHECK (game_id ~ '^[A-Za-z0-9._-]{1,128}$'),
    display_name text NOT NULL CHECK (char_length(display_name) BETWEEN 1 AND 128),
    enabled boolean NOT NULL DEFAULT true,
    version bigint NOT NULL DEFAULT 1 CHECK (version >= 1),
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by text NOT NULL CHECK (char_length(created_by) BETWEEN 1 AND 128),
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by text NOT NULL CHECK (char_length(updated_by) BETWEEN 1 AND 128),
    PRIMARY KEY (tenant_id, game_id)
);

CREATE TABLE IF NOT EXISTS certael_tenant_environments (
    tenant_id text NOT NULL CHECK (tenant_id ~ '^[A-Za-z0-9._-]{1,128}$'),
    environment_id text NOT NULL CHECK (environment_id ~ '^[A-Za-z0-9._-]{1,128}$'),
    display_name text NOT NULL CHECK (char_length(display_name) BETWEEN 1 AND 128),
    tier text NOT NULL CHECK (tier IN ('Development','Staging','Production')),
    enabled boolean NOT NULL DEFAULT true,
    version bigint NOT NULL DEFAULT 1 CHECK (version >= 1),
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by text NOT NULL CHECK (char_length(created_by) BETWEEN 1 AND 128),
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by text NOT NULL CHECK (char_length(updated_by) BETWEEN 1 AND 128),
    PRIMARY KEY (tenant_id, environment_id)
);

CREATE TABLE IF NOT EXISTS certael_game_environments (
    tenant_id text NOT NULL,
    game_id text NOT NULL,
    environment_id text NOT NULL,
    enabled boolean NOT NULL DEFAULT true,
    version bigint NOT NULL DEFAULT 1 CHECK (version >= 1),
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by text NOT NULL CHECK (char_length(updated_by) BETWEEN 1 AND 128),
    PRIMARY KEY (tenant_id, game_id, environment_id),
    FOREIGN KEY (tenant_id, game_id) REFERENCES certael_tenant_games(tenant_id, game_id),
    FOREIGN KEY (tenant_id, environment_id)
        REFERENCES certael_tenant_environments(tenant_id, environment_id)
);

ALTER TABLE certael_tenant_games ENABLE ROW LEVEL SECURITY;
ALTER TABLE certael_tenant_games FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS certael_tenant_games_tenant ON certael_tenant_games;
CREATE POLICY certael_tenant_games_tenant ON certael_tenant_games
    USING (tenant_id = current_setting('certael.tenant_id', true))
    WITH CHECK (tenant_id = current_setting('certael.tenant_id', true));

ALTER TABLE certael_tenant_environments ENABLE ROW LEVEL SECURITY;
ALTER TABLE certael_tenant_environments FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS certael_tenant_environments_tenant ON certael_tenant_environments;
CREATE POLICY certael_tenant_environments_tenant ON certael_tenant_environments
    USING (tenant_id = current_setting('certael.tenant_id', true))
    WITH CHECK (tenant_id = current_setting('certael.tenant_id', true));

ALTER TABLE certael_game_environments ENABLE ROW LEVEL SECURITY;
ALTER TABLE certael_game_environments FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS certael_game_environments_tenant ON certael_game_environments;
CREATE POLICY certael_game_environments_tenant ON certael_game_environments
    USING (tenant_id = current_setting('certael.tenant_id', true))
    WITH CHECK (tenant_id = current_setting('certael.tenant_id', true));

-- Player-submitted reports, relayed only by an authenticated game server.
CREATE TABLE IF NOT EXISTS certael_player_reports (
    tenant_id text NOT NULL CHECK (tenant_id ~ '^[A-Za-z0-9._-]{1,128}$'),
    report_id uuid NOT NULL,
    game_id text NOT NULL CHECK (game_id ~ '^[A-Za-z0-9._-]{1,128}$'),
    environment_id text NOT NULL CHECK (environment_id ~ '^[A-Za-z0-9._-]{1,128}$'),
    reported_subject text NOT NULL CHECK (reported_subject ~ '^[A-Za-z0-9._:-]{1,128}$'),
    reporter_digest bytea NOT NULL CHECK (octet_length(reporter_digest) = 32),
    match_id text NULL CHECK (match_id IS NULL OR match_id ~ '^[A-Za-z0-9._:-]{1,128}$'),
    category text NOT NULL CHECK (category ~ '^[A-Za-z0-9._-]{1,64}$'),
    description text NULL CHECK (description IS NULL OR char_length(description) BETWEEN 1 AND 2000),
    submitted_by text NOT NULL CHECK (char_length(submitted_by) BETWEEN 1 AND 128),
    state text NOT NULL DEFAULT 'Open'
        CHECK (state IN ('Open','Escalated','Dismissed')),
    linked_case_id uuid NULL,
    triaged_by text NULL,
    triage_reason text NULL CHECK (triage_reason IS NULL OR char_length(triage_reason) BETWEEN 1 AND 512),
    triaged_at timestamptz NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    expires_at timestamptz NOT NULL,
    PRIMARY KEY (tenant_id, report_id),
    CHECK ((state = 'Open') = (triaged_at IS NULL))
);
CREATE UNIQUE INDEX IF NOT EXISTS certael_player_reports_once_per_match
    ON certael_player_reports (tenant_id, game_id, environment_id, reported_subject,
        reporter_digest, COALESCE(match_id, ''));
CREATE INDEX IF NOT EXISTS certael_player_reports_queue
    ON certael_player_reports (tenant_id, environment_id, state, created_at DESC);
CREATE INDEX IF NOT EXISTS certael_player_reports_subject
    ON certael_player_reports (tenant_id, game_id, environment_id, reported_subject, created_at DESC);
CREATE INDEX IF NOT EXISTS certael_player_reports_retention
    ON certael_player_reports (expires_at);

ALTER TABLE certael_player_reports ENABLE ROW LEVEL SECURITY;
ALTER TABLE certael_player_reports FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS certael_player_reports_tenant ON certael_player_reports;
CREATE POLICY certael_player_reports_tenant ON certael_player_reports
    USING (tenant_id = current_setting('certael.tenant_id', true))
    WITH CHECK (tenant_id = current_setting('certael.tenant_id', true));

-- Outbound notifications for case activity.
CREATE TABLE IF NOT EXISTS certael_notification_cursors (
    tenant_id text NOT NULL,
    notifier_name text NOT NULL CHECK (notifier_name ~ '^[A-Za-z0-9._-]{1,64}$'),
    last_occurred_at timestamptz NOT NULL,
    last_activity_id uuid NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (tenant_id, notifier_name)
);

CREATE TABLE IF NOT EXISTS certael_notification_deliveries (
    tenant_id text NOT NULL,
    delivery_id uuid NOT NULL,
    endpoint_name text NOT NULL CHECK (endpoint_name ~ '^[A-Za-z0-9._-]{1,64}$'),
    event_type text NOT NULL CHECK (event_type ~ '^[A-Za-z]{1,64}$'),
    source_id uuid NOT NULL,
    payload jsonb NOT NULL,
    state text NOT NULL DEFAULT 'Pending' CHECK (state IN ('Pending','Delivered','Failed')),
    attempts integer NOT NULL DEFAULT 0 CHECK (attempts BETWEEN 0 AND 100),
    next_attempt_at timestamptz NOT NULL DEFAULT now(),
    lease_until timestamptz NULL,
    last_status integer NULL,
    last_error text NULL CHECK (last_error IS NULL OR char_length(last_error) <= 512),
    created_at timestamptz NOT NULL DEFAULT now(),
    delivered_at timestamptz NULL,
    expires_at timestamptz NOT NULL,
    PRIMARY KEY (tenant_id, delivery_id),
    UNIQUE (tenant_id, endpoint_name, source_id)
);
CREATE INDEX IF NOT EXISTS certael_notification_deliveries_due
    ON certael_notification_deliveries (tenant_id, state, next_attempt_at);
CREATE INDEX IF NOT EXISTS certael_notification_deliveries_retention
    ON certael_notification_deliveries (expires_at);

ALTER TABLE certael_notification_cursors ENABLE ROW LEVEL SECURITY;
ALTER TABLE certael_notification_cursors FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS certael_notification_cursors_tenant ON certael_notification_cursors;
CREATE POLICY certael_notification_cursors_tenant ON certael_notification_cursors
    USING (tenant_id = current_setting('certael.tenant_id', true))
    WITH CHECK (tenant_id = current_setting('certael.tenant_id', true));

ALTER TABLE certael_notification_deliveries ENABLE ROW LEVEL SECURITY;
ALTER TABLE certael_notification_deliveries FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS certael_notification_deliveries_tenant ON certael_notification_deliveries;
CREATE POLICY certael_notification_deliveries_tenant ON certael_notification_deliveries
    USING (tenant_id = current_setting('certael.tenant_id', true))
    WITH CHECK (tenant_id = current_setting('certael.tenant_id', true));

-- Indexes that support the operator console read model.
CREATE INDEX IF NOT EXISTS certael_economy_findings_recent
    ON certael_economy_findings (tenant_id, environment_id, created_at DESC);
CREATE INDEX IF NOT EXISTS certael_relationship_findings_recent
    ON certael_relationship_findings (tenant_id, environment_id, created_at DESC);
CREATE INDEX IF NOT EXISTS certael_sessions_operator
    ON certael_sessions (tenant_id, environment_id, created_at DESC);
CREATE INDEX IF NOT EXISTS certael_sessions_player
    ON certael_sessions (tenant_id, environment_id, player_subject, created_at DESC);
CREATE INDEX IF NOT EXISTS certael_case_activity_recent
    ON certael_case_activity (tenant_id, occurred_at, activity_id);
