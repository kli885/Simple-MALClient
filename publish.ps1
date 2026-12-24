# Builds the files for a release into artifacts\v<version>:
#   SimpleMALClient-Setup.exe      the installer (its window is made by installer.iss)
#   SimpleMALClient-Portable.zip   a folder that runs from anywhere, such as a USB drive
#   ...-full.nupkg and *.json      what both of them download to update themselves; keep their names
# All of them go on the GitHub release, whose tag must be v<version>.
# The version comes from <Version> in SimpleMALClient.csproj. Run it with: pwsh publish.ps1
$ErrorActionPreference = 'Stop'

$project = "$PSScriptRoot/src/SimpleMALClient/SimpleMALClient.csproj"
$version = ([xml](Get-Content $project -Raw)).SelectSingleNode('//Version').InnerText
$release = "$PSScriptRoot/artifacts/v$version"
$build = "$PSScriptRoot/artifacts/build"
if (Test-Path $build) { Remove-Item $build -Recurse }
# Only the files, because an unzipped portable app in there has someone's sign-in and settings in it.
if (Test-Path $release) { Get-ChildItem $release -File | Remove-Item }

# Start fresh: files left from an ordinary build would ignore the options below.
dotnet clean $project -c Release -v quiet

# ReadyToRun compiles the app ahead of time: it opens in about half the time, for a slightly bigger download.
# PathMap keeps this PC's folder names (and so your Windows user name) out of the download. %2C is a comma.
# Source Link and the trimmer's debug info would write the folder name into the files again, so both are off.
dotnet publish $project -c Release --self-contained -o $build -p:PublishReadyToRun=true -p:EnableSourceLink=false -p:TrimmerRemoveSymbols=true "-p:PathMap=$PSScriptRoot=SimpleMALClient%2C$HOME=~"
if ($LASTEXITCODE) { throw 'The build failed.' }
Copy-Item "$PSScriptRoot/LICENSE" "$build/LICENSE.txt"
# The app is only in English, so leave out the folders with WinUI's own texts in 85 other languages.
Get-ChildItem $build -Directory | Where-Object { $_.Name -ne 'en-us' -and (Test-Path "$_/Microsoft.ui.xaml.dll.mui") } |
    Remove-Item -Recurse

Push-Location $PSScriptRoot # where .config/dotnet-tools.json is
try {
    dotnet tool restore
    # Never change packId: existing copies couldn't update. It's also in installer.iss.
    dotnet vpk pack --packId SimpleMALClientApp --packVersion $version --packDir $build --mainExe SimpleMALClient.exe `
        --packTitle 'Simple MALClient' --packAuthors kli885 --icon "$PSScriptRoot/src/SimpleMALClient/Assets/AppIcon.ico" `
        --runtime win-x64 --shortcuts StartMenuRoot --outputDir $release
    if ($LASTEXITCODE) { throw 'Making the installer failed.' }
}
finally { Pop-Location }

# Velopack's installer doesn't ask where to install, so put it inside one that does.
$velopackSetup = "$release/SimpleMALClientApp-win-Setup.exe"
# The window can only show .png or .bmp files, so take the larger sizes out of the icon, where they're stored as .png.
$icon = [IO.File]::ReadAllBytes("$PSScriptRoot/src/SimpleMALClient/Assets/AppIcon.ico")
for ($entry = 6; $entry -lt 6 + 16 * [BitConverter]::ToUInt16($icon, 4); $entry += 16) {
    $size = $icon[$entry] ? $icon[$entry] : 256 # 256 doesn't fit in a byte, so it's stored as 0
    $length, $start = [BitConverter]::ToInt32($icon, $entry + 8), [BitConverter]::ToInt32($icon, $entry + 12)
    if ($size -ge 64) { [IO.File]::WriteAllBytes("$build/icon-$size.png", $icon[$start..($start + $length - 1)]) }
}
$innoVersion = ([xml](Get-Content $project -Raw)).SelectSingleNode('//PackageDownload[@Include="Tools.InnoSetup"]').Version.Trim('[', ']')
$packages = dotnet msbuild $project -getProperty:NuGetPackageRoot
& "$packages/tools.innosetup/$innoVersion/tools/ISCC.exe" /Q "/DAppVersion=$version" "/DVelopackSetup=$velopackSetup" "/DIconImages=$build" "/O$release" "$PSScriptRoot/installer.iss"
if ($LASTEXITCODE) { throw 'Making the setup window failed.' }
Remove-Item $velopackSetup

Rename-Item "$release/SimpleMALClientApp-win-Portable.zip" SimpleMALClient-Portable.zip
Remove-Item "$release/RELEASES", "$release/assets.win.json" # for older apps and for uploading with vpk
Remove-Item $build -Recurse

Get-ChildItem $release | ForEach-Object { '{0,-45} {1,6:N1} MB' -f $_.Name, ($_.Length / 1MB) }
