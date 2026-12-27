# Produces dist\portable, dist\APEX-Optimizer-portable.zip and, when Inno Setup is installed, the installer.
param([switch]$NoPackage)
$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$dotnet = if ((Get-Command dotnet -ErrorAction SilentlyContinue) -and (dotnet --list-sdks)) { 'dotnet' } else { "$env:USERPROFILE\.dotnet\dotnet.exe" }
$out = Join-Path $PSScriptRoot 'dist\portable'
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
# Broker first: the app publish must win for files both frameworks ship (WindowsBase.dll differs).
foreach ($p in 'Apex.Broker', 'Apex.App') {
    & $dotnet publish (Join-Path $PSScriptRoot "src\$p") -c Release -r win-x64 --self-contained -o $out -v q --nologo -p:DebugType=none -clp:NoSummary
    if ($LASTEXITCODE) { throw "Publishing $p failed." }
}
Copy-Item (Join-Path $PSScriptRoot 'README.md'), (Join-Path $PSScriptRoot 'THIRD-PARTY.md') $out
Copy-Item (Join-Path $PSScriptRoot 'licenses') $out -Recurse
if ($NoPackage) { return }
$zip = Join-Path $PSScriptRoot 'dist\APEX-Optimizer-portable.zip'
if (Test-Path $zip) { Remove-Item $zip }
$iscc = "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" | Where-Object { Test-Path $_ } | Select-Object -First 1
# Zip and installer read the same files and write different ones, so they can run together.
$setup = if ($iscc) { Start-Process $iscc -ArgumentList '/Qp', "`"$(Join-Path $PSScriptRoot 'installer\apex.iss')`"" -PassThru -NoNewWindow } else { Write-Warning 'Inno Setup not found; installer skipped.' }
if ($setup) { $null = $setup.Handle }
tar.exe -a -c -f $zip -C $out .
if ($LASTEXITCODE) { throw 'Creating the zip failed.' }
if ($setup) { $setup.WaitForExit(); if ($setup.ExitCode) { throw 'Building the installer failed.' } }
Get-ChildItem (Join-Path $PSScriptRoot 'dist') -File | Select-Object Name, @{ n = 'MB'; e = { [math]::Round($_.Length / 1MB, 1) } }
