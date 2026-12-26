"""Create a new desktop sample from trusted, verified engine files."""
from argparse import ArgumentParser
from pathlib import Path
import json
import shutil

parser = ArgumentParser(description=__doc__)
parser.add_argument("engine", choices=("unity", "unreal", "godot"))
parser.add_argument("package", type=Path, help="extracted release directory")
parser.add_argument("output", type=Path, help="new directory outside the source and package")
args = parser.parse_args()
source = Path(__file__).resolve().parent
package = args.package.resolve(strict=True)
output = args.output.resolve()
if output.exists() or output.is_relative_to(package) or output.is_relative_to(source):
    parser.error("Choose a new directory outside both source and package.")

if args.engine == "unity":
    if not (package / "package.json").is_file() and (package / "package/package.json").is_file():
        package = package / "package"
    if json.loads((package / "package.json").read_text())["name"] != "dev.certael.sdk":
        parser.error("Expected Certael Unity package")
    output.mkdir(parents=True)
    shutil.copytree(source / "Unity", output / "Assets")
    shutil.copytree(package, output / "Packages/dev.certael.sdk")
    (output / "Packages/manifest.json").write_text(json.dumps({"dependencies": {
        "com.unity.modules.imgui": "1.0.0",
        "com.unity.modules.unitywebrequest": "1.0.0",
        "com.unity.modules.jsonserialize": "1.0.0"
    }}, indent=2))
    (output / "ProjectSettings").mkdir()
    (output / "ProjectSettings/ProjectVersion.txt").write_text("m_EditorVersion: 6000.3.16f1\n")
elif args.engine == "unreal":
    if not (package / "Certael/Certael.uplugin").is_file():
        parser.error("Expected the folder containing Certael/Certael.uplugin")
    shutil.copytree(source / "Unreal", output, ignore=shutil.ignore_patterns(
        "Plugins", "Intermediate", "Saved", "Binaries", "DerivedDataCache"))
    shutil.copytree(package / "Certael", output / "Plugins/Certael")
else:
    if not (package / "addons/certael/plugin.cfg").is_file():
        parser.error("Expected the folder containing addons/certael/plugin.cfg")
    shutil.copytree(source / "Godot", output, ignore=shutil.ignore_patterns(".godot", "addons"))
    shutil.copytree(package / "addons/certael", output / "addons/certael")
print(output)
