#!/bin/sh
# Tests an X-Ray build on this machine's hardware, in a throwaway Jellyfin container, and prints a report to paste into a
# "Hardware test" issue. Nothing is installed on the machine itself and your own Jellyfin is not touched.
#
#   tools/hardware-test.sh --gpu amd
#   tools/hardware-test.sh --gpu nvidia --zip https://github.com/.../x-ray_0.1.17.10.zip
#
# Options:
#   --gpu intel|amd|nvidia|none   which GPU to give the container (default: none)
#   --version 0.1.16              a release to test (default: the latest)
#   --zip <url or file>           a test build instead of a release
#   --jellyfin 12.4|10.11.11      the Jellyfin image tag (default: 12.4)
#   --port 18096                  where the test server listens, on this machine only
#
# Needs Docker, Python 3 and curl. For NVIDIA, also NVIDIA's container toolkit. Downloads a 3-minute public-domain film
# clip and the face models (about 290 MB) once, into ~/.cache/xray-hardware-test, and reuses them on later runs.
set -eu

gpu=none version='' zip='' jellyfin=12.4 port=18096
while [ $# -gt 0 ]; do
    case "$1" in
        --gpu) gpu=$2; shift 2 ;;
        --version) version=$2; shift 2 ;;
        --zip) zip=$2; shift 2 ;;
        --jellyfin) jellyfin=$2; shift 2 ;;
        --port) port=$2; shift 2 ;;
        -h|--help) sed -n '2,17p' "$0" | sed 's/^# \{0,1\}//'; exit 0 ;;
        *) echo "Unknown option $1 (see --help)" >&2; exit 2 ;;
    esac
done

case "$gpu" in intel|amd|nvidia|none) ;; *) echo "--gpu must be intel, amd, nvidia or none" >&2; exit 2 ;; esac
for tool in docker python3 curl; do
    command -v "$tool" >/dev/null || { echo "$tool is needed" >&2; exit 1; }
done

repo=https://github.com/jobinlawrance/jellyfin-xray
cache=${XDG_CACHE_HOME:-$HOME/.cache}/xray-hardware-test
run=$(mktemp -d)
name=xray-hardware-test-$$
image=jellyfin/jellyfin:$jellyfin
case "$jellyfin" in 10.*) build=9 ;; *) build=10 ;; esac
# shellcheck disable=SC2317 # called by the trap below
cleanup() {
    docker rm -f "$name" >/dev/null 2>&1 || true
    rm -rf "$run"
}
trap cleanup EXIT INT TERM
mkdir -p "$cache/models" "$cache/media/Night of the Living Dead (1968)" "$run/config/plugins/X-Ray" "$run/config/data/xray"

echo "== Preparing"
docker pull -q "$image" >/dev/null
clip="$cache/media/Night of the Living Dead (1968)/Night of the Living Dead (1968).mp4"
if [ ! -s "$clip" ]; then
    echo "Cutting a 3-minute clip of Night of the Living Dead (1968, public domain) from archive.org"
    docker run --rm --entrypoint /usr/lib/jellyfin-ffmpeg/ffmpeg -v "$cache/media:/out" "$image" \
        -loglevel error -y -ss 1200 -t 180 -i https://archive.org/download/night_of_the_living_dead_dvd/Night.mp4 \
        -c copy "/out/Night of the Living Dead (1968)/clip.mp4"
    mv "$cache/media/Night of the Living Dead (1968)/clip.mp4" "$clip"
fi

# The plugin: a release, checked against the catalogue's checksum, or the test build given.
if [ -n "$zip" ]; then
    case "$zip" in
        http*) curl -fsSL -o "$run/x-ray.zip" "$zip" ;;
        *) cp "$zip" "$run/x-ray.zip" ;;
    esac
else
    curl -fsSL -o "$run/manifest.json" "$repo/releases/latest/download/manifest.json"
    python3 - "$run/manifest.json" "$version" "$build" > "$run/release" <<'PY'
import json, sys
versions = json.load(open(sys.argv[1]))[0]["versions"]
wanted = [v for v in versions if v["version"].endswith("." + sys.argv[3]) and (not sys.argv[2] or v["version"].startswith(sys.argv[2] + "."))]
if not wanted:
    sys.exit(f"No release {sys.argv[2] or ''} for this Jellyfin version")
print(wanted[0]["sourceUrl"], wanted[0]["checksum"])
PY
    read -r url checksum < "$run/release"
    curl -fsSL -o "$run/x-ray.zip" "$url"
    actual=$(python3 -c "import hashlib,sys;print(hashlib.md5(open(sys.argv[1],'rb').read()).hexdigest())" "$run/x-ray.zip")
    [ "$actual" = "$checksum" ] || { echo "The download doesn't match the catalogue's checksum" >&2; exit 1; }
fi
python3 -c "import sys,zipfile;zipfile.ZipFile(sys.argv[1]).extractall(sys.argv[2])" "$run/x-ray.zip" "$run/config/plugins/X-Ray"
plugin=$(python3 -c "import json,sys;print(json.load(open(sys.argv[1]))['version'])" "$run/config/plugins/X-Ray/meta.json")
mv "$run/config/plugins/X-Ray" "$run/config/plugins/X-Ray_$plugin"
# The face models are kept between runs.
ln -s /models "$run/config/data/xray/models"

# The newest end-to-end test: only it knows --gpu, and it drives the API, which stays compatible.
curl -fsSL -o "$run/end_to_end.py" "https://raw.githubusercontent.com/jobinlawrance/jellyfin-xray/main/tests/server/end_to_end.py"

# As this user, so that everything it writes can be cleaned up afterwards.
set -- --name "$name" -d -p "127.0.0.1:$port:8096" --user "$(id -u):$(id -g)" \
    -v "$run/config:/config" -v "$cache/models:/models" -v "$cache/media:/media/movies:ro"
case "$gpu" in
    intel|amd)
        set -- "$@" --device /dev/dri
        for node in /dev/dri/renderD*; do
            [ -e "$node" ] && set -- "$@" --group-add "$(stat -c %g "$node")"
        done ;;
    nvidia) set -- "$@" --gpus all -e NVIDIA_DRIVER_CAPABILITIES=compute,video,utility ;;
esac
gpuflag=
[ "$gpu" = none ] || gpuflag=--gpu

echo "== Testing X-Ray $plugin on Jellyfin $jellyfin, GPU: $gpu"
docker run "$@" "$image" >/dev/null
started=$(date +%s)
status=0
python3 "$run/end_to_end.py" "http://127.0.0.1:$port" /media/movies $gpuflag > "$run/test.log" 2>&1 || status=$?
seconds=$(( $(date +%s) - started ))

report=$PWD/xray-hardware-report.md
{
    echo "### X-Ray hardware test"
    echo
    echo "- **Result:** $([ "$status" = 0 ] && echo passed || echo "failed (exit code $status)")"
    echo "- **X-Ray:** $plugin, Jellyfin image $image"
    echo "- **GPU option:** $gpu"
    echo "- **Machine:** $(uname -sm), $(nproc 2>/dev/null || sysctl -n hw.ncpu) cores"
    if [ "$gpu" = nvidia ] && command -v nvidia-smi >/dev/null; then
        echo "- **NVIDIA:** $(nvidia-smi --query-gpu=name,driver_version --format=csv,noheader | head -1)"
    fi
    if [ -d /sys/class/drm ]; then
        for vendor in /sys/class/drm/renderD*/device/vendor; do
            [ -f "$vendor" ] && echo "- **Render node** $(basename "$(dirname "$(dirname "$vendor")")"): vendor $(cat "$vendor")"
        done
    fi
    echo "- **Took:** $seconds s, including Jellyfin's start and the first download of the face models"
    echo
    echo "<details><summary>Test output and X-Ray's log lines</summary>"
    echo
    echo '```'
    cat "$run/test.log"
    echo
    docker logs "$name" 2>&1 | grep -E "XRay|xray-gpu|onnx|OpenVINO|CUDA|VAAPI" | grep -vE "Loaded assembly" | cut -c1-400 | tail -60
    echo '```'
    echo
    echo "</details>"
} > "$report"

tail -n 20 "$run/test.log"
echo
echo "Report written to $report: please read it through, then paste it into a Hardware test issue:"
echo "$repo/issues/new?template=hardware_test.yml"
exit "$status"
