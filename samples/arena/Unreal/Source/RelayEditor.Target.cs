using UnrealBuildTool;
public class RelayEditorTarget : TargetRules
{
    public RelayEditorTarget(TargetInfo target) : base(target)
    {
        Type = TargetType.Editor;
        DefaultBuildSettings = BuildSettingsVersion.Latest;
        ExtraModuleNames.Add("Relay");
    }
}
