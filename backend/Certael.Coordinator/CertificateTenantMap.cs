namespace Certael.Coordinator;

public sealed record TenantBinding(string CertificateSha256, string TenantId);

public sealed class CertificateTenantMap
{
    private readonly Dictionary<string, string> _tenants = new(StringComparer.OrdinalIgnoreCase);

    public CertificateTenantMap(IEnumerable<TenantBinding> bindings, bool insecureDevelopment)
    {
        foreach (TenantBinding binding in bindings)
        {
            if (binding is null || binding.CertificateSha256 is not { Length: 64 } || !binding.CertificateSha256.All(char.IsAsciiHexDigit)
                || binding.TenantId is not { Length: > 0 and <= 128 }
                || !binding.TenantId.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' or ':')
                || !_tenants.TryAdd(binding.CertificateSha256, binding.TenantId))
                throw new InvalidOperationException("Invalid or duplicate coordinator certificate binding.");
        }
        if (!insecureDevelopment && _tenants.Count == 0)
            throw new InvalidOperationException("Coordinator:TenantBindings is required for mTLS.");
    }

    public string? Resolve(string certificateSha256) => _tenants.GetValueOrDefault(certificateSha256);
}
