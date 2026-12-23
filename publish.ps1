# Builds the download for a release: artifacts\SimpleMALClient-v<version>-win-x64.zip, which runs without installing
# anything. The version comes from <Version> in SimpleMALClient.csproj. Run it with: pwsh publish.ps1
$ErrorActionPreference = 'Stop'

$project = "$PSScriptRoot/src/SimpleMALClient/SimpleMALClient.csproj"
$version = ([xml](Get-Content $project -Raw)).SelectSingleNode('//Version').InnerText
$out = "$PSScriptRoot/artifacts"
$name = "SimpleMALClient-v$version-win-x64"
$folder = "$out/$name"
$zip = "$folder.zip"
if (Test-Path $folder) { Remove-Item $folder -Recurse }
if (Test-Path $zip) { Remove-Item $zip }

# Start fresh: files left from an ordinary build would ignore the options below.
dotnet clean $project -c Release -v quiet

# ReadyToRun compiles the app ahead of time: it opens in about half the time, for a 12 MB bigger zip.
# PathMap keeps this PC's folder names (and so your Windows user name) out of the download. %2C is a comma.
# Source Link would write the folder name into the debug files again, so it is off.
dotnet publish $project -c Release --self-contained -o $folder -p:PublishReadyToRun=true -p:EnableSourceLink=false "-p:PathMap=$PSScriptRoot=SimpleMALClient%2C$HOME=~"
if ($LASTEXITCODE) { throw 'The build failed.' }

# Your own Client ID, if you have one there, stays on this PC. The download uses the built-in one.
Remove-Item "$folder/ClientId.txt" -ErrorAction Ignore
Copy-Item "$PSScriptRoot/LICENSE" "$folder/LICENSE.txt"

# The zip contains the folder itself, so unzipping doesn't scatter hundreds of files.
Compress-Archive $folder $zip
"{0} ({1:N0} MB)" -f $zip, ((Get-Item $zip).Length / 1MB)
