#!/bin/sh
# Costruisce liblumen-raw.so per provare LUMEN su Linux: costruisci.sh <cartella di LibRaw> <cartella di uscita>
set -e
qui=$(cd "$(dirname "$0")" && pwd); tmp=$(mktemp -d)
find "$1/src" -name '*.cpp' ! -name '*_ph.cpp' > "$tmp/elenco"
xargs -P "$(nproc)" -I{} sh -c 'g++ -O2 -w -fPIC -fvisibility=hidden -DUSE_X3FTOOLS -I"$1" -c "$2" -o "$3/$(echo "$2" | md5sum | cut -c1-12).o"' _ "$1" {} "$tmp" < "$tmp/elenco"
mkdir -p "$2"
g++ -O2 -w -fPIC -shared -fvisibility=hidden -I"$1" "$qui/lumen_raw.cpp" "$tmp"/*.o -lm -o "$2/liblumen-raw.so"
rm -r "$tmp"
