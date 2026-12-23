#!/bin/sh
# Called by build.sh after the program is ready. Needs wixl (Debian/Ubuntu package "wixl"). Result: out/Sensor-Plus-VERSION.msi
set -e
cd "$(dirname "$0")/../.."
version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Directory.Build.props)
mkdir -p out/installer
{
    printf '{\\rtf1\\ansi\\deff0{\\fonttbl{\\f0 Segoe UI;}}\\f0\\fs18 '
    sed -e 's/[\\{}]/\\&/g' -e 's/$/\\par/' LICENSE
    printf '}'
} > out/installer/License.rtf
{
    echo '<Include xmlns="http://schemas.microsoft.com/wix/2006/wi"><Component Id="LicenseTexts" Guid="B9A0F5C2-0E7B-4F0A-8E0C-2D4C5B0C8F11">'
    n=0
    for f in licenses/*; do
        n=$((n + 1))
        echo "<File Id=\"LicenseText$n\" Source=\"../../$f\" />"
    done
    echo '</Component></Include>'
} > out/installer/licenses.wxi
# the dialogs of wixl, with the pictures of Sensor Plus
ui=$(ls -d /usr/share/wixl-*/ext | tail -n 1)
rm -rf out/installer/ext
cp -r "$ui" out/installer/ext
cp src/installer/banner.bmp out/installer/ext/ui/bitmaps/bannrbmp.bmp
cp src/installer/dialog.bmp out/installer/ext/ui/bitmaps/dlgbmp.bmp
cp src/installer/SensorPlus.wxs out/installer/
cd out/installer
wixl -a x64 --extdir ext --ext ui -I . -D Version="$version" -o "../Sensor-Plus-$version.msi" SensorPlus.wxs
# wixl leaves the version of the program out of the table: Windows would then keep the older file as if it were newer, and remove it
# together with the old version
msibuild "../Sensor-Plus-$version.msi" -q "UPDATE \`File\` SET \`Version\` = '$version.0', \`Language\` = '0' WHERE \`File\` = 'Exe'"
msiinfo export "../Sensor-Plus-$version.msi" File | grep -P "^Exe\t.*\t$version\.0\t0\t" > /dev/null
echo "out/Sensor-Plus-$version.msi"
