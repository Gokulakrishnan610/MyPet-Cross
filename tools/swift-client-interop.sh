#!/bin/bash
# Runs Mac Rova's RovaLink client (the iPhone's code) against the C# host.
set -euo pipefail
cd "$(dirname "$0")"
APPLE="${APPLE:-../../MyPet-Apple}"
mkdir -p build
swiftc -parse-as-library -module-cache-path "$PWD/build/module-cache" "$APPLE/Shared/RovaLink.swift" swift-client.swift -o build/swift-client
(cd ../Windows && dotnet build src/Rova.TestHost -c Release >/dev/null)
HOSTDLL="$PWD/../Windows/src/Rova.TestHost/bin/Release/net9.0/Rova.TestHost.dll"
OUT="$(mktemp)"
dotnet "$HOSTDLL" > "$OUT" &
HOST_PID=$!
trap 'kill $HOST_PID 2>/dev/null || true; rm -f "$OUT"' EXIT
for _ in $(seq 1 50); do [[ $(wc -l < "$OUT") -ge 2 ]] && break; sleep 0.2; done
PORT=$(grep '^PORT ' "$OUT" | cut -d' ' -f2)
CODE=$(grep '^CODE ' "$OUT" | cut -d' ' -f2)
./build/swift-client "$PORT" "$CODE"
