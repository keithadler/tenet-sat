export LIBRARY_PATH=/opt/homebrew/lib NUGET_PACKAGES="$PWD/packages"
set -e
cd "$1"
for f in src/*/*.csproj; do grep -q net11 "$f" || sed -i '' 's/net10.0/net11.0/' "$f"; done
dotnet publish src/TenetSat -c Release -r osx-arm64 -p:PublishAot=true -p:OptimizationPreference=Speed -p:NuGetAudit=false --disable-build-servers -m:1 -o out
