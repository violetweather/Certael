using Certael.Unity;
using Certael.Server.Actions;

namespace Certael.Server.Tests;

public sealed class UnityAdapterTests
{
    [Fact]
    public void UnityFacadeCompletesNativeSessionLifecycle()
    {
        using var client = new CertaelClient();
        Assert.Equal(32, client.CreateSessionPublicKey().Length);
        Assert.Equal(64, client.SignRedemption(Guid.NewGuid(), new byte[32]).Length);
        client.ActivateSession(new CertaelSessionBinding {
            SessionId = "unity-session", GameId = "game", EnvironmentId = "test",
            MatchId = "match", BuildId = "build", ExpiresAtUnix = 4102444800,
            InitialSequence = 4, BindingDigest = Enumerable.Repeat((byte)7, 32).ToArray()
        });

        byte[] envelope = client.AuthorizeAction("inventory.craft", "example.Craft.v1", 1, [1, 2, 3]);
        AuthorizedAction<byte[]> action = BinaryActionEnvelopeCodec.Decode(envelope, DateTimeOffset.UtcNow);
        Assert.Equal("unity-session", action.SessionId);
        Assert.Equal(4UL, action.Sequence);
        Assert.Equal("inventory.craft", action.ActionType);
    }

    private sealed class SingleSession(CertaelServerSession session) : ICertaelSessionResolver
    {
        public bool TryGetSession(ulong connectionId, out CertaelServerSession resolved)
        {
            resolved = session;
            return connectionId == 7;
        }
    }

    private sealed class EchoHandler : ICertaelServerActionHandler
    {
        public CertaelActionResponse Handle(ulong connectionId, CertaelVerifiedAction action) =>
            CertaelActionResponse.Accept(action.Payload);
    }

    [Fact]
    public void UnityServerRouterVerifiesAdmitsOnceAndRejectsForeignSessions()
    {
        using var client = new CertaelClient();
        byte[] publicKey = client.CreateSessionPublicKey();
        byte[] digest = Enumerable.Repeat((byte)9, 32).ToArray();
        client.ActivateSession(new CertaelSessionBinding {
            SessionId = "unity-server-session", GameId = "game", EnvironmentId = "test",
            MatchId = "match", BuildId = "build", ExpiresAtUnix = 4102444800,
            InitialSequence = 1, BindingDigest = digest
        });
        byte[] envelope = client.AuthorizeAction("inventory.craft", "example.Craft.v1", 1, [4, 5]);
        var session = new CertaelServerSession {
            SessionId = "unity-server-session", BindingDigest = digest, EphemeralPublicKey = publicKey,
            ExpiresAtUnix = 4102444800
        };
        var router = new CertaelServerRouter(new SingleSession(session), new EchoHandler());

        CertaelActionResponse first = router.Process(7, envelope);
        Assert.True(first.Accepted);
        Assert.Equal(new byte[] { 4, 5 }, first.Payload);
        Assert.Equal("DUPLICATE_ACTION", router.Process(7, envelope).PublicReason);
        Assert.Equal("SESSION_NOT_FOUND", router.Process(8, envelope).PublicReason);

        var foreign = new CertaelServerSession {
            SessionId = "unity-server-session", BindingDigest = digest,
            EphemeralPublicKey = new byte[32], ExpiresAtUnix = 4102444800
        };
        Assert.False(CertaelServerVerifier.TryVerify(foreign, envelope, out _, out string reason));
        Assert.Equal("INVALID_ACTION_PROOF", reason);
    }
}
