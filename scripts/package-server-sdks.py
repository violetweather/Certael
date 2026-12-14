"""Build and test the standalone server SDK bundle. Run with Python 3.11+."""
import argparse
import sys
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
import tomllib
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]


def run(*args, cwd=ROOT):
    subprocess.run(args, cwd=cwd, check=True)


def version_of(path):
    return tomllib.loads((ROOT / path).read_text())


def package(out, tag):
    cargo = version_of("Cargo.toml")["workspace"]
    version = cargo["package"]["version"]
    if tag and tag != "v" + version:
        raise SystemExit(f"Release tag {tag} differs from Core v{version}")
    java_version = ET.parse(ROOT / "server-sdk/java/pom.xml").findtext("{*}version")
    py_version = version_of("server-sdk/python/pyproject.toml")["project"]["version"]
    if java_version != version or py_version != version.replace("-alpha.", "a").replace("-beta.", "b").replace("-rc.", "rc"):
        raise SystemExit("The Java, Python and Rust SDK versions must agree")
    out.mkdir(parents=True, exist_ok=False)
    with tempfile.TemporaryDirectory() as tmp:
        work = Path(tmp)
        # Only source files from the index belong in a source distribution.
        paths = subprocess.check_output([
            "git", "ls-files", "-z", "--", "LICENSE", "Cargo.toml", "Cargo.lock",
            "runtime/certael-core", "server-sdk/rust", "server-sdk/go", "server-sdk/java",
            "server-sdk/python", "protocol/vectors", "docs/server-sdks.md",
        ], cwd=ROOT).decode().split("\0")
        for path in filter(None, paths):
            dest = work / path
            dest.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(ROOT / path, dest)
        (work / "SOURCE_COMMIT").write_bytes(subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT))
        # Keep workspace-inherited metadata and dependencies without the desktop tools.
        manifest = work / "Cargo.toml"
        manifest.write_text(re.sub(r"(?ms)^members = \[.*?^\]",
                                   'members = ["runtime/certael-core", "server-sdk/rust"]',
                                   manifest.read_text(), count=1))
        target = Path(tmp) / "target"
        run("cargo", "test", "--workspace", "--target-dir", target, cwd=work)
        subprocess.run(["cargo", "metadata", "--locked", "--no-deps", "--format-version", "1"],
                       stdout=subprocess.DEVNULL, cwd=work, check=True)
        shutil.rmtree(target)
        run("go", "test", "./...", cwd=work / "server-sdk/go")
        java = work / "server-sdk/java"
        run("mvn", "-B", "-ntp", "verify", cwd=java)
        jar = f"certael-server-{version}.jar"
        shutil.move(java / "target" / jar, java / jar)
        shutil.rmtree(java / "target")
        python = work / "server-sdk/python"
        run(sys.executable, "-m", "pip", "wheel", "--no-deps", "-w", python, ".", cwd=python)
        wheel, = python.glob("*.whl")
        with tempfile.TemporaryDirectory() as test:
            run(sys.executable, "-m", "venv", test)
            exe = Path(test) / "bin/python"
            run(exe, "-m", "pip", "install", f"{wheel}[test]")
            run(exe, "-B", "-m", "pytest", "-p", "no:cacheprovider", python / "tests", cwd=test)
        for path in work.iterdir():
            shutil.move(path, out / path.name)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path)
    parser.add_argument("--tag")
    args = parser.parse_args()
    package(args.output.resolve(), args.tag)
