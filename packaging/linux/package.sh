#!/bin/bash
# Builds the Linux folder: Cubicolor (NativeAOT, x64) with the assets beside it. The name is the Java version's, so the
# launch option in Steamworks fits both. NativeAOT links with clang and needs zlib's headers
# (sudo apt install clang zlib1g-dev); the shaders need glslc (sudo apt install glslc).
#
#   packaging/linux/package.sh [output-dir]      (default: artifacts/linux)
#
# The Steam library comes from the Steamworks SDK in packaging/steam/sdk (not in the repository), or from where STEAM_SDK says;
# without one the game runs without Steam.
#
# The executable needs the glibc of the machine it was built on, or newer; 2.34 is the floor
# (Ubuntu 22.04, Debian 12, SteamOS 3 and newer), so a build that needs more fails here.
set -euo pipefail

root="$(cd "$(dirname "$0")/../.." && pwd)"
out="${1:-$root/artifacts/linux}"
work="$out/build"
game="$out/Cubicolor"

sdk="${STEAM_SDK:-$root/packaging/steam/sdk}"
library="$sdk/redistributable_bin/linux64/libsteam_api.so"
if [ ! -f "$library" ]; then
    if [ -n "${STEAM_SDK:-}" ]; then echo "No $library" >&2; exit 1; fi
    echo "No Steamworks SDK in packaging/steam/sdk: packaging without Steam" >&2
    library=""
fi

rm -rf "$work" "$game"
dotnet publish "$root/src/Cubicolor" -c Release -r linux-x64 -p:PublishAot=true -o "$work"

mkdir -p "$game"
cp "$work/Cubicolor" "$game/Cubicolor"
cp -R "$work/assets" "$game/assets"
if [ -n "$library" ]; then
    cp "$library" "$game/"
    "$game/Cubicolor" --check-steam
fi

floor=2.34
glibc=$(objdump -T "$game/Cubicolor" | grep -o 'GLIBC_[0-9.]*' | sort -uV | tail -1 | cut -d_ -f2)
echo "Needs glibc $glibc or newer"
if [ "$(printf '%s\n%s\n' "$floor" "$glibc" | sort -V | tail -1)" != "$floor" ]; then
    echo "glibc $glibc is newer than the floor, $floor: build on an older system" >&2
    exit 1
fi
ls -la "$game"
echo "Built $game"
