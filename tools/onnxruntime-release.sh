#!/bin/sh
# Attaches the ONNX Runtime libraries that X-Ray downloads on first use (OnnxRuntimeStore) to the pre-release
# onnxruntime-<version>: ARM Linux and Macs from Microsoft's NuGet package, Windows from our own build without telemetry
# (the pre-release onnxruntime-win-<version>, made by onnxruntime-windows.yml). Each file is checked against the
# checksum the plugin expects, then compressed. Run once per ONNX Runtime upgrade, after updating the checksums in
# src/XRay.Core/Faces/OnnxRuntimeStore.cs and onnxruntime-windows.sha256.
# Usage: tools/onnxruntime-release.sh
set -eu
cd "$(dirname "$0")/.."
version=$(sed -n 's:.*Include="Microsoft.ML.OnnxRuntime" Version="\([^"]*\)".*:\1:p' src/XRay.Core/XRay.Core.csproj)
store=src/XRay.Core/Faces/OnnxRuntimeStore.cs
grep -q "Version = \"$version\"" "$store" || { echo "OnnxRuntimeStore.Version is not $version" >&2; exit 1; }
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

nupkg="$HOME/.nuget/packages/microsoft.ml.onnxruntime/$version"
if [ ! -d "$nupkg/runtimes" ]; then
    nupkg="$work/nuget"
    mkdir -p "$nupkg"
    curl -fsSL --retry 3 -o "$work/ort.nupkg" \
        "https://api.nuget.org/v3-flatcontainer/microsoft.ml.onnxruntime/$version/microsoft.ml.onnxruntime.$version.nupkg"
    unzip -q "$work/ort.nupkg" 'runtimes/linux-arm64/native/*' 'runtimes/osx-arm64/native/*' -d "$nupkg"
fi
# The copy package.sh used to keep, if it is still here; checked below either way.
windows="obj/onnxruntime-win-x64-$version"
if [ ! -f "$windows/onnxruntime.dll" ]; then
    windows="$work/win-x64"
    mkdir -p "$windows"
    gh release download "onnxruntime-win-$version" --dir "$windows" \
        --pattern onnxruntime.dll --pattern onnxruntime_providers_shared.dll
fi

mkdir -p "$work/out"
add() { # <system> <file>
    hash=$(sha256sum "$2" | cut -d' ' -f1)
    grep -q "\"$(basename "$2")\", \"$hash\"" "$store" || { echo "$1/$(basename "$2") does not match $store" >&2; exit 1; }
    gzip -9 -c "$2" > "$work/out/$1-$(basename "$2").gz"
}
add linux-arm64 "$nupkg/runtimes/linux-arm64/native/libonnxruntime.so"
add linux-arm64 "$nupkg/runtimes/linux-arm64/native/libonnxruntime_providers_shared.so"
add osx-arm64 "$nupkg/runtimes/osx-arm64/native/libonnxruntime.dylib"
add win-x64 "$windows/onnxruntime.dll"
add win-x64 "$windows/onnxruntime_providers_shared.dll"
ls -l "$work/out"

# Never the latest release: the plugin catalog reads the latest one.
if ! gh release view "onnxruntime-$version" >/dev/null 2>&1; then
    gh release create "onnxruntime-$version" --prerelease --latest=false --target main \
        --title "ONNX Runtime $version libraries (downloaded by X-Ray)" \
        --notes "Downloaded by X-Ray on first use on ARM Linux, Macs with Apple silicon and Windows. Not a plugin release. ARM Linux and macOS: Microsoft's NuGet package Microsoft.ML.OnnxRuntime $version. Windows: our build without telemetry, from onnxruntime-win-$version. Checksums of the unpacked files are in src/XRay.Core/Faces/OnnxRuntimeStore.cs."
fi
gh release upload "onnxruntime-$version" "$work"/out/*.gz --clobber
