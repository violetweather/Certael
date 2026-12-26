using UnrealBuildTool;
public class RelayTarget : TargetRules
{
    public RelayTarget(TargetInfo target) : base(target)
    {
        Type = TargetType.Game;
        DefaultBuildSettings = BuildSettingsVersion.Latest;
        ExtraModuleNames.Add("Relay");
    }
}
