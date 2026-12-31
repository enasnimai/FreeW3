#!/bin/bash
# Bouwt miniPaint uit een vastgelegde bron, zonder alles wat internet nodig heeft of leesbaar op schijf schrijft.
# Uitkomst in ./uit; die hoort in TransparentBrowser/editor/paint, in haar geheel.
set -euo pipefail
hier=$(cd "$(dirname "$0")" && pwd); werk=$(mktemp -d); uit=$PWD/uit; commit=fd51ccd31060dc7a3e6f6bf6682b217d4079d4f0 # 5.0.1
git init -q "$werk"; git -C "$werk" fetch -q --depth 1 https://github.com/viliusle/miniPaint "$commit"; git -C "$werk" checkout -q FETCH_HEAD
[ "$(git -C "$werk" rev-parse HEAD)" = "$commit" ]
cp -r "$hier/fw3" "$werk/src/js/fw3"; rm -rf "$werk/dist"
node "$hier/aanpassen.mjs" "$werk"
cd "$werk"; npm ci --ignore-scripts --no-audit --no-fund > npm.log 2>&1 || { tail -30 npm.log; exit 1; }
npx webpack --mode production > bouw.log 2>&1 || { tail -40 bouw.log; exit 1; }
rm -rf "$uit"; mkdir -p "$uit/images" "$uit/src/js/libs/gifjs"
cp -r dist "$uit/dist"; rm -f "$uit"/dist/*.map "$uit"/dist/*.LICENSE.txt; cp -r images/icons "$uit/images/icons"; cp images/logo.svg "$uit/images/"; cp MIT-LICENSE.txt "$uit/LICENSE"
cp src/js/libs/gifjs/gif.worker.js "$uit/src/js/libs/gifjs/"
# De licenties van wat erin zit.
for p in jquery pica alertifyjs ag-psd exif-js file-saver fuzzysort gif.js.optimized @jsquash/avif semver-compare; do
  f=$(ls node_modules/$p/ | grep -iE '^(licen[cs]e|copying)' | head -1 || true); echo "=== $p $(node -p "require('./node_modules/$p/package.json').version") ($(node -p "require('./node_modules/$p/package.json').license||''"))"; [ -n "$f" ] && cat "node_modules/$p/$f"; echo; done > "$uit/THIRD-PARTY.txt"
cp "$hier"/index.html "$hier"/fw3-voor.js "$hier"/fw3-paint.js "$uit/"
du -sh "$uit"; grep -rlE 'huggingface|googleapis|pixabay' "$uit" || echo "geen adressen van online diensten"
