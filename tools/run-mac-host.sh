#!/bin/bash
# Builds the Swift reference host used by the interoperability tests and prints its path.
# It only reads Mac NOVA's sources; nothing in MyPet-Apple is changed.
set -euo pipefail
cd "$(dirname "$0")"
APPLE="${APPLE:-../../MyPet-Apple}"
[[ -d "$APPLE/Mac" ]] || { echo "Clone MyPet-Apple next to this repository, or set APPLE=/path/to/it" >&2; exit 1; }
mkdir -p build
sources=()
for file in "$APPLE"/Mac/Sources/*.swift; do
    [[ "$file" == */App.swift ]] || sources+=("$file")
done
# Mac NOVA's chat view and other app-only code are included because MacCompanion depends on the same module.
swiftc -parse-as-library -module-cache-path "$PWD/build/module-cache" -Xlinker -weak_framework -Xlinker FoundationModels \
    -swift-version 5 "${sources[@]}" "$APPLE"/Shared/*.swift mac-host.swift -o build/mac-host
cp "$APPLE/Mac/Assets/models.json" build/models.json
echo "$PWD/build/mac-host"
