#!/bin/sh
# Linux用のビルド。 bin/linux/WatchApp.exe (Monoで動く) と、配布用の dist/watchapp_x.y.z_all.deb を作る
# 必要なもの: Ubuntu 24.04 などで  sudo apt install mono-mcs libmono-system-windows-forms4.0-cil libmono-system-web-extensions4.0-cil dpkg-dev
set -e
cd "$(dirname "$0")"
mkdir -p bin/linux dist
google=
if [ -n "$GOOGLE_CLIENT_ID" ]; then
  printf '%s\n%s\n' "$GOOGLE_CLIENT_ID" "$GOOGLE_CLIENT_SECRET" > bin/google.txt
  google=-resource:bin/google.txt,google.txt
fi
refs="-r:System.Core.dll -r:System.Drawing.dll -r:System.Windows.Forms.dll -r:System.Xml.dll -r:System.Web.Extensions.dll -r:System.Security.dll"
mcs -nologo -langversion:5 -optimize -target:winexe -out:bin/linux/WatchApp.exe -resource:installer/linux/watchapp.ico,app.ico $refs $google src/*.cs
mcs -nologo -langversion:5 -main:Tests -out:bin/linux/Tests.exe -resource:installer/linux/watchapp.ico,app.ico $refs tests/*.cs src/*.cs
version=$(sed -n 's/.*AssemblyFileVersion("\([0-9]*\.[0-9]*\.[0-9]*\).*/\1/p' src/Core.cs)

root=bin/linux/deb
rm -rf "$root"
mkdir -p "$root/DEBIAN" "$root/usr/lib/watchapp" "$root/usr/bin" "$root/usr/share/applications" "$root/usr/share/icons/hicolor/256x256/apps" "$root/usr/share/doc/watchapp"
cp bin/linux/WatchApp.exe docs/WatchApp-manual.pdf "$root/usr/lib/watchapp/"
echo "$version" > "$root/usr/lib/watchapp/version"
cp installer/linux/watchapp "$root/usr/bin/watchapp"
cp installer/linux/watchapp.desktop "$root/usr/share/applications/"
cp installer/linux/watchapp.png "$root/usr/share/icons/hicolor/256x256/apps/"
cp installer/linux/copyright "$root/usr/share/doc/watchapp/"
sed "s/@VERSION@/$version/" installer/linux/control > "$root/DEBIAN/control"
find "$root" -type d -exec chmod 755 {} +
find "$root" -type f -exec chmod 644 {} +
chmod 755 "$root/usr/bin/watchapp"
dpkg-deb --root-owner-group -Zxz -b "$root" "dist/watchapp_${version}_all.deb"
