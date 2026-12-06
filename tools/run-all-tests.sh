#!/bin/bash
# Runs every test, including the cross-implementation checks against Mac Rova's real code.
set -euo pipefail
cd "$(dirname "$0")/.."
export JAVA_HOME="${JAVA_HOME:-/opt/homebrew/opt/openjdk@17/libexec/openjdk.jdk/Contents/Home}"
export ANDROID_HOME="${ANDROID_HOME:-$HOME/Library/Android/sdk}"
MAC_HOST="$(./tools/run-mac-host.sh | tail -1)"
(cd Windows && dotnet build src/Rova.TestHost -c Release >/dev/null)
WIN_HOST="$PWD/Windows/src/Rova.TestHost/bin/Release/net9.0/Rova.TestHost.dll"
echo "== C# (golden, loopback, Ollama, C# client vs Swift host)"
(cd Windows && ROVA_MAC_HOST="$MAC_HOST" ROVA_MODELS_DIR="$HOME/Library/Application Support/Rova/runtime/models" dotnet test tests/Rova.Core.Tests 2>&1 | grep -E "Passed!|Failed")
echo "== Kotlin (golden, Kotlin client vs Swift host, Kotlin client vs C# host)"
(cd Android && ROVA_MAC_HOST="$MAC_HOST" ROVA_WIN_HOST="$WIN_HOST" ./gradlew :core:test --no-daemon 2>&1 | grep -E "BUILD|FAILED")
echo "== Swift client (the iPhone's code) vs C# host"
./tools/swift-client-interop.sh
