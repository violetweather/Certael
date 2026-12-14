using UnrealBuildTool;
using System.IO;

public class Certael : ModuleRules
{
    public Certael(ReadOnlyTargetRules Target) : base(Target)
    {
        PCHUsage = PCHUsageMode.UseExplicitOrSharedPCHs;
        PublicDependencyModuleNames.AddRange(new[] { "Core", "CoreUObject", "Engine" });
        string Native = Path.GetFullPath(Path.Combine(ModuleDirectory, "..", "..", "Native"));
        bool bHasAgentProbe = true;
        PublicIncludePaths.Add(Path.Combine(Native, "include"));
        if (Target.Platform == UnrealTargetPlatform.Win64)
        {
            PublicAdditionalLibraries.Add(Path.Combine(Native, "Win64", "certael_c_api.lib"));
            PublicAdditionalLibraries.Add(Path.Combine(Native, "Win64", "certael_agent_probe.lib"));
            PublicDelayLoadDLLs.Add("certael_c_api.dll");
            PublicDelayLoadDLLs.Add("certael_agent_probe.dll");
            RuntimeDependencies.Add("$(PluginDir)/Binaries/Win64/certael_c_api.dll");
            RuntimeDependencies.Add("$(PluginDir)/Binaries/Win64/certael_agent_probe.dll");
        }
        else if (Target.Platform == UnrealTargetPlatform.Linux)
        {
            PublicAdditionalLibraries.Add(Path.Combine(Native, "Linux", "libcertael_c_api.a"));
            PublicAdditionalLibraries.Add(Path.Combine(Native, "Linux", "libcertael_agent_probe.a"));
        }
        else if (Target.Platform == UnrealTargetPlatform.Mac)
        {
            string Architecture = Target.Architecture.ToString().ToLowerInvariant();
            string Folder = Architecture.Contains("arm64") ? "arm64" : "x86_64";
            PublicAdditionalLibraries.Add(Path.Combine(Native, "Mac", Folder, "libcertael_c_api.a"));
            PublicAdditionalLibraries.Add(Path.Combine(Native, "Mac", Folder, "libcertael_agent_probe.a"));
        }
        else if (Target.Platform == UnrealTargetPlatform.Android)
        {
            // Mobile has no Certael Agent: the probe is replaced by stubs that report
            // CERTAEL_PROBE_UNSUPPORTED_PLATFORM. Server-side protection is unchanged.
            PublicAdditionalLibraries.Add(Path.Combine(Native, "Android", "arm64-v8a", "libcertael_c_api.a"));
            PublicSystemLibraries.Add("log");
            bHasAgentProbe = false;
        }
        else if (Target.Platform == UnrealTargetPlatform.IOS)
        {
            PublicAdditionalLibraries.Add(Path.Combine(Native, "IOS", "libcertael_c_api.a"));
            PublicFrameworks.Add("Security");
            bHasAgentProbe = false;
        }
        else
        {
            throw new BuildException("Certael supports Win64, Linux, macOS, Android, and iOS targets in this release.");
        }
        PublicDefinitions.Add("WITH_CERTAEL_AGENT=" + (bHasAgentProbe ? "1" : "0"));
    }
}
