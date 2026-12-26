using System.Security.Cryptography;
using System.Text.Json.Serialization;
using Certael.Server.Actions;
using Certael.Server.Sessions;

// Single, local two-player match. Nothing persists across process restarts.
RelayHost.Create(args).Run();

public static class RelayHost
{
    public static WebApplication Create(string[] args, Action<IWebHostBuilder>? configure = null,
        TimeProvider? matchClock = null)
    {
        var builder = WebApplication.CreateBuilder(args);
        // Kestrel:Endpoints environment settings must never publish this local teaching host.
        if (builder.Configuration.GetSection("Kestrel:Endpoints").Exists())
            throw new InvalidOperationException("Relay only supports its loopback endpoint.");
        builder.WebHost.ConfigureKestrel(options =>
        {
            options.ListenLocalhost(5078);
            options.Limits.MaxRequestBodySize = 96 * 1024;
            options.Limits.MaxConcurrentConnections = 32;
        });
        builder.Services.ConfigureHttpJsonOptions(o =>
        {
            o.SerializerOptions.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
            o.SerializerOptions.RespectNullableAnnotations = true;
            o.SerializerOptions.RespectRequiredConstructorParameters = true;
        });
        string? fixture = Environment.GetEnvironmentVariable("RELAY_PROBE_ROOT");
        if (fixture != null) builder.Services.AddSingleton(_ => new AgentTrial(fixture));
        builder.Services.AddSingleton(matchClock ?? TimeProvider.System);
        builder.Services.AddSingleton<Match>();
        configure?.Invoke(builder.WebHost);
        var app = builder.Build();
        app.Use(async (ctx, next) =>
        {
            if (ctx.Request.Host.Host is not ("127.0.0.1" or "localhost") ||
                ctx.Request.Headers.ContainsKey("Origin") || !ctx.Request.HasJsonContentType())
            {
                ctx.Response.StatusCode = 403;
                return;
            }
            ctx.Response.Headers.CacheControl = "no-store";
            await next();
        });
        if (fixture != null)
        {
            var agent = app.Services.GetRequiredService<AgentTrial>();
            app.MapPost("/hello", (AgentTrial.Hello h, Match m, CancellationToken ct) => agent.Open(h, m, ct));
            app.MapPost("/report", (AgentTrial.Submission s, Match m, CancellationToken ct) => agent.Submit(s, m, ct));
        }
        app.MapPost("/join", (Join j, Match match) => match.Join(j));
        app.MapPost("/start", (Proof proof, Match match, CancellationToken ct) => match.Start(proof, ct));
        app.MapPost("/play", (Turn turn, Match match, CancellationToken ct) => match.Play(turn, ct));
        return app;
    }
}

record Join(byte[] Key);
record Proof(Guid Ticket, byte[] Signature);
record Turn(string Token, byte[]? Envelope = null);
record Pending(BootstrapTicketClaims Claims, SignedBootstrapTicket Ticket, byte[] Challenge);
record Player(string Session, string Subject, DateTimeOffset Until, int Cell, int Coins = 0, int Shields = 0,
    int Score = 0, long Next = 0);

sealed class Match(TimeProvider clock, AgentTrial? trial = null) : IDisposable
{
    private readonly long startTick = clock.GetTimestamp();
    private readonly BootstrapSigningKeyRing keys = new([new("local", ECDsa.Create(ECCurve.NamedCurves.nistP256),
        DateTimeOffset.MinValue, DateTimeOffset.MaxValue)], "local");
    private readonly InMemorySessionAuthorizationStore sessions = new();
    private readonly InMemoryTicketRedemptionStore redemptions = new();
    private readonly InMemoryActionAdmissionStore admissions = new();
    private readonly Dictionary<Guid, Pending> pending = [];
    private readonly Dictionary<string, Player> players = [];
    private readonly Lock gate = new();
    public string? Subject(string token)
    {
        lock (gate)
            return players.TryGetValue(token, out var p) && p.Until > DateTimeOffset.UtcNow ? p.Subject : null;
    }
    private int gem = 4;
    private int turn;
    private string? winner;

    public IResult Join(Join input)
    {
        if (input.Key is not { Length: 32 }) return Results.BadRequest();
        lock (gate)
        {
            var now = DateTimeOffset.UtcNow;
            foreach (var id in pending.Where(p => p.Value.Claims.ExpiresAt <= now).Select(p => p.Key).ToArray())
                pending.Remove(id);
            if (pending.Count >= 8 || players.Count >= 2) return Results.Conflict();
            var claims = new BootstrapTicketClaims("arena", "demo", Guid.NewGuid(), "local", "arena",
                "dev", Guid.NewGuid().ToString("N"), "round", "host", "demo", "duel",
                input.Key, now, now, now.AddSeconds(45), 1, 1);
            var challenge = RandomNumberGenerator.GetBytes(32);
            pending.Add(claims.TicketId, new(claims, new BootstrapTicketSigner(keys).Issue(claims, now), challenge));
            return Results.Ok(new { ticket = claims.TicketId, challenge });
        }
    }

    public async Task<IResult> Start(Proof input, CancellationToken ct)
    {
        Pending? p;
        lock (gate)
            if (!pending.Remove(input.Ticket, out p)) return Results.Unauthorized();
        var validator = new BootstrapTicketValidator(keys, "arena", "demo", redemptions, TimeProvider.System);
        if (input.Signature is not { Length: 64 }) return Results.BadRequest();
        var result = await validator.ValidateAndRedeemAsync(p.Ticket, p.Claims.EphemeralPublicKey,
            p.Challenge, input.Signature, ct);
        if (!result.Valid || result.Claims is not { } c) return Results.Unauthorized();
        var s = new SessionAuthorization(Guid.NewGuid().ToString("N"), c.TenantId, c.GameId, c.EnvironmentId,
            c.PlayerSubject, c.MatchId, c.AuthoritativeServerId, c.BuildId, DateTimeOffset.UtcNow.AddMinutes(15),
            1, 1000000, c.EphemeralPublicKey, SigningKeyId: p.Ticket.KeyId, ProtectionProfileId: c.ProtectionProfile);
        await sessions.CreateAsync(s, ct);
        string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        lock (gate)
        {
            if (players.Count == 2) return Results.Conflict();
            players.Add(token, new Player(s.SessionId, s.PlayerSubject, s.ExpiresAt, players.Count * 8));
        }
        return Results.Ok(new { token, session = s.SessionId, expires = s.ExpiresAt.ToUnixTimeSeconds(),
            digest = SessionBindingDigest.Compute(s) });
    }


    private readonly SemaphoreSlim serial = new(1, 1);
    public async Task<IResult> Play(Turn input, CancellationToken ct)
    {
        if (input.Token is not { Length: 64 }) return Results.Unauthorized();
        await serial.WaitAsync(ct);
        try
        {
            Player? me;
            lock (gate)
                if (!players.TryGetValue(input.Token, out me) || me.Until <= DateTimeOffset.UtcNow ||
                    trial != null && !trial.Active(me.Subject))
                    return Results.Unauthorized();
            string reason = "READY";
            if (input.Envelope is { } bytes)
            {
                var action = BinaryActionEnvelopeCodec.Decode(bytes, DateTimeOffset.UtcNow);
                if (action.SessionId != me.Session || action.RequestSchema != "arena.Move.v1" ||
                    action.SchemaVersion != 1 || action.Request.Length != 1)
                    return Results.BadRequest();
                var authorizer = new ActionAuthorizer(sessions, admissions, new Ed25519ActionProofVerifier(), TimeProvider.System);
                var decision = await authorizer.AuthorizeAsync(action, "arena.turn", "local", "arena", "dev",
                    "round", "host", "demo", "duel", ActionAdmissionPolicy.Default, ct);
                if (!decision.Allowed) return Results.Json(new { reason = decision.PublicReason }, statusCode: 409);
                lock (gate) reason = Apply(input.Token, me, action.Request[0]);
            }
            lock (gate)
            {
                me = players[input.Token];
                var rival = players.Values.SingleOrDefault(p => p.Session != me.Session);
                // A remote position outside the visible radius is never part of the response.
                int other = rival != null && Math.Abs(me.Cell - rival.Cell) <= 2 ? rival.Cell : -1;
                return Results.Ok(new { reason, turn, me.Cell, me.Coins, me.Shields, me.Score,
                    other, gem, joined = players.Count, result = winner == null ? "" : winner == me.Session ? "WIN" : "LOSS" });
            }
        }
        catch (ActionEnvelopeException) { return Results.BadRequest(); }
        finally { serial.Release(); }
    }

    private string Apply(string token, Player me, byte code)
    {
        if (winner != null) return "FINISHED";
        if (players.Count < 2) return "WAITING";
        long now = (long)clock.GetElapsedTime(startTick).TotalMilliseconds;
        if (me.Next > now) return "COOLDOWN";
        var rival = players.Single(p => p.Key != token);
        if (rival.Value.Until <= DateTimeOffset.UtcNow) return "EXPIRED";
        switch (code)
        {
            case 1 or 2:
                int next = me.Cell + (code == 1 ? -1 : 1);
                if (next is < 0 or > 8 || next == rival.Value.Cell) return "BLOCKED";
                me = me with { Cell = next };
                if (next == gem)
                {
                    me = me with { Coins = me.Coins + 1, Score = me.Score + 1 };
                    int[] free = Enumerable.Range(0, 9).Except([next, rival.Value.Cell]).ToArray();
                    gem = free[RandomNumberGenerator.GetInt32(free.Length)];
                }
                break;
            case 3:
                if (Math.Abs(me.Cell - rival.Value.Cell) != 1) return "OUT_OF_REACH";
                if (rival.Value.Shields != 0)
                    players[rival.Key] = rival.Value with { Shields = 0 };
                else
                {
                    int destination = Enumerable.Range(0, 9).Except([me.Cell, gem])
                        .OrderByDescending(x => Math.Abs(x - me.Cell)).First();
                    players[rival.Key] = rival.Value with { Cell = destination };
                    me = me with { Score = me.Score + 1 };
                }
                break;
            case 4:
                if (me.Coins < 1 || me.Shields > 0) return "CANNOT_BUY";
                me = me with { Coins = me.Coins - 1, Shields = 1 };
                break;
            default: return "UNKNOWN_MOVE";
        }
        players[token] = me with { Next = now + 180 };
        if (me.Score >= 5) winner = me.Session;
        turn++;
        return "ACCEPTED";
    }

    public void Dispose() { keys.Dispose(); serial.Dispose(); }
}
