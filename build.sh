#!/bin/sh
# Linux or WSL: dotnet-sdk-10.0 and gcc-mingw-w64. Result: out/win-x64/Sensor-Plus.exe
set -e
cd "$(dirname "$0")"
for pair in "x86_64 x64" "i686 x86"; do
    set -- $pair
    mkdir -p "out/plugin/$2"
    "$1-w64-mingw32-windres" src/plugin/SensorPlus.rc -O coff -o "out/plugin/$2/version.o"
    "$1-w64-mingw32-gcc" -O2 -Wall -Wextra -shared -static -s -o "out/plugin/$2/SensorPlus.dll" src/plugin/SensorPlus.c "out/plugin/$2/version.o"
    rm "out/plugin/$2/version.o"
done
dotnet run --project tests/SensorPlus.Tests
dotnet publish src/SensorPlus/SensorPlus.csproj -c Release -r win-x64 -o out/win-x64
