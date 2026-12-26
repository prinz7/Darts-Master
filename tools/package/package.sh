#!/usr/bin/env bash
# Builds the release packages of the app and the server into dist/.
# Usage: tools/package/package.sh <version> <linux-x64|win-x64>
set -euo pipefail
cd "$(dirname "$0")/../.."
version="$1"
rid="$2"
mkdir -p dist

for item in Desktop:darts-master Server.Host:darts-master-dedicated-server; do
  program="${item##*:}"
  name="$program-$version-$rid"
  folder="publish/$name"
  rm -rf "$folder"

  # One compressed program file with only the needed parts of .NET, see src/Package.targets.
  dotnet publish "src/DartsMaster.${item%%:*}" -c Release -r "$rid" -p:ReleasePackage=true -p:Version="$version" -o "$folder"
  rm -f "$folder"/*.pdb

  # Text files get the line endings of the target system.
  if [ "$rid" = win-x64 ]; then ending=$'\r'; else ending=""; fi
  sed "s/\$/$ending/" "tools/package/$program-$rid.txt" > "$folder/README.txt"
  mkdir -p "$folder/licenses"
  sed "s/\$/$ending/" LICENSE > "$folder/licenses/Darts-Master-MIT.txt"

  # Nothing else may slip in unnoticed.
  unexpected="$(ls "$folder" | grep -vxE "$program(\.exe)?|README\.txt|licenses" || true)"
  if [ -n "$unexpected" ]; then
    echo "Unexpected files in $folder: $unexpected" >&2
    exit 1
  fi

  # The server can be tried out without a display: it creates a database, opens its port and stops again.
  if [ "$program" = darts-master-dedicated-server ] && [ "$rid" = "$(dotnet msbuild -getProperty:NETCoreSdkPortableRuntimeIdentifier src/DartsMaster.Domain)" ]; then
    data="publish/check-$rid"
    rm -rf "$data"
    echo quit | "$folder/$program" --data-dir "$data" --port 47999 --pair
    test -s "$data/darts.db"
    rm -rf "$data"
  fi

  if [ "$rid" = win-x64 ]; then
    rm -f "dist/$name.zip"
    (cd publish && 7z a "../dist/$name.zip" "$name")
  else
    tar -czf "dist/$name.tar.gz" -C publish "$name"
  fi
done
