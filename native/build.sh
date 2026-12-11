#!/usr/bin/env bash
# Builds OnirismVRNative.dll (x64 Windows PE) with MinGW-w64; the csproj copies it next to the managed plugin.
set -eu
cd "$(dirname "$0")"
mkdir -p obj
x86_64-w64-mingw32-gcc -O2 -c OnirismVRNative.c -o obj/native.o
x86_64-w64-mingw32-gcc -O2 -c interop_probe.c -o obj/probe.o
x86_64-w64-mingw32-g++ -O2 -std=c++17 -c fsr_bridge.cpp -o obj/fsr.o
x86_64-w64-mingw32-g++ -shared -static-libgcc -static-libstdc++ -o x86_64/OnirismVRNative.dll obj/native.o obj/probe.o obj/fsr.o \
  -Wl,--subsystem,windows -luser32 -lkernel32 -ldxgi -luuid -Wl,-Bstatic -lwinpthread
echo built x86_64/OnirismVRNative.dll
