# Installs the package that windows\store.ps1 -Test has made, uses it from inside and from outside, and removes it.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File windows\tests\store-test.ps1 <package> <Kadraj.exe> <folder> <later package>
#
# <Kadraj.exe> is the same program without a package, as people download it: it has been there first. The later
# package is the one of the next version. The pictures and the protocols land in <folder>. Installs a program for all users
# and changes the settings of Kadraj: for GitHub's computers only.
param([Parameter(Mandatory = $true)][string]$Package, [Parameter(Mandatory = $true)][string]$Exe, [Parameter(Mandatory = $true)][string]$Folder,
    [Parameter(Mandatory = $true)][string]$Later)
$ErrorActionPreference = "Stop"
if ($env:CI -ne "true") { throw "This is for GitHub's computers." }
$Package = (Resolve-Path $Package).Path
$Exe = (Resolve-Path $Exe).Path
$Later = (Resolve-Path $Later).Path
New-Item $Folder -ItemType Directory -Force | Out-Null
$Folder = (Resolve-Path $Folder).Path
$Temp = Join-Path $env:RUNNER_TEMP "store"
New-Item $Temp -ItemType Directory -Force | Out-Null
$script:problems = 0

function Check($good, $what) {
    if (-not $good) { $script:problems++ }
    Write-Output ($(if ($good) { "  ok     " } else { "  WRONG  " }) + $what)
}

# Shows what the program writes, and whether it was content.
function Run($program, [string]$arguments, $seconds, [switch]$Quiet) {
    $name = ($arguments -split " ")[0].Trim("-")
    if ($name -eq "store-test") { $name += "-" + ($arguments -split " ")[1] }
    $log = Join-Path $Folder "$name.log.txt"
    Write-Output "==> $name"
    $p = Start-Process $program $arguments -PassThru -NoNewWindow -RedirectStandardOutput $log -RedirectStandardError "$log.errors"
    $null = $p.Handle           # without it nobody knows the exit code later
    $isOver = $p.WaitForExit($seconds * 1000)
    if (-not $isOver) { $p.Kill() }
    $lines = @(Get-Content $log -Encoding UTF8) + @(Get-Content "$log.errors" -Encoding UTF8)
    if ($Quiet) { $lines | Where-Object { $_ -match "HATA|SORUN|GE.T.|Exception|   at " } } else { $lines }
    Check ($isOver -and $p.ExitCode -eq 0) "$name ends well: $(if ($isOver) { $p.ExitCode } else { "not within $seconds s" })"
    Remove-Item "$log.errors"
}

function Shoot($name) {
    Add-Type -AssemblyName System.Drawing, System.Windows.Forms
    $all = [Windows.Forms.SystemInformation]::VirtualScreen
    $picture = New-Object Drawing.Bitmap $all.Width, $all.Height
    $g = [Drawing.Graphics]::FromImage($picture)
    $g.CopyFromScreen($all.Location, [Drawing.Point]::Empty, $all.Size)
    $picture.Save((Join-Path $Folder "$name.png"))
}

function Running { @(Get-Process Kadraj -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "*\WindowsApps\*" }) }

Run $Exe "--store-test before `"$Temp`"" 60

Write-Output "==> installing"
Add-AppxPackage -Path $Package -AllowUnsigned
$app = Get-AppxPackage Kadraj.Test
Check ($null -ne $app) "installed: $($app.PackageFullName) in $($app.InstallLocation)"
$alias = Join-Path $env:LOCALAPPDATA "Microsoft\WindowsApps\Kadraj.exe"

Run $alias "--store-test inside `"$Temp`"" 60
$outside = @(Get-Content "$Temp\outside.txt" -Encoding UTF8)
Check (Test-Path $outside[0]) "Claude finds its extension in $($outside[0])"
Write-Output "  a file in Kadraj's own temporary folder is $(if (Test-Path $outside[1]) { 'there' } else { 'not to be found' }) from outside: $($outside[1])"
$plain = Join-Path $env:APPDATA "Kadraj\settings.json"
$own = Join-Path $env:LOCALAPPDATA "Packages\$($app.PackageFamilyName)\LocalCache\Roaming\Kadraj\settings.json"
foreach ($file in $plain, $own) { Write-Output "  $file`: $(if (Test-Path $file) { ([regex]'"latestVersion"\s*:\s*"[^"]*"').Match((Get-Content $file -Raw)).Value } else { 'not there' })" }

# What was tried without a package has to work in it as well.
Run $alias "--capture-check" 60
Run $alias "--media-test `"$Temp\media`"" 240 -Quiet
Run $alias "--session-test `"$Temp\session`"" 180 -Quiet
Run $alias "--capture-test `"$Temp\capture`" pointer" 120 -Quiet
Run $alias "--shot-test" 120 -Quiet
Run $alias "--ui-library `"$Folder\library`"" 120 -Quiet
Run $alias "--ui-claude `"$Folder\claude`"" 120 -Quiet
Run $alias "--ui-test `"$Folder\ui`" `"$Temp\session\kamera.mp4`"" 420 -Quiet
Run $alias "--make-sample `"$Temp\sample`"" 120 -Quiet

Write-Output "==> as Claude uses it"
python scripts/claude_test.py $alias "$Temp\sample" "$Temp\claude" | Select-String "WRONG|Traceback|Error" -Context 0, 3
Check ($LASTEXITCODE -eq 0) "Claude can work with it: $LASTEXITCODE"

Write-Output "==> as somebody opens it"
$name = "shell:AppsFolder\$($app.PackageFamilyName)!Kadraj"
explorer.exe $name
Start-Sleep 15
Shoot "started"
$first = Running
Check ($first.Count -eq 1) "opened from the start menu: $($first.Count) running"
explorer.exe $name
Start-Sleep 6
$second = Running
Check ($second.Count -eq 1 -and $second[0].Id -eq $first[0].Id) "opened once more: still the same one"
Shoot "started-again"
$second | Stop-Process -Force
Wait-Process -InputObject $second -Timeout 20 -ErrorAction SilentlyContinue

# From here on as for somebody who has never downloaded Kadraj. While the folder of the downloaded one is there, Windows
# puts new files into it, too, and not into the folder of the package.
Remove-Item (Split-Path $plain) -Recurse -Force
Run $alias "--store-test new `"$Temp`"" 60
$kept = @($own, $plain | Where-Object { Test-Path $_ })
Check ($kept.Count -eq 1) "its settings: $kept"
if ($kept.Count -ne 1) { exit 1 }
$kept = $kept[0]
Check ($kept -eq $own) "they are in the folder of the package"

# The Store does it like this when Kadraj is closed. Whoever has chosen something must not have to choose it again.
Write-Output "==> updating"
$before = (Get-FileHash $kept).Hash
Add-AppxPackage -Path $Later -AllowUnsigned
$old = $app
$app = Get-AppxPackage Kadraj.Test
Check (@($app).Count -eq 1 -and [version]$app.Version -gt [version]$old.Version) "updated: $($old.Version) -> $($app.Version)"
Check ((Test-Path $kept) -and (Get-FileHash $kept).Hash -eq $before) "its settings are as they were"
Run $alias "--store-test updated `"$Temp`"" 60
explorer.exe $name
Start-Sleep 15
Shoot "updated"
$third = Running
Check ($third.Count -eq 1 -and $third[0].Path -like "*$($app.Version)*") "the new one opens: $($third.Path)"
$third | Stop-Process -Force
Wait-Process -InputObject $third -Timeout 20 -ErrorAction SilentlyContinue

Write-Output "==> removing"
$film = Join-Path ([Environment]::GetFolderPath("MyVideos")) "Kadraj\stays.txt"
New-Item (Split-Path $film) -ItemType Directory -Force | Out-Null
Set-Content $film "x"
Remove-AppxPackage $app.PackageFullName
Check ($null -eq (Get-AppxPackage Kadraj.Test) -and -not (Test-Path $alias)) "removed, and its name with it"
Check (-not (Test-Path $own)) "its settings are gone"
Check (Test-Path $film) "the recordings stay"

Write-Output $(if ($script:problems) { "$($script:problems) WRONG" } else { "ALL RIGHT" })
exit [int]($script:problems -gt 0)
