// Measures the .NET server path for one action: strict decode, session binding
// digest, Ed25519 proof verification, and the action digest. Run it with:
//
//   dotnet run -c Release --project tools/Certael.CodecBench
//
// It prints one JSON object. It measures one thread in one process. It does not
// measure the API, Redis, PostgreSQL, or game callbacks.
using System.Diagnostics;
using System.Security.Cryptography;
using Certael.Server.Actions;
using NSec.Cryptography;

using Key key = Key.Create(SignatureAlgorithm.Ed25519);
byte[] publicKey = key.PublicKey.Export(KeyBlobFormat.RawPublicKey);
var session = new SessionAuthorization("session-000001", "tenant-a", "game-a", "production",
    "player:steam:76561198000000000", "match-42", "server-eu-1", "build-2026.11",
    DateTimeOffset.MaxValue, 1, ulong.MaxValue, publicKey);
var unsigned = new AuthorizedAction<byte[]>("session-000001", 9, Guid.NewGuid(), "inventory.craft", 1,
    DateTimeOffset.UnixEpoch, 123_456, new byte[32], new byte[32], new byte[32], new byte[64],
    1, 0, "example.Craft.v1", SessionBindingDigest.Compute(session));
byte[] signature = SignatureAlgorithm.Ed25519.Sign(key,
    [.. "certael.action.v1\0"u8, .. BinaryActionEnvelopeCodec.EncodeSigned(unsigned)]);
byte[] envelope = BinaryActionEnvelopeCodec.Encode(unsigned with { PossessionProof = signature });
var verifier = new Ed25519ActionProofVerifier();

(double codecNanoseconds, long codecBytes) = Measure(900_000, () =>
{
    AuthorizedAction<byte[]> action = BinaryActionEnvelopeCodec.Decode(envelope, DateTimeOffset.UnixEpoch);
    _ = BinaryActionEnvelopeCodec.EncodeSigned(action);
    _ = SessionBindingDigest.Compute(session);
});
(double verifyNanoseconds, long verifyBytes) = Measure(300_000, () =>
{
    AuthorizedAction<byte[]> action = BinaryActionEnvelopeCodec.Decode(envelope, DateTimeOffset.UnixEpoch);
    _ = SessionBindingDigest.Compute(session);
    if (!verifier.Verify(action, publicKey)) throw new InvalidOperationException("Proof did not verify.");
    _ = SHA256.HashData(BinaryActionEnvelopeCodec.EncodeSigned(action));
});

Console.WriteLine($$"""
{"envelope_bytes":{{envelope.Length}},"codec_nanoseconds_per_action":{{codecNanoseconds:F0}},"codec_allocated_bytes_per_action":{{codecBytes}},"verify_nanoseconds_per_action":{{verifyNanoseconds:F0}},"verify_allocated_bytes_per_action":{{verifyBytes}},"verify_actions_per_second":{{1e9 / verifyNanoseconds:F0}}}
""");

// Returns the best of five rounds, after a warm-up that lets the JIT finish.
static (double Nanoseconds, long AllocatedBytes) Measure(int iterations, Action body)
{
    for (int index = 0; index < 20_000; index++) body();
    double best = double.MaxValue;
    long allocated = 0;
    for (int round = 0; round < 5; round++)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        long before = GC.GetAllocatedBytesForCurrentThread();
        long started = Stopwatch.GetTimestamp();
        for (int index = 0; index < iterations; index++) body();
        double seconds = Stopwatch.GetElapsedTime(started).TotalSeconds;
        allocated = (GC.GetAllocatedBytesForCurrentThread() - before) / iterations;
        best = Math.Min(best, seconds);
    }
    return (best / iterations * 1e9, allocated);
}
