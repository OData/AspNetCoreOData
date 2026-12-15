[CmdletBinding()]
param(
    [string] $PackagesFile = "Directory.Packages.props",
    [string] $NuGetBaseUrl = "https://api.nuget.org/v3-flatcontainer"
)

$ErrorActionPreference = "Stop"

function Get-LatestCommonVersion {
    param([string[]] $PackageIds, [version] $CurrentVersion, [version] $MaximumVersion)

    $commonVersions = $null
    foreach ($packageId in $PackageIds) {
        $versions = @(
            (Invoke-RestMethod -Uri "$NuGetBaseUrl/$($packageId.ToLowerInvariant())/index.json" -TimeoutSec 60).versions |
                Where-Object { $_ -match "^\d+(?:\.\d+){1,3}$" } |
                ForEach-Object { [version] $_ } |
                Where-Object { $_ -ge $CurrentVersion -and $_ -lt $MaximumVersion }
        )
        if ($null -eq $commonVersions) {
            $commonVersions = $versions
        }
        else {
            $commonVersions = @($commonVersions | Where-Object { $versions -contains $_ })
        }
    }

    $latest = $commonVersions | Sort-Object -Descending | Select-Object -First 1
    if ($null -eq $latest) {
        throw "No stable version shared by $($PackageIds -join ', ') was found in [$CurrentVersion, $MaximumVersion)."
    }

    return $latest
}

$content = Get-Content -LiteralPath $PackagesFile -Raw
[xml] $packages = $content
$changes = @()
foreach ($family in @(
    @{ Name = "ODataLib"; Prefix = "ODataLib"; Slug = "odatalib"; Packages = @("Microsoft.OData.Core", "Microsoft.OData.Edm", "Microsoft.Spatial") },
    @{ Name = "ModelBuilder"; Prefix = "ODataModelBuilder"; Slug = "modelbuilder"; Packages = @("Microsoft.OData.ModelBuilder") }
)) {
    $property = "$($family.Prefix)PackageVersion"
    $nodes = $packages.SelectNodes("/Project/PropertyGroup/$property")
    $ranges = $packages.SelectNodes("/Project/PropertyGroup/$($family.Prefix)PackageDependency")
    if ($nodes.Count -ne 1 -or $ranges.Count -ne 1) {
        throw "Expected exactly one $property and dependency range."
    }

    $rangePattern = '^\[\$\(' + [regex]::Escape($property) + '\),\s*(?<Maximum>\d+(?:\.\d+){1,3})\)$'
    if ($ranges[0].InnerText -notmatch $rangePattern) {
        throw "Invalid dependency range for $property."
    }

    $maximum = [version] $Matches["Maximum"]
    $previous = [version] $nodes[0].InnerText
    if ($previous -ge $maximum) { throw "$property is outside its configured range." }
    $latest = Get-LatestCommonVersion -PackageIds $family.Packages -CurrentVersion $previous -MaximumVersion $maximum
    Write-Host "$($family.Name): $previous -> $latest"
    if ($latest -ne $previous) {
        $content = [regex]::Replace($content, "(<$property>)[^<]+", "`${1}$latest")
        $changes += @{ Name = $family.Name; Packages = $family.Packages -join ", "; Previous = $previous; Version = $latest; Slug = $family.Slug }
    }
}

$packagesChanged = $changes.Count -gt 0
$settingsFile = Join-Path (Get-Item -LiteralPath $PackagesFile).Directory.FullName "tool/builder.versions.settings.targets"
$settingsContent = Get-Content -LiteralPath $settingsFile -Raw
[xml] $settings = $settingsContent
$yearNodes = $settings.SelectNodes("/Project/PropertyGroup/VersionStartYear")
$years = @($yearNodes | ForEach-Object InnerText | Select-Object -Unique)
if ($years.Count -ne 1 -or $years[0] -notmatch "^\d{4}$") {
    throw "Expected matching literal VersionStartYear defaults."
}

$previousYear = [int] $years[0]
$currentYear = (Get-Date).Year
$settingsChanged = ($currentYear - $previousYear) -ge 5
if ($settingsChanged) {
    $nextYear = $currentYear - 1
    $commentPattern = '(year minus )\d{4}'
    if ([regex]::Matches($settingsContent, $commentPattern).Count -ne 1) {
        throw "Expected exactly one date-code year comment."
    }

    $settingsContent = [regex]::Replace($settingsContent, '(<VersionStartYear\b[^>]*>)\d{4}(</VersionStartYear>)', "`${1}$nextYear`${2}")
    $settingsContent = [regex]::Replace($settingsContent, $commentPattern, "`${1}$nextYear")
    $changes += @{ Name = "VersionStartYear"; Packages = "VersionStartYear (tool/builder.versions.settings.targets)"; Previous = $previousYear; Version = $nextYear; Slug = "versionstartyear" }
    Write-Host "VersionStartYear: $previousYear -> $nextYear"
}

if ($packagesChanged) {
    Set-Content -LiteralPath $PackagesFile -Value $content -NoNewline -Encoding utf8
}
if ($settingsChanged) {
    Set-Content -LiteralPath $settingsFile -Value $settingsContent -NoNewline -Encoding utf8
}

if ($env:GITHUB_OUTPUT) {
    "changed=$($changes.Count -gt 0)".ToLowerInvariant() >> $env:GITHUB_OUTPUT
    "summary=Update $(($changes | ForEach-Object { "$($_.Name) to $($_.Version)" }) -join ' and ')" >> $env:GITHUB_OUTPUT
    "version-suffix=$(($changes | ForEach-Object { "$($_.Slug)-$($_.Version)" }) -join '-')" >> $env:GITHUB_OUTPUT
    "body<<DEPENDENCY_CHANGES" >> $env:GITHUB_OUTPUT
    "| Component | Previous | Updated |`n| --- | --- | --- |" >> $env:GITHUB_OUTPUT
    $changes | ForEach-Object { "| $($_.Packages) | ``$($_.Previous)`` | ``$($_.Version)`` |" } >> $env:GITHUB_OUTPUT
    "DEPENDENCY_CHANGES" >> $env:GITHUB_OUTPUT
}
