#!/usr/bin/env bash
# Builds the signed Android package into dist/.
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

# "env:" keeps the password out of the command line and the build log.
dotnet publish src/DartsMaster.Android -c Release -p:Version="$version" \
  -p:AndroidSdkDirectory="$ANDROID_HOME" -p:JavaSdkDirectory="$JAVA_HOME" \
  -p:AndroidKeyStore=true -p:AndroidSigningKeyStore="$keystore" -p:AndroidSigningKeyAlias=darts-master \
  -p:AndroidSigningKeyPass=env:ANDROID_KEYSTORE_PASSWORD -p:AndroidSigningStorePass=env:ANDROID_KEYSTORE_PASSWORD \
  -o publish/android
cp publish/android/io.github.prinz7.dartsmaster-Signed.apk "dist/darts-master-$version-android.apk"
