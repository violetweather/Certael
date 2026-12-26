"""Promote a disposable PostgreSQL and Redis replica pair. Requires Linux Docker and .NET 10."""
import os
from pathlib import Path
import secrets
import subprocess
import time
from uuid import uuid4

pg = "postgres:17-alpine@sha256:84962f84a57fd2e6333de040999ad81cb6497e10bbf428579955fec06c5db325"
redis = "redis:8-alpine@sha256:7c001f908c1ff6b7cb87fabf75dce17abea4de0f4a4a1e26d94a43a7c2a4ddb2"
tool = Path(__file__).resolve().parents[1] / "tools/Certael.FailoverCheck"
run_id = uuid4().hex
network = "certael-" + run_id
password = secrets.token_hex(24)
env = dict(os.environ, POSTGRES_PASSWORD=password, PGPASSWORD=password, REDISCLI_AUTH=password,
           DRILL_PASSWORD=password)
containers = []


def docker(*args, check=True):
    proc = subprocess.run(["docker", *args], text=True, capture_output=True, env=env, timeout=180)
    if check and proc.returncode:
        raise RuntimeError(proc.stderr.strip().replace(password, "[redacted]"))
    return proc.stdout.strip()


def start(alias, port, *args):
    ident = docker("run", "-d", "--network", network, "--network-alias", alias, "-p",
                   f"127.0.0.1::{port}", *args)
    containers.append(ident)
    return ident


def port(ident, number):
    endpoint = docker("port", ident, str(number))
    if not endpoint.startswith("127.0.0.1:"):
        raise RuntimeError("Unexpected container binding")
    return endpoint.split(":")[1]


def wait(label, probe):
    for _ in range(100):
        if probe():
            return
        time.sleep(0.4)
    raise TimeoutError(label)


def sql(ident, query, check=True):
    return docker("exec", ident, "psql", "-U", "postgres", "-XAtqc", query, check=check)


def cache(ident, *args, check=True):
    return docker("exec", ident, "redis-cli", "--raw", *args, check=check)


def check(stage, db, seq):
    subprocess.run(["dotnet", tool / "bin/Release/net10.0/Certael.FailoverCheck.dll",
                    stage, run_id, port(db, 5432), port(seq, 6379)], env=env, timeout=100, check=True)


def drill():
    primary = start("db", 5432, "-e", "POSTGRES_PASSWORD", pg)
    wait("PostgreSQL startup", lambda: docker("exec", primary, "pg_isready", "-h", "127.0.0.1",
         "-U", "postgres", check=False).endswith("accepting connections"))
    docker("exec", primary, "sh", "-ec", """echo 'host replication postgres all scram-sha-256' >> "$PGDATA/pg_hba.conf" """)
    sql(primary, "select pg_reload_conf()")
    standby = start("mirror", 5432, "-e", "PGPASSWORD", "--user", "postgres", pg, "sh", "-ec",
                    'chmod 700 "$PGDATA" && pg_basebackup -h db -U postgres -D "$PGDATA" -X stream -R && exec postgres')
    wait("PostgreSQL streaming", lambda: sql(primary, "select state from pg_stat_replication") == "streaming")
    sql(primary, "ALTER SYSTEM SET synchronous_standby_names='*'")
    sql(primary, "ALTER SYSTEM SET synchronous_commit='remote_apply'")
    sql(primary, "select pg_reload_conf()")
    wait("synchronous standby", lambda: sql(primary, "select sync_state from pg_stat_replication") == "sync")
    args = ["--user", "redis", "-e", "REDISCLI_AUTH", redis, "sh", "-ec"]
    command = 'exec redis-server --requirepass "$REDISCLI_AUTH" --repl-diskless-sync-delay 0'
    first = start("cache", 6379, *args, command)
    second = start("copy", 6379, *args, command + ' --replicaof cache 6379 --masterauth "$REDISCLI_AUTH"')
    wait("Redis sync", lambda: "master_link_status:up" in cache(second, "info", "replication", check=False))
    check("before", primary, first)
    # Fence both disposable writers before either replica accepts writes.
    docker("kill", primary, first)
    sql(standby, "select pg_promote(true, 30)")
    if sql(standby, "select pg_is_in_recovery()") != "f":
        raise RuntimeError("PostgreSQL promotion failed")
    if cache(second, "replicaof", "no", "one") != "OK":
        raise RuntimeError("Redis promotion failed")
    check("after", standby, second)


if __name__ == "__main__":
    subprocess.run(["dotnet", "build", tool, "-c", "Release", "--warnaserror"], check=True)
    docker("network", "create", network)
    try:
        drill()
    finally:
        if containers:
            docker("rm", "-fv", *containers, check=False)
        docker("network", "rm", network)
