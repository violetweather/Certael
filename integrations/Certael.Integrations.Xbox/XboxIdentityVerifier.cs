using System.Text;
using System.Text.Json;
using Certael.Server.Integrations;

namespace Certael.Integrations.Xbox;

/// <summary>
/// Turns an encrypted Xbox services token (JWE, issued to your relying party) into its
/// signed inner token. Implement it with your relying-party private key held in a KMS or
/// HSM, following the Microsoft Game Development Kit documentation. Certael never needs
/// the private key itself.
/// </summary>
public interface IXboxTokenDecryptor
{
    ValueTask<string> DecryptAsync(string encryptedToken, CancellationToken cancellationToken);
}

/// <param name="Token">Issuer, relying-party URIs as audiences, subject claim (for example the XUID claim), and allowed algorithms.</param>
/// <param name="ApplicationId">Short identifier your game server sends as the assertion's application ID (for example the title ID).</param>
/// <param name="SandboxClaim">Claim that carries the Xbox sandbox, when your relying party receives it.</param>
/// <param name="ExpectedSandbox">Required sandbox (for example RETAIL in production). Null disables the check.</param>
public sealed record XboxTokenOptions(PlatformTokenOptions Token, string ApplicationId,
    string? SandboxClaim = null, string? ExpectedSandbox = null);

/// <summary>
/// Verifies Xbox services tokens: decrypts through <see cref="IXboxTokenDecryptor"/> when the
/// token is a JWE, validates the inner JWS signature against Xbox signing keys, checks issuer,
/// audience, lifetime, and optionally the sandbox, and returns the configured subject claim.
/// </summary>
public sealed class XboxIdentityVerifier(IXboxTokenDecryptor? decryptor, IPlatformSigningKeySource keys,
    XboxTokenOptions options, TimeProvider clock) : IPlayerIdentityVerifier, IPlatformIdentityVerifier
{
    public string Provider => "xbox";

    public async ValueTask<VerifiedPlayerIdentity> VerifyAsync(ExternalIdentityAssertion assertion,
        CancellationToken cancellationToken = default)
    {
        DateTimeOffset now = clock.GetUtcNow();
        IntegrationValidation.ValidateAssertion(assertion, Provider, now);
        if (!string.Equals(assertion.ApplicationId, options.ApplicationId, StringComparison.Ordinal))
            throw new IntegrationException("XBOX_APPLICATION_NOT_ACCEPTED",
                "The Xbox application is not configured for this game.");
        string token = Encoding.ASCII.GetString(assertion.OpaqueAssertion);
        ValidatedPlatformToken validated;
        try
        {
            if (token.Count(character => character == '.') == 4)
            {
                if (decryptor is null)
                    throw new IntegrationException("XBOX_TOKEN_ENCRYPTED",
                        "Encrypted Xbox tokens need a configured relying-party decryptor.");
                token = await decryptor.DecryptAsync(token, cancellationToken);
            }
            validated = await PlatformTokenValidator.ValidateAsync(token, options.Token, keys, now, Provider,
                cancellationToken);
        }
        catch (Exception exception) when (exception is not (OperationCanceledException or IntegrationException))
        {
            throw new IntegrationException("XBOX_UNAVAILABLE", "Xbox identity verification is unavailable.");
        }
        if (options.ExpectedSandbox is { Length: > 0 } expected)
        {
            string? sandbox = options.SandboxClaim is { Length: > 0 } claim
                && validated.Claims.TryGetProperty(claim, out JsonElement value)
                && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
            if (!string.Equals(sandbox, expected, StringComparison.Ordinal))
                throw new IntegrationException("XBOX_SANDBOX_MISMATCH",
                    "The token was issued in a different Xbox sandbox.");
        }
        return IntegrationValidation.Verified(Provider, validated.Subject, assertion.ApplicationId,
            validated.Payload, now);
    }

    public async ValueTask<NormalizedPlatformProof> VerifyIdentityAsync(PlatformProofRequest request,
        CancellationToken cancellationToken = default)
    {
        DateTimeOffset now = clock.GetUtcNow();
        if (request.Provider != Provider || request.Nonce is null or { Length: not 32 }
            || request.Assertion is null or { Length: < 1 or > 16 * 1024 }
            || !IntegrationValidation.Identifier(request.ExpectedSubject)
            || !IntegrationValidation.Identifier(request.ApplicationId)
            || request.IssuedAt > now || now - request.IssuedAt > TimeSpan.FromMinutes(5))
            throw new IntegrationException("INVALID_XBOX_PROOF", "Xbox identity proof request is invalid.");
        VerifiedPlayerIdentity identity = await VerifyAsync(new ExternalIdentityAssertion(Provider,
            request.ApplicationId, request.Assertion, now.AddMinutes(5)), cancellationToken);
        if (identity.Subject != request.ExpectedSubject)
            throw new IntegrationException("XBOX_SUBJECT_MISMATCH", "Xbox subject does not match.");
        return new(PlatformProofKind.Identity, Provider, identity.Subject, identity.ApplicationId,
            request.IssuedAt, identity.VerifiedAt, [], identity.ClaimsDigest,
            PlatformProofTrust.Verified, "VERIFIED_IDENTITY");
    }
}
