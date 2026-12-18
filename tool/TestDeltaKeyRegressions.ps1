<#
.SYNOPSIS
Runs the focused Delta key-update and open-entity regression checks before the full test suites.
#>

param(
    [ValidateSet("Unit", "E2E", "All")]
    [string]$Suite = "All",
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Debug",
    [switch]$NoBuild,
    [switch]$NoRestore
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$resultsDirectory = Join-Path $root ("TestResults\DeltaKeyRegressions\" + [Guid]::NewGuid().ToString("N"))
$checks = @(
    @{
        Name = "Unit"
        Project = "test\Microsoft.AspNetCore.OData.Tests\Microsoft.AspNetCore.OData.Tests.csproj"
        Filter = "FullyQualifiedName~Microsoft.AspNetCore.OData.Tests.Scenarios.OpenEntityTypeTests|FullyQualifiedName~Microsoft.AspNetCore.OData.Tests.Formatter.Deserialization.ODataResourceDeserializerTests|FullyQualifiedName~Microsoft.AspNetCore.OData.Tests.Formatter.Deserialization.ODataDeserializerContextTest"
    },
    @{
        Name = "E2E"
        Project = "test\Microsoft.AspNetCore.OData.E2E.Tests\Microsoft.AspNetCore.OData.E2E.Tests.csproj"
        Filter = "FullyQualifiedName~DeltaKeyUpdateTests|FullyQualifiedName~DeltaKeyUpdateIdentityTests|FullyQualifiedName~DeltaKeyUpdateMinimalApiTests"
    }
)

foreach ($check in $checks) {
    if ($Suite -ne "All" -and $Suite -ne $check.Name) {
        continue
    }

    $arguments = @("test", (Join-Path $root $check.Project), "--configuration", $Configuration, "--filter", $check.Filter, "--logger", "trx;LogFileName=$($check.Name).trx", "--results-directory", $resultsDirectory)
    if ($NoBuild) {
        $arguments += "--no-build"
    }
    if ($NoRestore) {
        $arguments += "--no-restore"
    }

    Write-Host "Running $($check.Name) Delta key-update regression checks."
    & dotnet @arguments
    if ($LASTEXITCODE -ne 0) {
        exit $LASTEXITCODE
    }

    [xml]$results = Get-Content -LiteralPath (Join-Path $resultsDirectory "$($check.Name).trx") -Raw
    if ([int]$results.TestRun.ResultSummary.Counters.executed -eq 0) {
        throw "The $($check.Name) regression check did not execute any tests."
    }
}
