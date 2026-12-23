# Makes the package for the Microsoft Store: dist\Kadraj-<version>-store.msix, out of the same Kadraj.exe as the zip.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File windows\store.ps1 <version> [-Exe <Kadraj.exe>] [-Test [-Later]]
#
# Without -Exe it builds one. It needs makeappx and makepri of the Windows SDK, which GitHub's computers have. The package is
# not signed: Microsoft signs it when it goes to the Store, and Windows installs no other. With -Test it gets a name that
# Windows 11 installs unsigned, for windows\tests\store-test.ps1. With -Later it says that it is the version after this one,
# so that the test can update to it.
param([Parameter(Mandatory = $true)][string]$Version, [string]$Exe, [switch]$Test, [switch]$Later)
$ErrorActionPreference = "Stop"
Set-Location (Join-Path $PSScriptRoot "..")

$Work = "dist\work-store"
$Layout = "$Work\package"
$Package = if ($Test -and $Later) { "dist\Kadraj-$Version-later.msix" } elseif ($Test) { "dist\Kadraj-$Version-test.msix" } else { "dist\Kadraj-$Version-store.msix" }

function Fail($message) {
    [Console]::Error.WriteLine("store.ps1: $message")
    exit 1
}

if ($Version -notmatch '^[1-9]\d*(\.\d+){1,2}$') { Fail "usage: windows\store.ps1 <version, such as 2.7.0> [-Exe <Kadraj.exe>] [-Test]" }
# Four numbers, and the last one belongs to the Store.
$numbers = [int[]]($Version + ".0.0").Split(".")[0..2]
if ($Later -and -not $Test) { Fail "-Later is for the test only" }
if ($Later) { $numbers[2]++ }
$four = ($numbers -join ".") + ".0"

# Who publishes it. The three lines are in the Partner Center under "Product identity". They are in every package that the
# Store gives out, so they are no secret.
if ($Test) {
    $identity = @{ NAME = "Kadraj.Test"; PUBLISHER = "CN=Kadraj Test, OID.2.25.311729368913984317654407730594956997722=1"; SHOWN = "Kadraj Test" }
}
else {
    if (-not (Test-Path "windows\store\identity.txt")) { Fail "windows\store\identity.txt is not there yet" }
    $lines = @([IO.File]::ReadAllLines((Resolve-Path "windows\store\identity.txt")))
    if ($lines.Count -ne 3) { Fail "windows\store\identity.txt has to have three lines: name, publisher, shown name" }
    $identity = @{ NAME = $lines[0]; PUBLISHER = $lines[1]; SHOWN = $lines[2] }
}
$identity.VERSION = $four

$kits = Join-Path ${env:ProgramFiles(x86)} "Windows Kits\10\bin"
$tools = @(Get-ChildItem $kits -Directory -ErrorAction SilentlyContinue | Where-Object { Test-Path "$($_.FullName)\x64\makeappx.exe" } | Sort-Object { [version]$_.Name })
if ($tools.Count -eq 0) { Fail "there is no Windows SDK here" }
$tools = $tools[-1].FullName + "\x64"

foreach ($old in $Work, $Package) { if (Test-Path $old) { Remove-Item $old -Recurse } }
if (-not $Exe) {
    & cmd.exe /c "windows\build.cmd release"
    if ($LASTEXITCODE -ne 0) { Fail "the build failed" }
    $Exe = "windows\build\Kadraj.exe"
}
$stated = (Get-Item $Exe).VersionInfo.ProductVersion
if ($stated -ne $Version) { Fail "$Exe says it is version $stated" }

Write-Output "==> laying out"
New-Item "$Layout\Assets" -ItemType Directory -Force | Out-Null
Copy-Item "windows\store\Assets\*.png" "$Layout\Assets"
# On the taskbar the icon stands alone, without a plate behind it, on dark and on light.
foreach ($picture in Get-ChildItem "$Layout\Assets\*.targetsize-*.png") {
    foreach ($form in "unplated", "lightunplated") { Copy-Item $picture.FullName ($picture.FullName -replace '\.png$', "_altform-$form.png") }
}
$manifest = [IO.File]::ReadAllText((Resolve-Path "windows\store\AppxManifest.xml"))
foreach ($name in $identity.Keys) { $manifest = $manifest.Replace("@$name@", [Security.SecurityElement]::Escape($identity[$name])) }
if ($manifest -match '="@|>@') { Fail "something is not filled in in the manifest" }
$target = Join-Path (Get-Location) "$Layout\AppxManifest.xml"
[IO.File]::WriteAllText($target, $manifest, (New-Object Text.UTF8Encoding $false))

# The list of the pictures by size and of the texts by language
Copy-Item "windows\store\Strings" $Layout -Recurse
& "$tools\makepri.exe" createconfig /cf "$Work\pri.xml" /dq en-US /o | Out-Null
if ($LASTEXITCODE -ne 0) { Fail "makepri createconfig failed" }
# As it comes, it would leave out all but one language and size, for packages that are fetched in parts.
[xml]$config = Get-Content "$Work\pri.xml"
$parts = $config.resources.SelectSingleNode("packaging")
if ($parts) { [void]$config.resources.RemoveChild($parts) }
$config.Save((Join-Path (Get-Location) "$Work\pri.xml"))
& "$tools\makepri.exe" new /pr $Layout /cf "$Work\pri.xml" /mn "$Layout\AppxManifest.xml" /of "$Layout\resources.pri" /o
if ($LASTEXITCODE -ne 0) { Fail "makepri new failed" }
Remove-Item "$Layout\Strings" -Recurse
Copy-Item $Exe "$Layout\Kadraj.exe"

Write-Output "==> packing"
& "$tools\makeappx.exe" pack /o /h SHA256 /d $Layout /p $Package
if ($LASTEXITCODE -ne 0) { Fail "makeappx failed" }
& "$tools\makeappx.exe" unpack /o /p $Package /d "$Work\unpacked" | Out-Null
if ($LASTEXITCODE -ne 0) { Fail "the package cannot be unpacked" }
if ((Get-FileHash "$Work\unpacked\Kadraj.exe").Hash -ne (Get-FileHash $Exe).Hash) { Fail "the program does not survive packing" }
$programs = @(Get-ChildItem "$Work\unpacked" -Recurse -File | Where-Object { $_.Extension -in ".exe", ".dll", ".ps1", ".cmd", ".bat" })
if ($programs.Count -ne 1) { Fail "the package contains another program" }
Remove-Item $Work -Recurse

Write-Output ("==> done: {0}: {1} bytes, version {2}, SHA-256 {3}" -f $Package, (Get-Item $Package).Length, $four, (Get-FileHash $Package).Hash.ToLowerInvariant())
