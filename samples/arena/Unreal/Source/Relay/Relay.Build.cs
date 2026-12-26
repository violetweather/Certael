using UnrealBuildTool;
public class Relay : ModuleRules
{
    public Relay(ReadOnlyTargetRules target) : base(target)
    {
        PCHUsage = PCHUsageMode.UseExplicitOrSharedPCHs;
        PublicDependencyModuleNames.AddRange(new[] { "Core", "CoreUObject", "Engine", "InputCore", "HTTP", "Json", "Certael" });
    }
}
