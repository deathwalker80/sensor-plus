#!/bin/sh
# Linux or WSL: dotnet-sdk-10.0, gcc-mingw-w64, wixl and zip. Results: out/Sensor-Plus-VERSION.msi and .zip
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
rm -rf out/win-x64 out/portable
dotnet publish src/SensorPlus/SensorPlus.csproj -c Release -r win-x64 -o out/win-x64
dotnet publish src/SensorPlus/SensorPlus.csproj -c Release -r win-x64 -o out/portable -p:Portable=true
src/installer/build.sh
version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Directory.Build.props)
rm -rf "out/Sensor-Plus-$version" "out/Sensor-Plus-$version.zip"
mkdir "out/Sensor-Plus-$version"
cp -r LICENSE README.md THIRD-PARTY-NOTICES.md licenses out/portable/Sensor-Plus.exe "out/Sensor-Plus-$version/"
(cd out && zip -qr "Sensor-Plus-$version.zip" "Sensor-Plus-$version")
