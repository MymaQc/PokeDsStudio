# Runs the tests at low priority (the computer stays usable) and prints the peak memory of the test process.
#   .\tools\test.ps1                      one game per family (diamond, heartgold, black, black2)
#   .\tools\test.ps1 -Roms all            every ROM of the POKEDS_ROM_DIR folder
#   .\tools\test.ps1 -Roms diamond        a single ROM (the lightest)
#   .\tools\test.ps1 -Filter Music        only the tests whose name contains "Music"
#   .\tools\test.ps1 -NoRoms              no ROM: unit tests only (a few seconds)
param(
    [string]$Roms = "",
    [string]$Filter = "",
    [switch]$NoRoms
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root "tests\PokeDsStudio.Tests"

if ($NoRoms) { $env:POKEDS_ROM_DIR = $null }
elseif (-not $env:POKEDS_ROM_DIR) { Write-Host "POKEDS_ROM_DIR is not set: only the tests without a ROM will run." }
if ($Roms) { $env:POKEDS_TEST_ROMS = $Roms } else { Remove-Item Env:POKEDS_TEST_ROMS -ErrorAction SilentlyContinue }

# Separate build (single MSBuild process), then the tests.
& dotnet build $project -m:1 -v:q -nologo | Out-Null
if ($LASTEXITCODE -ne 0) { & dotnet build $project -m:1 -v:q -nologo; exit $LASTEXITCODE }

$testArgs = @("test", $project, "--no-build", "-nologo")
if ($Filter) { $testArgs += @("--filter", "FullyQualifiedName~$Filter") }
$out = Join-Path ([IO.Path]::GetTempPath()) "pokeds-tests.log"
$proc = Start-Process dotnet -ArgumentList $testArgs -NoNewWindow -PassThru -RedirectStandardOutput $out
try { $proc.PriorityClass = "BelowNormal" } catch { }

$peak = 0
while (-not $proc.HasExited) {
    Get-Process testhost -ErrorAction SilentlyContinue | ForEach-Object {
        try { $_.PriorityClass = "BelowNormal" } catch { }
        if ($_.WorkingSet64 -gt $peak) { $peak = $_.WorkingSet64 }
    }
    Start-Sleep -Milliseconds 500
}
$proc.WaitForExit()
Get-Content $out -Encoding UTF8 | Select-String -Pattern "Réussi!|Échoué!|Passed!|Failed!|\[ÉCHEC\]|\[FAIL\]|abandonn|aborted|error" | ForEach-Object { $_.Line }
"Peak memory of the test process: {0:N0} MB" -f ($peak / 1MB)
exit $proc.ExitCode
