extern alias certaelcli;

namespace Certael.Server.Tests;

public class DoctorTests
{
    [Fact]
    public async Task OnlyClaimsChecksThatRan()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.Equal(0, await certaelcli::CertaelCli.RunAsync(["doctor"], output, error));
        Assert.Contains("PASS local action", output.ToString());
        Assert.Contains("SKIP suite", output.ToString());
        Assert.Contains("SKIP API", output.ToString());
        Assert.Equal(2, await certaelcli::CertaelCli.RunAsync(["doctor", "--api", "http://example.org"], output, error));
        Assert.NotEqual(0, await certaelcli::CertaelCli.RunAsync(["doctor", "--root",
            Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))], output, error));
    }
}
