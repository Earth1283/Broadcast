#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
out=$(mktemp -d)
trap 'rm -rf "$out"' EXIT
export AVALONIA_TELEMETRY_OPTOUT=1
dotnet publish apps/classroom/Broadcast.Classroom -p:RelayBuild=true -c Release -r win-x64 --self-contained true -o "$out"
dotnet publish apps/classroom/Broadcast.Schedule -c Release -r win-x64 --self-contained true -o "$out/Schedule" \
  -p:PublishSingleFile=true -p:PublishReadyToRun=true -p:PublishReadyToRunComposite=false
python3 scripts/package-schedule.py "$out"
