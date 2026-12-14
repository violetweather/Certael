"""Exercise the packaged native adapter with a real Godot editor and optional players."""

import argparse
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile


ROOT = Path(__file__).resolve().parents[1]


def run(executable, cwd, *args, expect_sample=False, expect_visibility=False, expect_content=False):
    result = subprocess.run(
        [executable, "--headless", *args], cwd=cwd, timeout=120,
        stdout=subprocess.PIPE, stderr=subprocess.STDOUT, encoding="utf-8", errors="replace",
    )
    # Godot can exit with code zero after a script or extension load error.
    if (result.returncode or "ERROR:" in result.stdout
            or (expect_content and "CERTAEL_CONTENT_OK" not in result.stdout)
            or (expect_visibility and "CERTAEL_VISIBILITY_OK" not in result.stdout)
            or (expect_sample and "CERTAEL_GODOT_OK " not in result.stdout)):
        raise SystemExit(f"Godot {args} failed (exit {result.returncode})\n{result.stdout}")
    for line in result.stdout.splitlines():
        if "CERTAEL_CONTENT_OK" in line or "CERTAEL_VISIBILITY_OK" in line or "CERTAEL_GODOT_OK " in line or "WARNING:" in line:
            print(line)


def smoke(editor, directory, export, web):
    project = directory / "project"
    shutil.copytree(ROOT / "samples/godot", project,
                    ignore=shutil.ignore_patterns(".godot", "addons", "*.uid"))
    shutil.copytree(ROOT / "engines/godot/addons/certael", project / "addons/certael")
    # Give the editor time to finish GDExtension documentation generation
    # before exiting a fresh headless import (godotengine/godot#111048).
    run(editor, project, "--import", "--frame-delay", "1000")
    run(editor, project, "--quit-after", "120", expect_sample=True)
    run(editor, project, "--script", "visibility_smoke.gd", expect_visibility=True)
    run(editor, project, "--script", "content_smoke.gd", expect_content=True)
    if web:
        output = directory / "web"
        output.mkdir()
        run(editor, project, "--export-release", "Web", output / "index.html")
        subprocess.run(["node", ROOT / "scripts/smoke-godot-web.mjs", output], check=True, timeout=90)
    if not export:
        return
    windows = sys.platform == "win32"
    preset = "Windows Desktop" if windows else "Linux"
    for mode in ("debug", "release"):
        output = directory / mode
        output.mkdir()
        print(f"Exporting and running {preset} {mode}")
        binary = output / ("sample.exe" if windows else "sample.x86_64")
        run(editor, project, f"--export-{mode}", preset, binary)
        player = output / "sample.console.exe" if windows else binary
        run(player, output, "--quit-after", "120", expect_sample=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("editor", type=Path, help="Path to the editor (console executable on Windows)")
    parser.add_argument("--version", help="Require this exact official stable release, e.g. 4.8")
    parser.add_argument("--export", action="store_true", help="Also run Windows or Linux x86-64 exports")
    parser.add_argument("--web", action="store_true", help="Export and run the Web preset in Chromium")
    args = parser.parse_args()
    editor = args.editor.resolve(strict=True)
    version = subprocess.check_output([editor, "--version"], text=True, timeout=30).strip()
    print(f"Testing Godot {version}")
    if args.version and not version.startswith(f"{args.version}.stable.official."):
        raise SystemExit(f"Expected Godot {args.version} stable")
    if args.export and sys.platform not in ("win32", "linux"):
        parser.error("--export requires Windows or Linux x86-64")
    with tempfile.TemporaryDirectory(prefix="certael-godot-") as directory:
        smoke(editor, Path(directory), args.export, args.web)
