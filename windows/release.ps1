# Makes the zip of a release: dist\Kadraj-windows-x64.zip, the name that the website's download buttons link to,
# and the same file as dist\Kadraj-<version>-windows-x64.zip. Inside is nothing but Kadraj.exe, which installs itself.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File windows\release.ps1 <version> [-AllowDirty]
#
# It only builds, checks and packs, like scripts/release.sh for the Mac. Tagging and uploading are left to you.
param([Parameter(Mandatory = $true)][string]$Version, [switch]$AllowDirty)
$ErrorActionPreference = "Stop"
Set-Location (Join-Path $PSScriptRoot "..")

$Exe = "windows\build\Kadraj.exe"
$Zips = "dist\Kadraj-windows-x64.zip", "dist\Kadraj-$Version-windows-x64.zip"
$Work = "dist\work-windows"

function Fail($message) {
    [Console]::Error.WriteLine("release.ps1: $message")
    exit 1
}

if ($Version -notmatch '^\d+(\.\d+)+$') { Fail "usage: windows\release.ps1 <version, such as 2.0.1> [-AllowDirty]" }
if (-not $AllowDirty) {
    $changes = git status --porcelain
    if ($LASTEXITCODE -ne 0) { Fail "git status does not work here" }
    if ($changes) { Fail ("there are uncommitted changes (-AllowDirty ignores them):`n" + ($changes -join "`n")) }
}

# Both apps have the same version.
$assembly = [IO.File]::ReadAllText((Resolve-Path "windows\src\App\AssemblyInfo.cs"))
foreach ($name in "AssemblyVersion", "AssemblyFileVersion", "AssemblyInformationalVersion") {
    $expected = if ($name -eq "AssemblyInformationalVersion") { $Version } else { "$Version.0" }
    if (-not $assembly.Contains("$name(`"$expected`")")) { Fail "$name in AssemblyInfo.cs is not $expected" }
}
$plist = [IO.File]::ReadAllText((Resolve-Path "Resources\Info.plist"))
if ($plist -notmatch "<key>CFBundleShortVersionString</key>\s*<string>$([regex]::Escape($Version))</string>") {
    Fail "Resources\Info.plist has another version"
}

# An old zip must not be mistaken for the result of a run that failed.
foreach ($old in $Zips + $Work + $Exe) { if (Test-Path $old) { Remove-Item $old -Recurse } }
New-Item $Work -ItemType Directory -Force | Out-Null

& cmd.exe /c "windows\build.cmd release"
if ($LASTEXITCODE -ne 0) { Fail "the build failed" }

Write-Output "==> checking $Exe"
$bytes = [IO.File]::ReadAllBytes((Resolve-Path $Exe))
if ([BitConverter]::ToUInt16($bytes, [BitConverter]::ToInt32($bytes, 0x3c) + 4) -ne 0x8664) { Fail "the program is not an x64 build" }
$stated = (Get-Item $Exe).VersionInfo.ProductVersion
if ($stated -ne $Version) { Fail "the program says it is version $stated" }
$folder = (Get-Location).Path
foreach ($encoding in [Text.Encoding]::UTF8, [Text.Encoding]::Unicode) {
    if ($encoding.GetString($bytes).IndexOf($folder, [StringComparison]::OrdinalIgnoreCase) -ge 0) { Fail "the program contains the path $folder" }
}
$run = Start-Process $Exe "--help" -Wait -PassThru -WindowStyle Hidden
if ($run.ExitCode -ne 0) { Fail "the program does not start" }

Write-Output "==> packing"
Compress-Archive -Path $Exe -DestinationPath $Zips[0] -CompressionLevel Optimal
Expand-Archive -Path $Zips[0] -DestinationPath $Work
$unpacked = @(Get-ChildItem $Work -Recurse -File)
if ($unpacked.Count -ne 1 -or $unpacked[0].Name -ne "Kadraj.exe") { Fail "the zip contains something else" }
if ((Get-FileHash $unpacked[0].FullName).Hash -ne (Get-FileHash $Exe).Hash) { Fail "the program does not survive packing" }
Copy-Item $Zips[0] $Zips[1]
Remove-Item $Work -Recurse

Write-Output "==> done: Kadraj $Version"
foreach ($zip in $Zips) {
    Write-Output ("{0}: {1} bytes, SHA-256 {2}" -f $zip, (Get-Item $zip).Length, (Get-FileHash $zip).Hash.ToLowerInvariant())
}
