using System.Text;
using Certael.Server.Integrations;

namespace Certael.Integrations.PlayStation;

/// <summary>Result of exchanging a PSN authorization code on your authoritative server.</summary>
/// <param name="Environment">PSN environment that issued the code, for example "np" or a development environment.</param>
public sealed record PsnAuthorizationResult(bool Authenticated, string AccountId, string ClientId,
    string Environment, byte[] AuthoritativeResponse);

/// <summary>
/// Exchanges a one-time PSN authorization code using your server credentials. Implement
/// it with the PlayStation Partners documentation for your title; Certael does not embed
/// NDA-covered endpoints or credentials.
/// </summary>
public interface IPsnAuthorizationClient
{
    ValueTask<PsnAuthorizationResult> ExchangeAuthorizationCodeAsync(string clientId,
        string authorizationCode, CancellationToken cancellationToken);
}

/// <summary>
/// Verifies a PSN authorization code relayed by the client. Codes from any environment
/// other than <paramref name="expectedEnvironment"/> are rejected, so development-network
/// accounts cannot enter production.
/// </summary>
public sealed class PlayStationAuthorizationCodeVerifier(IPsnAuthorizationClient client,
    string expectedEnvironment, TimeProvider clock) : IPlayerIdentityVerifier, IPlatformIdentityVerifier
{
    public string Provider => "psn";

    public async ValueTask<VerifiedPlayerIdentity> VerifyAsync(ExternalIdentityAssertion assertion,
        CancellationToken cancellationToken = default)
    {
        DateTimeOffset now = clock.GetUtcNow();
        IntegrationValidation.ValidateAssertion(assertion, Provider, now);
        if (assertion.OpaqueAssertion.Length > 4096)
            throw new IntegrationException("PSN_CODE_INVALID", "PSN authorization code is too large.");
        PsnAuthorizationResult result;
        try
        {
            result = await client.ExchangeAuthorizationCodeAsync(assertion.ApplicationId,
                Encoding.ASCII.GetString(assertion.OpaqueAssertion), cancellationToken);
        }
        catch (Exception exception) when (exception is not (OperationCanceledException or IntegrationException))
        {
            throw new IntegrationException("PSN_UNAVAILABLE", "PSN identity verification is unavailable.");
        }
        if (!result.Authenticated || result.ClientId != assertion.ApplicationId)
            throw new IntegrationException("PSN_IDENTITY_REJECTED", "PSN rejected the authorization code.");
        if (!string.Equals(result.Environment, expectedEnvironment, StringComparison.Ordinal))
            throw new IntegrationException("PSN_ENVIRONMENT_MISMATCH",
                "The PSN account belongs to a different network environment.");
        return IntegrationValidation.Verified(Provider, result.AccountId, result.ClientId,
            result.AuthoritativeResponse, now);
    }

    public ValueTask<NormalizedPlatformProof> VerifyIdentityAsync(PlatformProofRequest request,
        CancellationToken cancellationToken = default) =>
        PlayStationProofs.VerifyAsync(this, request, clock, cancellationToken);
}

/// <summary>
/// Verifies PSN ID tokens (signed JWTs) when your PSN integration issues them. Configure
/// the issuer, accepted client IDs, and JWKS from the PlayStation Partners documentation.
/// </summary>
public sealed class PlayStationIdTokenVerifier(IPlatformSigningKeySource keys, PlatformTokenOptions options,
    TimeProvider clock) : IPlayerIdentityVerifier, IPlatformIdentityVerifier
{
    public string Provider => "psn";

    public async ValueTask<VerifiedPlayerIdentity> VerifyAsync(ExternalIdentityAssertion assertion,
        CancellationToken cancellationToken = default)
    {
        DateTimeOffset now = clock.GetUtcNow();
        IntegrationValidation.ValidateAssertion(assertion, Provider, now);
        if (!options.Audiences.Contains(assertion.ApplicationId, StringComparer.Ordinal))
            throw new IntegrationException("PSN_APPLICATION_NOT_ACCEPTED", "The PSN client is not configured for this game.");
        ValidatedPlatformToken token;
        try
        {
            token = await PlatformTokenValidator.ValidateAsync(Encoding.ASCII.GetString(assertion.OpaqueAssertion),
                options, keys, now, Provider, cancellationToken);
        }
        catch (Exception exception) when (exception is not (OperationCanceledException or IntegrationException))
        {
            throw new IntegrationException("PSN_UNAVAILABLE", "PSN identity verification is unavailable.");
        }
        if (!token.Audiences.Contains(assertion.ApplicationId, StringComparer.Ordinal))
            throw new IntegrationException("PSN_APPLICATION_MISMATCH", "The token was issued for another PSN client.");
        return IntegrationValidation.Verified(Provider, token.Subject, assertion.ApplicationId, token.Payload, now);
    }

    public ValueTask<NormalizedPlatformProof> VerifyIdentityAsync(PlatformProofRequest request,
        CancellationToken cancellationToken = default) =>
        PlayStationProofs.VerifyAsync(this, request, clock, cancellationToken);
}

internal static class PlayStationProofs
{
    public static async ValueTask<NormalizedPlatformProof> VerifyAsync(IPlayerIdentityVerifier verifier,
        PlatformProofRequest request, TimeProvider clock, CancellationToken cancellationToken)
    {
        DateTimeOffset now = clock.GetUtcNow();
        if (request.Provider != verifier.Provider || request.Nonce is null or { Length: not 32 }
            || request.Assertion is null or { Length: < 1 or > 16 * 1024 }
            || !IntegrationValidation.Identifier(request.ExpectedSubject)
            || !IntegrationValidation.Identifier(request.ApplicationId)
            || request.IssuedAt > now || now - request.IssuedAt > TimeSpan.FromMinutes(5))
            throw new IntegrationException("INVALID_PSN_PROOF", "PSN identity proof request is invalid.");
        VerifiedPlayerIdentity identity = await verifier.VerifyAsync(new ExternalIdentityAssertion(verifier.Provider,
            request.ApplicationId, request.Assertion, now.AddMinutes(5)), cancellationToken);
        if (identity.Subject != request.ExpectedSubject)
            throw new IntegrationException("PSN_SUBJECT_MISMATCH", "PSN subject does not match.");
        return new(PlatformProofKind.Identity, verifier.Provider, identity.Subject, identity.ApplicationId,
            request.IssuedAt, identity.VerifiedAt, [], identity.ClaimsDigest,
            PlatformProofTrust.Verified, "VERIFIED_IDENTITY");
    }
}
