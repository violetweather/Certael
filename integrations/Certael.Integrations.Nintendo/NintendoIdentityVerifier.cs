using System.Text;
using Certael.Server.Integrations;

namespace Certael.Integrations.Nintendo;

/// <summary>
/// Verifies Nintendo Account ID tokens (signed JWTs) that your game obtains on device.
/// Configure the issuer, accepted application IDs (audiences), and JWKS location from
/// the Nintendo Developer Portal documentation for your title; Certael does not embed
/// NDA-covered endpoint values.
/// </summary>
public sealed class NintendoIdentityVerifier(IPlatformSigningKeySource keys, PlatformTokenOptions options,
    TimeProvider clock) : IPlayerIdentityVerifier, IPlatformIdentityVerifier
{
    public string Provider => "nintendo";

    public async ValueTask<VerifiedPlayerIdentity> VerifyAsync(ExternalIdentityAssertion assertion,
        CancellationToken cancellationToken = default)
    {
        DateTimeOffset now = clock.GetUtcNow();
        IntegrationValidation.ValidateAssertion(assertion, Provider, now);
        if (!options.Audiences.Contains(assertion.ApplicationId, StringComparer.Ordinal))
            throw new IntegrationException("NINTENDO_APPLICATION_NOT_ACCEPTED",
                "The Nintendo application is not configured for this game.");
        ValidatedPlatformToken token;
        try
        {
            token = await PlatformTokenValidator.ValidateAsync(
                Encoding.ASCII.GetString(assertion.OpaqueAssertion), options, keys, now, Provider,
                cancellationToken);
        }
        catch (Exception exception) when (exception is not (OperationCanceledException or IntegrationException))
        {
            throw new IntegrationException("NINTENDO_UNAVAILABLE", "Nintendo identity verification is unavailable.");
        }
        if (!token.Audiences.Contains(assertion.ApplicationId, StringComparer.Ordinal))
            throw new IntegrationException("NINTENDO_APPLICATION_MISMATCH",
                "The token was issued for another Nintendo application.");
        return IntegrationValidation.Verified(Provider, token.Subject, assertion.ApplicationId, token.Payload, now);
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
            throw new IntegrationException("INVALID_NINTENDO_PROOF", "Nintendo identity proof request is invalid.");
        VerifiedPlayerIdentity identity = await VerifyAsync(new ExternalIdentityAssertion(Provider,
            request.ApplicationId, request.Assertion, now.AddMinutes(5)), cancellationToken);
        if (identity.Subject != request.ExpectedSubject)
            throw new IntegrationException("NINTENDO_SUBJECT_MISMATCH", "Nintendo subject does not match.");
        return new(PlatformProofKind.Identity, Provider, identity.Subject, identity.ApplicationId,
            request.IssuedAt, identity.VerifiedAt, [], identity.ClaimsDigest,
            PlatformProofTrust.Verified, "VERIFIED_IDENTITY");
    }
}
