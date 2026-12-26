#!/bin/sh
# Test of sync-desktop-downloads.sh with a fake GitHub (a curl on PATH that reads local files). Needs jq, sha256sum. Run by CI.
set -eu
here=$(cd "$(dirname "$0")" && pwd)
t=$(mktemp -d)
trap 'rm -rf "$t"' EXIT
mkdir -p "$t/bin" "$t/gh" "$t/out"
cat > "$t/bin/curl" <<'EOF'
#!/bin/sh
out=""; url=""
while [ $# -gt 0 ]; do
  case "$1" in -o) out=$2; shift ;; -H|--retry) shift ;; -*) ;; *) url=$1 ;; esac
  shift
done
case "$url" in https://api.github.com/*) f="$FAKE_GH/list.json" ;; *) f="$FAKE_GH/${url#https://gh.test/}" ;; esac
if [ -n "$out" ]; then echo "$url" >> "$FAKE_GH/downloads"; cp "$f" "$out"; else cat "$f"; fi
EOF
chmod +x "$t/bin/curl"

fail() { echo "FAIL: $1" >&2; exit 1; }
release() { # version prerelease channel → one release with a feed per OS (feeds of two versions are equally long)
  mkdir -p "$t/gh/$1"
  for os in "" linux- osx-; do echo "{\"Assets\":[{\"FileName\":\"app-$1-$os$3.nupkg\"}]}" > "$t/gh/$1/releases.$os$3.json"; done
  for f in "$t/gh/$1"/*; do
    jq -n --arg n "$(basename "$f")" --arg u "https://gh.test/$1/$(basename "$f")" --arg d "sha256:$(sha256sum "$f" | cut -d' ' -f1)" \
      '{name:$n,browser_download_url:$u,digest:$d}'
  done | jq -s --arg tag "desktop-v$1" --argjson pre "$2" '{tag_name:$tag,draft:false,prerelease:$pre,published_at:"2026-01-01T00:00:00Z",body:"",assets:.}'
}
sync() { jq -s . > "$t/gh/list.json"; : > "$t/gh/downloads"; FAKE_GH="$t/gh" PATH="$t/bin:$PATH" sh "$here/sync-desktop-downloads.sh" "$t/out" > /dev/null; }
serves() { grep -q "app-$2-" "$t/out/desktop/$1" 2>/dev/null || fail "$1 should offer $2"; }

release 1.0.0-beta.1 true beta | sync
release 1.0.0-beta.2 true beta | sync
for os in "" linux- osx-; do serves "releases.${os}beta.json" 1.0.0-beta.2; serves "releases.${os}stable.json" 1.0.0-beta.2; done
[ "$(jq -r '.channels | keys | join(",")' "$t/out/desktop/releases.json")" = beta ] || fail "the web page must not announce a stable release"
release 1.0.0-beta.2 true beta | sync
[ ! -s "$t/gh/downloads" ] || fail "unchanged files were downloaded again"
{ release 1.0.0 false stable; release 1.0.0-beta.2 true beta; } | sync
for os in "" linux- osx-; do serves "releases.${os}beta.json" 1.0.0-beta.2; serves "releases.${os}stable.json" 1.0.0; done
release 1.0.1 false stable > "$t/next"
echo damaged >> "$t/gh/1.0.1/releases.stable.json"
sync < "$t/next" 2> /dev/null
serves releases.stable.json 1.0.0
echo "sync-desktop-downloads: OK"
