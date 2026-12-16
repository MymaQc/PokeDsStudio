param(
    [string]$Runtime = "win-x64",     # win-x64, win-arm64, linux-x64, osx-arm64…
    [string]$Output = ""              # output folder (default: dist\ at the project root)
)
# Publishes a ready-to-run PokeDsStudio: a single executable per program, without installing .NET.
#   PokeDsStudio(.exe): the application; pokeds(.exe): the command-line tool.
# Also creates a .zip archive next to the folder.
$ErrorActionPreference = "Stop"
$Root = Split-Path $PSScriptRoot -Parent
[xml]$props = Get-Content (Join-Path $Root "Directory.Build.props")
$Version = $props.Project.PropertyGroup.Version
if (-not $Output) { $Output = Join-Path $Root "dist" }
$Name = "PokeDsStudio-$Version-$Runtime"
$Dir = Join-Path $Output $Name
if (Test-Path $Dir) { Remove-Item -Recurse -Force $Dir }

$common = @("-c", "Release", "-r", $Runtime, "--self-contained", "true",
    "-p:PublishSingleFile=true", "-p:IncludeNativeLibrariesForSelfExtract=true",
    "-p:EnableCompressionInSingleFile=true", "-p:DebugType=none", "-p:GenerateDocumentationFile=false",
    "-p:EnforceCodeStyleInBuild=false",
    "-o", $Dir)
foreach ($proj in @("src\PokeDsStudio.App\PokeDsStudio.App.csproj", "src\PokeDsStudio.Cli\PokeDsStudio.Cli.csproj")) {
    Write-Host "Publishing $proj ($Runtime)…"
    & dotnet publish (Join-Path $Root $proj) @common
    if ($LASTEXITCODE -ne 0) { throw "could not publish $proj" }
}
Copy-Item (Join-Path $Root "README.md"), (Join-Path $Root "LICENSE") $Dir
Get-ChildItem $Dir -Filter *.pdb | Remove-Item

$Zip = Join-Path $Output "$Name.zip"
if (Test-Path $Zip) { Remove-Item $Zip }
Compress-Archive -Path (Join-Path $Dir "*") -DestinationPath $Zip
Write-Host ""
Write-Host "Ready: $Dir"
Get-ChildItem $Dir | ForEach-Object { Write-Host ("  {0,-24} {1,8:N1} MB" -f $_.Name, ($_.Length / 1MB)) }
Write-Host ("Archive: {0} ({1:N1} MB)" -f $Zip, ((Get-Item $Zip).Length / 1MB))
