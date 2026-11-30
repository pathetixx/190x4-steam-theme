#!/usr/bin/env bash
# 190x4 Bloodmoon update mirror: copies the GitHub update channel (release bloodmoon-latest)
# to direct.190x4.pw/updates/bloodmoon/, so installed copies can update without reaching GitHub.
# Runs from a systemd timer every 5 minutes. The app checks SHA-256 and the ECDSA signature
# of the exe itself; the server only serves files, so latest.json keeps the original signature.
set -euo pipefail
FEED=https://github.com/pathetixx/190x4-steam-theme/releases/download/bloodmoon-latest/latest.json
ROOT=/var/www/html/updates/bloodmoon
BASE=https://direct.190x4.pw/updates/bloodmoon
NAME=190x4-Bloodmoon-Setup.exe

tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
curl -fsSL --max-time 60 --retry 2 -o "$tmp/upstream.json" "$FEED"
version=$(jq -er .version "$tmp/upstream.json")
# The version becomes a directory name: accept plain dotted numbers only.
[[ $version =~ ^[0-9]+(\.[0-9]+){1,3}$ ]] || { echo "bad version: $version"; exit 1; }
current=$(jq -r .version "$ROOT/latest.json" 2>/dev/null || true)
[ "$current" = "$version" ] && exit 0

url=$(jq -er .url "$tmp/upstream.json")
sha=$(jq -er .sha256 "$tmp/upstream.json")
curl -fsSL --max-time 600 --retry 2 -o "$tmp/$NAME" "$url"
[ "$(sha256sum "$tmp/$NAME" | cut -d' ' -f1)" = "${sha,,}" ] || { echo "sha256 mismatch for $version"; exit 1; }

mkdir -p "$ROOT/$version"
install -m 644 "$tmp/$NAME" "$ROOT/$version/$NAME"
jq --arg url "$BASE/$version/$NAME" '.url = $url' "$tmp/upstream.json" > "$tmp/latest.json"
# Atomic swap: a client must never read a half-written latest.json.
install -m 644 "$tmp/latest.json" "$ROOT/.latest.json.new" && mv -f "$ROOT/.latest.json.new" "$ROOT/latest.json"
# Stable link to the newest installer for sharing: .../bloodmoon/190x4-Bloodmoon-Setup.exe
ln -sfn "$version/$NAME" "$ROOT/$NAME"
echo "published $version"
