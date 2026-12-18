# Fails unless every project in the solution treats compiler and MSBuild warnings as errors.
# Directory.Build.props sets both for every project; this catches a project that turns them off.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$projects = dotnet sln (Join-Path $root 'Widgt.slnx') list | Where-Object { $_ -like '*.csproj' }
if ($LASTEXITCODE -ne 0 -or -not $projects) { throw 'Could not list the projects in Widgt.slnx.' }

$failures = @()
foreach ($project in $projects) {
    $path = Join-Path $root $project
    $json = dotnet msbuild $path -getProperty:TreatWarningsAsErrors -getProperty:MSBuildTreatWarningsAsErrors | Out-String
    if ($LASTEXITCODE -ne 0) { throw "Could not evaluate $project." }
    $properties = ($json | ConvertFrom-Json).Properties
    if ($properties.TreatWarningsAsErrors -ne 'true' -or $properties.MSBuildTreatWarningsAsErrors -ne 'true') {
        $failures += "$project (TreatWarningsAsErrors=$($properties.TreatWarningsAsErrors), MSBuildTreatWarningsAsErrors=$($properties.MSBuildTreatWarningsAsErrors))"
    }
}

if ($failures) {
    Write-Host 'These projects do not treat every warning as an error:'
    $failures | ForEach-Object { Write-Host "  $_" }
    exit 1
}
Write-Host "All $($projects.Count) projects treat warnings as errors."
