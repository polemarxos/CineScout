#!/bin/sh
# Builds the network engine: ./build.sh windows | android | linux | emulator
# Android needs ANDROID_NDK_HOME (r27 or newer).
set -e
cd "$(dirname "$0")"
F='-trimpath -tags disable_libutp'
L='-s -w'
case "$1" in
windows)
  mkdir -p ../windows/CineScout/tools
  CGO_ENABLED=0 GOOS=windows GOARCH=amd64 go build $F -ldflags "$L -H=windowsgui" -o ../windows/CineScout/tools/cinescout-net.exe . ;;
linux)
  mkdir -p build
  CGO_ENABLED=0 go build $F -ldflags "$L" -o build/cinescout-net . ;;
android|emulator)
  B=$(ls -d "$ANDROID_NDK_HOME"/toolchains/llvm/prebuilt/*/bin | head -1)
  J=../android/app/src/main/jniLibs
  if [ "$1" = emulator ]; then
    J=../android/app/src/debug/jniLibs/x86_64; mkdir -p $J
    CGO_ENABLED=1 CC=$B/x86_64-linux-android26-clang CXX=$B/x86_64-linux-android26-clang++ GOOS=android GOARCH=amd64 go build -buildmode=pie $F -ldflags "$L -checklinkname=0 -extldflags '-static-libstdc++'" -o $J/libcinescoutnet.so .
    exit
  fi
  mkdir -p $J/arm64-v8a $J/armeabi-v7a
  # Named like a library, because Android only lets an app run programs that were installed as one.
  # -checklinkname=0 is what the anet library (network list on new Android) asks for.
  L="$L -checklinkname=0 -extldflags '-static-libstdc++ -Wl,-z,max-page-size=16384'"
  CGO_ENABLED=1 CC=$B/aarch64-linux-android26-clang CXX=$B/aarch64-linux-android26-clang++ GOOS=android GOARCH=arm64 go build -buildmode=pie $F -ldflags "$L" -o $J/arm64-v8a/libcinescoutnet.so .
  CGO_ENABLED=1 CC=$B/armv7a-linux-androideabi26-clang CXX=$B/armv7a-linux-androideabi26-clang++ GOOS=android GOARCH=arm GOARM=7 go build -buildmode=pie $F -ldflags "$L" -o $J/armeabi-v7a/libcinescoutnet.so . ;;
*) echo "windows, android or linux"; exit 1 ;;
esac
