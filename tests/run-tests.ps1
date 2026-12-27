# Builds once, then runs independent test groups at the same time. Exit code 1 if any group fails.
param([string]$Dotnet = $(if ((Get-Command dotnet -ErrorAction SilentlyContinue) -and (dotnet --list-sdks)) { 'dotnet' } else { "$env:USERPROFILE\.dotnet\dotnet.exe" }), [switch]$Detailed)
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$proj = Join-Path $PSScriptRoot 'Apex.Tests'
& $Dotnet build $proj -v q --nologo -clp:NoSummary | Select-Object -Unique
if ($LASTEXITCODE) { exit 1 }
$dll = Join-Path $proj 'bin\x64\Debug\net10.0-windows10.0.19041.0\Apex.Tests.dll'
$groups = [ordered]@{
    Logic      = 'FullyQualifiedName~LogicTests|FullyQualifiedName~EngineTests'
    Catalog    = 'FullyQualifiedName~CatalogTests'
    Live       = 'FullyQualifiedName~LiveTests'
    Internet   = 'FullyQualifiedName~InternetTests'
    Cpu        = 'FullyQualifiedName~HeavyTests&DisplayName~Cpu'
    Memory     = 'FullyQualifiedName~HeavyTests&DisplayName~Memory'
    Background = 'FullyQualifiedName~HeavyTests&DisplayName~Background'
}
# Bufferbloat saturates the connection, so it runs after the other network tests instead of beside them.
$jobs = foreach ($g in $groups.GetEnumerator()) {
    $out = [IO.Path]::GetTempFileName()
    $p = Start-Process $Dotnet -ArgumentList 'vstest', "`"$dll`"", "`"/TestCaseFilter:$($g.Value)`"", '/logger:console;verbosity=normal' -NoNewWindow -PassThru -RedirectStandardOutput $out
    $null = $p.Handle
    [pscustomobject]@{ Name = $g.Key; Process = $p; Out = $out }
}
$failed = $false
$jobs | ForEach-Object { $_.Process.WaitForExit() }
$out = [IO.Path]::GetTempFileName()
$p = Start-Process $Dotnet -ArgumentList 'vstest', "`"$dll`"", '/TestCaseFilter:FullyQualifiedName~BufferbloatTests', '/logger:console;verbosity=normal' -NoNewWindow -PassThru -RedirectStandardOutput $out
$null = $p.Handle
$jobs = @($jobs) + [pscustomobject]@{ Name = 'Bufferbloat'; Process = $p; Out = $out }
foreach ($j in $jobs) {
    $j.Process.WaitForExit()
    $text = Get-Content $j.Out
    Remove-Item $j.Out
    $total = ($text | Select-String 'Passed:\s*(\d+)' | Select-Object -Last 1)
    $n = if ($total) { [int]$total.Matches[0].Groups[1].Value } else { 0 }
    $ok = $j.Process.ExitCode -eq 0 -and $n -gt 0
    if (-not $ok) { $failed = $true }
    "{0,-11} {1} ({2} passed)" -f $j.Name, $(if ($ok) { 'OK' } else { 'FAILED' }), $n
    if (-not $ok -or $Detailed) { $text | Where-Object { $_.Trim() } }
}
exit [int]$failed
