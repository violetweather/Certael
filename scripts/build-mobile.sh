#!/usr/bin/env bash
# Build the Certael native runtime for Android and iOS.
#
#   scripts/build-mobile.sh android   # needs ANDROID_NDK_ROOT and cargo-ndk
#   scripts/build-mobile.sh ios       # needs macOS with Xcode
#
# Output goes to target/mobile/<family>. The Certael Agent does not exist on
# mobile; protection on these platforms is entirely server-side.
set -euo pipefail

family="${1:?Usage: build-mobile.sh android|ios}"
root="$(cd "$(dirname "$0")/.." && pwd)"
out="$root/target/mobile/$family"
mkdir -p "$out"
cd "$root"

case "$family" in
  android)
    : "${ANDROID_NDK_ROOT:?Set ANDROID_NDK_ROOT to an Android NDK (r26 or newer)}"
    command -v cargo-ndk >/dev/null || { echo "Install cargo-ndk: cargo install cargo-ndk --locked" >&2; exit 2; }
    rustup target add aarch64-linux-android armv7-linux-androideabi x86_64-linux-android
    cargo ndk --platform 24 -t arm64-v8a -t armeabi-v7a -t x86_64 -o "$out/jniLibs" \
      build --locked --release -p certael-c-api
    for pair in arm64-v8a:aarch64-linux-android armeabi-v7a:armv7-linux-androideabi x86_64:x86_64-linux-android; do
      abi="${pair%%:*}"; triple="${pair##*:}"
      cp "target/$triple/release/libcertael_c_api.a" "$out/jniLibs/$abi/"
    done
    ;;
  ios)
    [[ "$(uname -s)" == "Darwin" ]] || { echo "iOS builds need macOS with Xcode." >&2; exit 2; }
    rustup target add aarch64-apple-ios aarch64-apple-ios-sim x86_64-apple-ios
    for triple in aarch64-apple-ios aarch64-apple-ios-sim x86_64-apple-ios; do
      cargo build --locked --release -p certael-c-api --target "$triple"
    done
    mkdir -p "$out/ios" "$out/ios-simulator" "$out/headers"
    cp target/aarch64-apple-ios/release/libcertael_c_api.a "$out/ios/"
    lipo -create target/aarch64-apple-ios-sim/release/libcertael_c_api.a \
      target/x86_64-apple-ios/release/libcertael_c_api.a -output "$out/ios-simulator/libcertael_c_api.a"
    cp runtime/certael-c-api/include/certael.h "$out/headers/"
    rm -rf "$out/CertaelCApi.xcframework"
    xcodebuild -create-xcframework \
      -library "$out/ios/libcertael_c_api.a" -headers "$out/headers" \
      -library "$out/ios-simulator/libcertael_c_api.a" -headers "$out/headers" \
      -output "$out/CertaelCApi.xcframework"
    ;;
  *)
    echo "Unknown family: $family (use android or ios)" >&2
    exit 2
    ;;
esac
echo "Built Certael native runtime for $family in $out"
