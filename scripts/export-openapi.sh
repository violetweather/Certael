#!/usr/bin/env bash
# Export the Core API OpenAPI document to docs/openapi/certael-api.v1.json.
# Starts the API in Development (in-memory stores), downloads the document, stops it.
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
port="${CERTAEL_OPENAPI_PORT:-5199}"
output="$root/docs/openapi/certael-api.v1.json"
mkdir -p "$(dirname "$output")"

ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS="http://127.0.0.1:$port" \
  dotnet run --project "$root/backend/Certael.Api/Certael.Api.csproj" --no-launch-profile &
api=$!
trap 'kill "$api" 2>/dev/null || true' EXIT

for _ in $(seq 1 60); do
  if curl --silent --fail "http://127.0.0.1:$port/livez" > /dev/null; then break; fi
  sleep 1
done

curl --silent --fail "http://127.0.0.1:$port/openapi/v1.json" > "$output.tmp"
mv "$output.tmp" "$output"
echo "Wrote $output"
