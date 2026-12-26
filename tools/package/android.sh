#!/usr/bin/env bash
# Builds the signed Android packages into dist/: .apk for direct installation, .aab for Google Play.
# Usage: tools/package/android.sh <version>
# Needs the .NET workload "android" and these environment variables:
#   ANDROID_HOME, JAVA_HOME      Android SDK and JDK 21
#   ANDROID_KEYSTORE             key file with the key "darts-master"
#   ANDROID_KEYSTORE_PASSWORD    password of the file and the key
set -euo pipefail
cd "$(dirname "$0")/../.."
version="$1"
: "${ANDROID_HOME:?}" "${JAVA_HOME:?}" "${ANDROID_KEYSTORE:?}" "${ANDROID_KEYSTORE_PASSWORD:?}"
keystore="$(realpath "$ANDROID_KEYSTORE")"
mkdir -p dist

# An earlier build would otherwise be reused, even if it was signed with a different key.
rm -rf src/DartsMaster.Android/{bin,obj}/Release

# "env:" keeps the password out of the command line and the build log.
dotnet build src/DartsMaster.Android -c Release -p:Version="$version" \
  -p:AndroidSdkDirectory="$ANDROID_HOME" -p:JavaSdkDirectory="$JAVA_HOME" \
  -p:AndroidKeyStore=true -p:AndroidSigningKeyStore="$keystore" -p:AndroidSigningKeyAlias=darts-master \
  -p:AndroidSigningKeyPass=env:ANDROID_KEYSTORE_PASSWORD -p:AndroidSigningStorePass=env:ANDROID_KEYSTORE_PASSWORD \
  -p:AndroidPackageFormats="aab%3Bapk"
for format in apk aab; do
  cp "src/DartsMaster.Android/bin/Release/net10.0-android/com.jprinz.dartsmaster-Signed.$format" "dist/darts-master-$version-android.$format"
done
