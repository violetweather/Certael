"""Run Relay with two desktop clients from an unpacked Certael Godot package."""
import argparse
import contextlib
import pathlib
import os
import shutil
import socket
import subprocess
import tempfile
import time

root = pathlib.Path(__file__).resolve().parent
parser = argparse.ArgumentParser()
parser.add_argument("package", type=pathlib.Path)
parser.add_argument("--smoke", action="store_true")
parser.add_argument("--agent", type=pathlib.Path, help="Run a short protected trial on Linux")
args = parser.parse_args()
if args.agent and not args.smoke:
    parser.error("--agent requires --smoke")
addon = args.package / "addons" / "certael"
if not (addon / "plugin.cfg").is_file():
    parser.error("Use the extracted Godot package directory.")
subprocess.run(["dotnet", "build", root / "Server", "-c", "Release"], check=True)
with tempfile.TemporaryDirectory() as temp, contextlib.ExitStack() as stack:
    game = pathlib.Path(temp) / "game"
    project = game / "project"
    shutil.copytree(root / "Godot", project, ignore=shutil.ignore_patterns(".godot", "addons"))
    shutil.copytree(addon, project / "addons" / "certael")
    godot = ["godot", "--path", project]
    (project / ".godot").mkdir()
    (project / ".godot/extension_list.cfg").write_text("res://addons/certael/certael.gdextension\n")

    env = os.environ.copy()
    env.pop("RELAY_PROBE_ROOT", None)
    if args.agent:
        shutil.copy2(shutil.which("godot"), game / "godot")
        env["RELAY_PROBE_ROOT"] = str(game)
        godot = [args.agent.resolve(strict=True), "launch", "--game", game / "godot",
                 "--trust-store", pathlib.Path(temp) / "trust.json", "--", "--path", project]

    def start(cmd, **kwargs):
        proc = stack.enter_context(subprocess.Popen(cmd, **kwargs))
        stack.callback(lambda: proc.kill() if proc.poll() is None else None)
        return proc

    with socket.socket() as probe:
        if probe.connect_ex(("127.0.0.1", 5078)) == 0:
            raise SystemExit("Port 5078 is already in use.")
    host = start(["dotnet", root / "Server/bin/Release/net10.0/Arena.dll",
                  "--Logging:LogLevel:Default=Warning"], env=env)
    for _ in range(100):
        if host.poll() is not None:
            raise SystemExit("Server exited")
        try:
            socket.create_connection(("127.0.0.1", 5078), timeout=0.2).close()
            break
        except OSError:
            time.sleep(0.1)
    else:
        raise SystemExit("Server did not start")
    trial = ["--headless", "--", "--smoke"] + (["--agent"] if args.agent else [])
    logs = [tempfile.TemporaryFile(mode="w+b") for _ in range(2)] if args.smoke else [None, None]
    for log in logs:
        if log:
            stack.callback(log.close)
    clients = [start([*godot, *trial] if args.smoke else
                     [*godot, "--position", f"{x},100"], stdout=log, stderr=subprocess.STDOUT)
               for x, log in zip((40, 840), logs)]
    for client, log in zip(clients, logs):
        status = client.wait(timeout=45 if args.smoke else None)
        if log:
            log.seek(0)
            text = log.read().decode(errors="replace")
            print(text, end="")
            if "RELAY_OK " not in text or (args.agent and "RELAY_AGENT_OK" not in text):
                raise SystemExit("Client did not complete its checks")
        if status:
            raise SystemExit("Client failed")
