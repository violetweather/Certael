using Certael.Persistence.Postgres;
using Certael.Server.Agent;
using Certael.Server.Actions;
using Npgsql;
using NSec.Cryptography;

namespace Certael.Server.Tests;

[Collection("Persistence")]
public sealed class OperatorPlatformIntegrationTests
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task OperatorReadModelReturnsSeededRowsAndPagesWithCursors()
    {
        await using NpgsqlDataSource? dataSource = await OpenAsync();
        if (dataSource is null) return;
        CancellationToken token = TestContext.Current.CancellationToken;
        string tenant = Tenant();
        string other = Tenant();
        await SeedOperatorRowsAsync(dataSource, tenant, token);
        await SeedOperatorRowsAsync(dataSource, other, token);

        var sessions = new PostgresSessionStore(dataSource);
        string sessionId = $"session-{tenant}";
        await sessions.CreateAsync(new SessionAuthorization(sessionId, tenant, "game", "test",
            "player-a", "match-a", "server", "build-1", DateTimeOffset.UtcNow.AddMinutes(30), 1, 1000,
            new byte[32]), token);
        await new PostgresAgentSessionStore(dataSource).CreateAsync(new VerifiedAgentSession(
            $"agent-{tenant}", tenant, "game", "test", "player-a", "match-a", "build-1", new byte[32], 0,
            new byte[32], DateTimeOffset.UtcNow.AddMinutes(5), "server"), token);
        var builds = new PostgresAgentBuildRegistry(dataSource, TimeProvider.System);
        await builds.RegisterAsync(tenant, "game", "test", "build-1", "release", [1], token);
        await builds.RegisterAsync(tenant, "game", "test", "build-2", "release", [1], token);
        Assert.True(await builds.RevokeAsync(tenant, "game", "test", "build-2", "release", token));
        using Key policyKey = Key.Create(SignatureAlgorithm.Ed25519);
        var policies = new PostgresAgentPolicyStore(dataSource,
            new AgentGrantSigner(policyKey, "agent-policy-key"), TimeProvider.System);
        await policies.AddDraftAsync(new AgentPolicyClaims(1, "competitive", tenant, "game", "test",
            AgentRequirementMode.Required, 15, 60, 30, "0.1.0", DateTimeOffset.UtcNow.AddHours(1)),
            "author", token);
        await policies.ApproveAsync(tenant, "competitive", "reviewer", token);

        var store = new PostgresOperatorReadStore(dataSource);
        OperatorOverview overview = await store.OverviewAsync(tenant, "test", token);
        Assert.Equal(1, overview.OpenCases);
        Assert.Equal(1, overview.InReviewCases);
        Assert.Equal(2, overview.CasesOpenedLast24Hours);
        Assert.Equal(1, overview.ActiveSessions);
        Assert.Equal(1, overview.ActiveAgentSessions);
        Assert.Equal(1, overview.FindingsLast24Hours);
        Assert.Equal(2, overview.EconomyFindingsLast24Hours);
        Assert.Equal(1, overview.RelationshipFindingsLast24Hours);
        Assert.Equal(1, overview.FailedAuditEventsLast24Hours);
        Assert.Equal(2, overview.CasesOpenedByDay.Sum(day => day.Count));
        Assert.Equal("Integrity", Assert.Single(overview.FindingsBySignalFamily).Label);

        OperatorPage<EconomyFindingView> economy = await store.EconomyFindingsAsync(tenant, "test",
            null, null, null, null, 50, token);
        Assert.Equal(2, economy.Items.Count);
        Assert.Contains(economy.Items, item => item.ProfileId == "legacy" && item.EventCount == 1);
        Assert.Contains(economy.Items, item => item.ProfileStage == "Shadow" && item.EventCount == 2);
        Assert.Single((await store.EconomyFindingsAsync(tenant, "test", null, null, "Shadow",
            null, 50, token)).Items);

        RelationshipFindingView relationship = Assert.Single((await store.RelationshipFindingsAsync(
            tenant, "test", "game", null, null, 50, token)).Items);
        Assert.Equal(30, relationship.WindowDays);

        RelationshipGraph graph = await store.RelationshipGraphAsync(tenant, "game", "test",
            null, 7, 1, token);
        Assert.True(graph.Truncated);
        RelationshipGraphEdge heaviest = Assert.Single(graph.Edges);
        Assert.Equal(("player-a", "player-b", 15L, 2L),
            (heaviest.SourceSubject, heaviest.TargetSubject, heaviest.TotalWeight, heaviest.EventCount));
        RelationshipGraph focused = await store.RelationshipGraphAsync(tenant, "game", "test",
            "player-c", 7, 50, token);
        Assert.Equal("player-c", Assert.Single(focused.Edges).TargetSubject);

        AgentPolicyListItem policy = Assert.Single(await store.AgentPoliciesAsync(tenant, "test",
            null, token));
        Assert.Equal((AgentRequirementMode.Required, 1), (policy.RequirementMode, policy.ApprovalCount));
        Assert.Single(await store.AgentBuildsAsync(tenant, "test", null, includeRevoked: false, token));
        Assert.Equal(2, (await store.AgentBuildsAsync(tenant, "test", "game", includeRevoked: true,
            token)).Count);
        SignedConfigurationListItem configuration = Assert.Single(
            await store.SignedConfigurationsAsync(tenant, "test", null, null, token));
        Assert.Equal(("profile", 0, false), (configuration.ArtifactId, configuration.ApprovalCount,
            configuration.Active));

        SessionListItem session = Assert.Single((await store.SessionsAsync(
            new SessionSearchQuery(tenant, "test", ActiveOnly: true), token)).Items);
        Assert.Equal((sessionId, "Active"), (session.SessionId, session.Status));

        OperatorPage<AuditListItem> first = await store.AuditAsync(
            new AuditSearchQuery(tenant, "test", PageSize: 2), token);
        Assert.True(first.HasMore);
        Assert.Equal(2, first.Items.Count);
        OperatorPage<AuditListItem> second = await store.AuditAsync(
            new AuditSearchQuery(tenant, "test", Cursor: first.NextCursor, PageSize: 2), token);
        Assert.False(second.HasMore);
        Assert.Empty(first.Items.Select(item => item.AuditId).Intersect(
            second.Items.Select(item => item.AuditId)));
        Assert.Equal(3, first.Items.Count + second.Items.Count);
        Assert.Single((await store.AuditAsync(new AuditSearchQuery(tenant, "test",
            Operation: "cases.", Succeeded: false), token)).Items);
        Assert.Empty((await store.AuditAsync(new AuditSearchQuery(tenant, "test",
            Operation: "cases%"), token)).Items);
        Assert.Throws<ArgumentException>(() => OperatorCursor.Decode("not-a-cursor"));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task TenancyRegistryUsesOptimisticVersionsAndGatesGameEnvironments()
    {
        await using NpgsqlDataSource? dataSource = await OpenAsync();
        if (dataSource is null) return;
        CancellationToken token = TestContext.Current.CancellationToken;
        string tenant = Tenant();
        var store = new PostgresTenancyStore(dataSource);

        await Assert.ThrowsAsync<TenancyException>(async () => await store.UpsertGameAsync(tenant,
            "game", "Game", true, 0, "operator", token));
        TenantRecord created = await store.UpsertTenantAsync(tenant, "Studio", true, true, true,
            "platform", token);
        Assert.Equal(("Studio", "platform"), (created.DisplayName, created.UpdatedBy));
        Assert.Contains(await store.ListTenantsAsync(token), item => item.TenantId == tenant);

        Assert.False(await store.IsGameEnvironmentEnabledAsync(tenant, "game", "prod", token));
        GameRecord? game = await store.UpsertGameAsync(tenant, "game", "Game", true, 0, "operator", token);
        Assert.Equal(1L, game!.Version);
        Assert.Null(await store.UpsertGameAsync(tenant, "game", "Game", true, 0, "operator", token));
        EnvironmentRecord? environment = await store.UpsertEnvironmentAsync(tenant, "prod",
            "Production", EnvironmentTier.Production, true, 0, "operator", token);
        Assert.Equal(EnvironmentTier.Production, environment?.Tier);
        await Assert.ThrowsAsync<TenancyException>(async () => await store.SetBindingAsync(tenant,
            "game", "missing", true, 0, "operator", token));
        GameEnvironmentRecord? binding = await store.SetBindingAsync(tenant, "game", "prod", true, 0,
            "operator", token);
        Assert.NotNull(binding);
        Assert.True(await store.IsGameEnvironmentEnabledAsync(tenant, "game", "prod", token));
        Assert.False(await store.IsGameEnvironmentEnabledAsync(Tenant(), "game", "prod", token));

        Assert.Null(await store.UpsertGameAsync(tenant, "game", "Game", false, 7, "operator", token));
        GameRecord? disabled = await store.UpsertGameAsync(tenant, "game", "Game", false, 1,
            "operator", token);
        Assert.Equal((2L, false), (disabled!.Version, disabled.Enabled));
        Assert.False(await store.IsGameEnvironmentEnabledAsync(tenant, "game", "prod", token));

        TenancySnapshot snapshot = await store.SnapshotAsync(tenant, token);
        Assert.Equal(tenant, snapshot.Tenant?.TenantId);
        Assert.Single(snapshot.Games);
        Assert.Single(snapshot.Environments);
        Assert.Single(snapshot.Bindings);
        await Assert.ThrowsAsync<TenancyException>(async () => await store.UpsertGameAsync(tenant,
            "bad/id", "Game", true, 0, "operator", token));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task PlayerReportsCountDistinctReportersAndHonorTriageAndDeletion()
    {
        await using NpgsqlDataSource? dataSource = await OpenAsync();
        if (dataSource is null) return;
        CancellationToken token = TestContext.Current.CancellationToken;
        string tenant = Tenant();
        var store = new PostgresPlayerReportStore(dataSource);
        TimeSpan window = TimeSpan.FromDays(1);
        PlayerReportSubmission Report(string reporter, string? match = "match-1") => new(tenant,
            "game", "test", "suspect", reporter, match, "cheating", "Aim snaps.", "game-server");

        PlayerReportSubmissionResult first = await store.SubmitAsync(Report("reporter-1"), window, token);
        Assert.Equal((false, 1), (first.Duplicate, first.DistinctReportersInWindow));
        Assert.Equal(PostgresPlayerReportStore.ReporterDigest(tenant, "reporter-1"),
            Convert.FromHexString(first.Report.ReporterDigest));
        PlayerReportSubmissionResult duplicate = await store.SubmitAsync(Report("reporter-1"), window, token);
        Assert.True(duplicate.Duplicate);
        Assert.Equal(first.Report.ReportId, duplicate.Report.ReportId);
        Assert.Equal(1, duplicate.DistinctReportersInWindow);
        PlayerReportSubmissionResult noMatch = await store.SubmitAsync(Report("reporter-1", null), window, token);
        Assert.False(noMatch.Duplicate);
        Assert.True((await store.SubmitAsync(Report("reporter-1", null), window, token)).Duplicate);
        await store.SubmitAsync(Report("reporter-2"), window, token);
        PlayerReportSubmissionResult third = await store.SubmitAsync(Report("reporter-3"), window, token);
        Assert.Equal(3, third.DistinctReportersInWindow);
        Assert.Equal(4, third.OpenReportsInWindow.Count);
        await Assert.ThrowsAsync<PlayerReportException>(async () =>
            await store.SubmitAsync(Report("suspect"), window, token));
        await Assert.ThrowsAsync<PlayerReportException>(async () =>
            await store.SubmitAsync(Report("bad reporter"), window, token));

        OperatorPage<PlayerReport> page = await store.SearchAsync(new PlayerReportQuery(tenant, "test",
            PageSize: 3), token);
        Assert.True(page.HasMore);
        OperatorPage<PlayerReport> rest = await store.SearchAsync(new PlayerReportQuery(tenant, "test",
            Cursor: page.NextCursor, PageSize: 3), token);
        Assert.Single(rest.Items);
        Assert.Empty((await store.SearchAsync(new PlayerReportQuery(Tenant(), "test"), token)).Items);

        Guid caseId = Guid.NewGuid();
        PlayerReport? dismissed = await store.TriageAsync(tenant, "test", first.Report.ReportId,
            PlayerReportState.Dismissed, null, "moderator", "Not enough detail.", token);
        Assert.Equal(PlayerReportState.Dismissed, dismissed?.State);
        Assert.Null(await store.TriageAsync(tenant, "test", first.Report.ReportId,
            PlayerReportState.Escalated, caseId, "moderator", "Again.", token));
        await Assert.ThrowsAsync<PlayerReportException>(async () => await store.TriageAsync(tenant,
            "test", first.Report.ReportId, PlayerReportState.Open, null, "moderator", "Reopen.", token));
        // reporter-1 still has an open report without a match, so it still counts.
        Assert.Equal(4, (await store.SubmitAsync(Report("reporter-4"), window, token))
            .DistinctReportersInWindow);

        // The dismissed report and the duplicate ID are skipped; only the three open ones move.
        Assert.Equal(3, await store.EscalateAsync(tenant,
            [.. third.OpenReportsInWindow.Select(report => report.ReportId), first.Report.ReportId],
            caseId, "certael", "Threshold reached.", token));
        PlayerReport escalated = Assert.Single((await store.SearchAsync(new PlayerReportQuery(tenant,
            "test", PlayerReportState.Escalated, ReportedSubject: "suspect", Category: "cheating",
            PageSize: 1), token)).Items);
        Assert.Equal(caseId, escalated.LinkedCaseId);

        Assert.Equal(1, await store.DeletePlayerAsync(tenant, "test", "reporter-4", token));
        Assert.Equal(4, await store.DeletePlayerAsync(tenant, "test", "suspect", token));
        Assert.Empty((await store.SearchAsync(new PlayerReportQuery(tenant, "test"), token)).Items);
        Assert.Equal(0, await store.PurgeExpiredAsync(tenant, token));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task NotificationCursorAdvancesOnceAndDeliveriesAreLeasedAndRecorded()
    {
        await using NpgsqlDataSource? dataSource = await OpenAsync();
        if (dataSource is null) return;
        CancellationToken token = TestContext.Current.CancellationToken;
        string tenant = Tenant();
        await SeedOperatorRowsAsync(dataSource, tenant, token);
        var store = new PostgresNotificationStore(dataSource);

        NotificationScan initial = await store.ScanCaseActivityAsync(tenant, "discord", 10, token);
        Assert.Empty(initial.Activity);
        await using (NpgsqlCommand rewind = dataSource.CreateCommand("""
            UPDATE certael_notification_cursors SET last_occurred_at=now()-interval '1 hour'
            WHERE tenant_id=$1 AND notifier_name='discord'
            """))
        {
            rewind.Parameters.AddWithValue(tenant);
            Assert.Equal(1, await rewind.ExecuteNonQueryAsync(token));
        }
        NotificationScan scan = await store.ScanCaseActivityAsync(tenant, "discord", 10, token);
        CaseActivityNotification activity = Assert.Single(scan.Activity);
        Assert.Equal(("CaseOpened", "Integrity", "Open"),
            (activity.ActivityType, activity.Category, activity.CaseState));

        var delivery = new NotificationDelivery(Guid.NewGuid(), "discord", "CaseOpened",
            activity.ActivityId, """{"case":"x"}""");
        Assert.True(await store.EnqueueAsync(tenant, "discord", scan.StartAt, scan.StartId,
            activity.OccurredAt, activity.ActivityId, [delivery], TimeSpan.FromDays(7), token));
        Assert.False(await store.EnqueueAsync(tenant, "discord", scan.StartAt, scan.StartId,
            activity.OccurredAt, activity.ActivityId, [delivery with { DeliveryId = Guid.NewGuid() }],
            TimeSpan.FromDays(7), token));
        Assert.Empty((await store.ScanCaseActivityAsync(tenant, "discord", 10, token)).Activity);

        PendingNotification claimed = Assert.Single(await store.ClaimDueAsync(tenant, 10,
            TimeSpan.FromMinutes(1), token));
        Assert.Equal((delivery.DeliveryId, 0), (claimed.DeliveryId, claimed.Attempts));
        Assert.Contains("\"case\"", claimed.PayloadJson);
        Assert.Empty(await store.ClaimDueAsync(tenant, 10, TimeSpan.FromMinutes(1), token));
        Assert.Empty(await store.ClaimDueAsync(Tenant(), 10, TimeSpan.FromMinutes(1), token));

        await store.RecordAttemptAsync(tenant, claimed.DeliveryId, delivered: false, terminal: false,
            503, "unavailable", DateTimeOffset.UtcNow.AddSeconds(-1), token);
        PendingNotification retried = Assert.Single(await store.ClaimDueAsync(tenant, 10,
            TimeSpan.FromMinutes(1), token));
        Assert.Equal(1, retried.Attempts);
        await store.RecordAttemptAsync(tenant, retried.DeliveryId, delivered: true, terminal: false,
            204, null, DateTimeOffset.UtcNow, token);
        NotificationDeliveryView view = Assert.Single(await store.RecentAsync(tenant, 10, token));
        Assert.Equal(("Delivered", 2), (view.State, view.Attempts));
        Assert.Equal(204, view.LastStatus);
        Assert.NotNull(view.DeliveredAt);
        Assert.Equal(0, await store.PurgeExpiredAsync(tenant, token));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task OperatorPlatformTablesEnforceTenantRowLevelSecurity()
    {
        await using NpgsqlDataSource? dataSource = await OpenAsync();
        if (dataSource is null) return;
        CancellationToken token = TestContext.Current.CancellationToken;
        string tenant = Tenant();
        string other = Tenant();
        var reports = new PostgresPlayerReportStore(dataSource);
        await reports.SubmitAsync(new PlayerReportSubmission(tenant, "game", "test", "suspect",
            "reporter", null, "cheating", null, "server"), TimeSpan.FromDays(1), token);
        var tenancy = new PostgresTenancyStore(dataSource);
        await tenancy.UpsertTenantAsync(tenant, null, true, true, true, "platform", token);
        await tenancy.UpsertGameAsync(tenant, "game", "Game", true, 0, "operator", token);

        string[] tables = ["certael_tenant_games", "certael_tenant_environments",
            "certael_game_environments", "certael_player_reports", "certael_notification_cursors",
            "certael_notification_deliveries"];
        await using (NpgsqlCommand setup = dataSource.CreateCommand($"""
            DO $$ BEGIN
              IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname='certael_rls_test') THEN
                CREATE ROLE certael_rls_test NOLOGIN NOSUPERUSER NOBYPASSRLS;
              END IF;
            END $$;
            GRANT USAGE ON SCHEMA public TO certael_rls_test;
            GRANT SELECT, INSERT ON {string.Join(", ", tables)} TO certael_rls_test;
            """))
            await setup.ExecuteNonQueryAsync(token);

        async Task<long> CountAs(string table, string viewer)
        {
            await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(token);
            await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(token);
            await using (var role = new NpgsqlCommand("SET LOCAL ROLE certael_rls_test", connection, transaction))
                await role.ExecuteNonQueryAsync(token);
            await using (var scope = new NpgsqlCommand("SELECT set_config('certael.tenant_id',$1,true)",
                connection, transaction))
            {
                scope.Parameters.AddWithValue(viewer);
                await scope.ExecuteNonQueryAsync(token);
            }
            await using var count = new NpgsqlCommand($"SELECT count(*) FROM {table} WHERE tenant_id=$1",
                connection, transaction);
            count.Parameters.AddWithValue(tenant);
            return (long)(await count.ExecuteScalarAsync(token))!;
        }

        Assert.Equal(1, await CountAs("certael_player_reports", tenant));
        Assert.Equal(1, await CountAs("certael_tenant_games", tenant));
        foreach (string table in tables) Assert.Equal(0, await CountAs(table, other));

        await using NpgsqlConnection writer = await dataSource.OpenConnectionAsync(token);
        await using NpgsqlTransaction write = await writer.BeginTransactionAsync(token);
        await using (var role = new NpgsqlCommand("SET LOCAL ROLE certael_rls_test", writer, write))
            await role.ExecuteNonQueryAsync(token);
        await using (var role = new NpgsqlCommand("SELECT set_config('certael.tenant_id',$1,true)",
            writer, write))
        {
            role.Parameters.AddWithValue(other);
            await role.ExecuteNonQueryAsync(token);
        }
        await using var forged = new NpgsqlCommand("""
            INSERT INTO certael_tenant_games(tenant_id,game_id,display_name,created_by,updated_by)
            VALUES($1,'forged','Forged','x','x')
            """, writer, write);
        forged.Parameters.AddWithValue(tenant);
        PostgresException denied = await Assert.ThrowsAsync<PostgresException>(async () =>
            await forged.ExecuteNonQueryAsync(token));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, denied.SqlState);
    }

    private static string Tenant() => $"ops-{Guid.NewGuid():N}";

    private static async Task<NpgsqlDataSource?> OpenAsync()
    {
        string? connectionString = Environment.GetEnvironmentVariable("CERTAEL_TEST_POSTGRES");
        if (connectionString is null) { Assert.Skip("CERTAEL_TEST_POSTGRES is not configured."); return null; }
        NpgsqlDataSource dataSource = NpgsqlDataSource.Create(connectionString);
        await new PostgresMigrationRunner(dataSource).ApplyAsync(TestContext.Current.CancellationToken);
        return dataSource;
    }

    /// <summary>Two cases, case activity, findings, edges, audit rows, and one draft configuration.</summary>
    private static async Task SeedOperatorRowsAsync(NpgsqlDataSource dataSource, string tenant,
        CancellationToken token)
    {
        string[] statements = ["""
            WITH open_case AS (
              INSERT INTO certael_cases(tenant_id,case_id,game_id,environment_id,player_subject,title,
                summary,state,signed_policy_id,signed_policy_version,deduplication_key,
                deduplication_until,expires_at,category,created_at)
              VALUES($1,gen_random_uuid(),'game','test','player-a','Speed','Summary','Open','policy','1',
                sha256(convert_to($1||'open','UTF8')),now()+interval '1 day',now()+interval '30 days',
                'Integrity',now()-interval '1 minute')
              RETURNING case_id)
            INSERT INTO certael_case_activity(tenant_id,activity_id,case_id,actor_subject,activity_type,
              reason,details,occurred_at)
            SELECT $1,gen_random_uuid(),case_id,'certael','CaseOpened','Opened','{}'::jsonb,
              now()-interval '1 minute' FROM open_case
            """, """
            INSERT INTO certael_cases(tenant_id,case_id,game_id,environment_id,player_subject,title,
              summary,state,signed_policy_id,signed_policy_version,deduplication_key,
              deduplication_until,expires_at)
            VALUES($1,gen_random_uuid(),'game','test','player-b','Review','Summary','InReview','policy','1',
              sha256(convert_to($1||'review','UTF8')),now()+interval '1 day',now()+interval '30 days')
            """, """
            INSERT INTO certael_findings(tenant_id,finding_id,game_id,environment_id,session_id,
              player_subject,rule_id,rule_version,rule_pack_digest,signal_family,trust,
              risk_contribution,confidence,fields,observed_at,expires_at)
            VALUES($1,gen_random_uuid(),'game','test','s','player-a','speed','1',sha256('x'),
              'Integrity','ServerAuthoritative',40,0.9,'{}'::jsonb,now(),now()+interval '1 day')
            """, """
            INSERT INTO certael_economy_findings(tenant_id,finding_id,game_id,environment_id,rule_id,
              rule_version,event_ids,authoritative_fields,window_start,window_end,replay_digest,
              expires_at,profile_id,profile_version,profile_stage)
            VALUES
              ($1,gen_random_uuid(),'game','test','velocity','1',ARRAY[gen_random_uuid()],'{}'::jsonb,
                now()-interval '1 hour',now(),sha256('a'),now()+interval '1 day','legacy','0','Enforced'),
              ($1,gen_random_uuid(),'game','test','velocity','1',
                ARRAY[gen_random_uuid(),gen_random_uuid()],'{}'::jsonb,now()-interval '1 hour',now(),
                sha256('b'),now()+interval '1 day','economy','1.0.0','Shadow')
            """, """
            INSERT INTO certael_relationship_findings(tenant_id,finding_id,game_id,environment_id,
              profile_id,profile_version,profile_stage,rule_id,rule_version,window_days,event_ids,
              baseline_version,threshold,replay_digest,expires_at)
            VALUES($1,gen_random_uuid(),'game','test','collusion','1','Canary','win-trading','1',30,
              ARRAY[gen_random_uuid()],'2026.07','5',sha256('c'),now()+interval '1 day')
            """, """
            INSERT INTO certael_relationship_edges(tenant_id,game_id,environment_id,event_id,edge_kind,
              source_subject,target_subject,weight,occurred_at)
            VALUES
              ($1,'game','test',gen_random_uuid(),'Trade','player-a','player-b',10,now()-interval '1 hour'),
              ($1,'game','test',gen_random_uuid(),'Trade','player-a','player-b',5,now()-interval '2 hours'),
              ($1,'game','test',gen_random_uuid(),'Gift','player-a','player-c',1,now()-interval '1 hour')
            """, """
            INSERT INTO certael_audit(audit_id,tenant_id,environment_id,operator_subject,operation,
              resource_type,resource_id,reason,request_id,occurred_at,succeeded)
            VALUES
              (gen_random_uuid(),$1,'test','operator','cases.transition','case','1','Reason','r1',
                now()-interval '3 minutes',false),
              (gen_random_uuid(),$1,'test','operator','cases.note','case','1','Reason','r2',
                now()-interval '2 minutes',true),
              (gen_random_uuid(),$1,'test','operator','sessions.revoke','session','s','Reason','r3',
                now()-interval '1 minute',true)
            """, """
            INSERT INTO certael_signed_configurations(tenant_id,artifact_kind,artifact_id,version,
              game_id,environment_id,canonical_document,digest,signature,signing_key_id,stage,
              canary_percentage,created_at,created_by,updated_at,updated_by)
            VALUES($1,1,'profile','1.0.0','game','test',decode('01','hex'),sha256('d'),
              decode(repeat('00',64),'hex'),'key',0,0,now(),'author',now(),'author')
            """];
        foreach (string statement in statements)
        {
            await using NpgsqlCommand command = dataSource.CreateCommand(statement);
            command.Parameters.AddWithValue(tenant);
            await command.ExecuteNonQueryAsync(token);
        }
    }
}
