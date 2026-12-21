[CmdletBinding()]
param(
    [string] $PackagesFile = "Directory.Packages.props",
    [string] $NuGetBaseUrl = "https://api.nuget.org/v3-flatcontainer",
    [ValidatePattern('^[0-9a-f]{40,64}$')]
    [string] $BaselineRef
)

$ErrorActionPreference = "Stop"
$PSNativeCommandUseErrorActionPreference = $true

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
$packageDirectory = (Get-Item -LiteralPath $PackagesFile).Directory.FullName
$baselineContent = $content
if ($BaselineRef) {
    if ((git -C $packageDirectory rev-parse HEAD) -cne $BaselineRef) { throw "Dependency updates must be rebuilt from the target branch baseline." }
    $baselineContent = (git -C $packageDirectory show "$($BaselineRef):Directory.Packages.props") -join "`n"
    if ($LASTEXITCODE -ne 0) { throw "Cannot read the target branch package baseline." }
}
[xml] $baselinePackages = $baselineContent
$changes = @()
$packagesChanged = $false
foreach ($family in @(
    @{ Name = "ODataLib"; Prefix = "ODataLib"; Slug = "odatalib"; Packages = @("Microsoft.OData.Core", "Microsoft.OData.Edm", "Microsoft.Spatial") },
    @{ Name = "ModelBuilder"; Prefix = "ODataModelBuilder"; Slug = "modelbuilder"; Packages = @("Microsoft.OData.ModelBuilder") }
)) {
    $property = "$($family.Prefix)PackageVersion"
    $nodes = $packages.SelectNodes("/Project/PropertyGroup/$property")
    $ranges = $packages.SelectNodes("/Project/PropertyGroup/$($family.Prefix)PackageDependency")
    $baselineNodes = $baselinePackages.SelectNodes("/Project/PropertyGroup/$property")
    $baselineRanges = $baselinePackages.SelectNodes("/Project/PropertyGroup/$($family.Prefix)PackageDependency")
    if ($nodes.Count -ne 1 -or $ranges.Count -ne 1 -or $baselineNodes.Count -ne 1 -or $baselineRanges.Count -ne 1) {
        throw "Expected exactly one $property and dependency range."
    }
    if ($ranges[0].InnerText -cne $baselineRanges[0].InnerText) {
        throw "The maintenance branch dependency range for $property differs from the target branch."
    }

    $rangePattern = '^\[\$\(' + [regex]::Escape($property) + '\),\s*(?<Maximum>\d+(?:\.\d+){1,3})\)$'
    if ($ranges[0].InnerText -notmatch $rangePattern) {
        throw "Invalid dependency range for $property."
    }

    $maximum = [version] $Matches["Maximum"]
    $previous = [version] $nodes[0].InnerText
    $baselineVersion = [version] $baselineNodes[0].InnerText
    if ($previous -ge $maximum -or $baselineVersion -ge $maximum) { throw "$property is outside its configured range." }
    $minimum = if ($previous -gt $baselineVersion) { $previous } else { $baselineVersion }
    $latest = Get-LatestCommonVersion -PackageIds $family.Packages -CurrentVersion $minimum -MaximumVersion $maximum
    Write-Host "$($family.Name): $previous -> $latest"
    if ($latest -ne $previous) {
        $content = [regex]::Replace($content, "(<$property>)[^<]+", "`${1}$latest")
        $packagesChanged = $true
    }
    if ($latest -ne $baselineVersion) {
        $changes += @{ Name = $family.Name; Packages = $family.Packages -join ", "; Previous = $baselineVersion; Version = $latest; Slug = $family.Slug }
    }
}

$settingsFile = Join-Path $packageDirectory "tool/builder.versions.settings.targets"
$settingsContent = Get-Content -LiteralPath $settingsFile -Raw
[xml] $settings = $settingsContent
$baselineSettingsContent = $settingsContent
if ($BaselineRef) {
    $baselineSettingsContent = (git -C $packageDirectory show "$($BaselineRef):tool/builder.versions.settings.targets") -join "`n"
    if ($LASTEXITCODE -ne 0) { throw "Cannot read the target branch date-code baseline." }
}
[xml] $baselineSettings = $baselineSettingsContent
$yearNodes = $settings.SelectNodes("/Project/PropertyGroup/VersionStartYear")
$years = @($yearNodes | ForEach-Object InnerText | Select-Object -Unique)
$baselineYears = @($baselineSettings.SelectNodes("/Project/PropertyGroup/VersionStartYear") | ForEach-Object InnerText | Select-Object -Unique)
if ($years.Count -ne 1 -or $years[0] -notmatch "^\d{4}$" -or $baselineYears.Count -ne 1 -or $baselineYears[0] -notmatch "^\d{4}$") {
    throw "Expected matching literal VersionStartYear defaults."
}

$previousYear = [int] $years[0]
$baselineYear = [int] $baselineYears[0]
$currentYear = (Get-Date).Year
$nextYear = [Math]::Max($previousYear, $baselineYear)
if (($currentYear - [Math]::Min($previousYear, $baselineYear)) -ge 5) {
    $nextYear = [Math]::Max($nextYear, ($currentYear - 1))
}
$settingsChanged = $nextYear -ne $previousYear
if ($settingsChanged) {
    $commentPattern = '(year minus )\d{4}'
    if ([regex]::Matches($settingsContent, $commentPattern).Count -ne 1) {
        throw "Expected exactly one date-code year comment."
    }

    $settingsContent = [regex]::Replace($settingsContent, '(<VersionStartYear\b[^>]*>)\d{4}(</VersionStartYear>)', "`${1}$nextYear`${2}")
    $settingsContent = [regex]::Replace($settingsContent, $commentPattern, "`${1}$nextYear")
    Write-Host "VersionStartYear: $previousYear -> $nextYear"
}
if ($nextYear -ne $baselineYear) {
    $changes += @{ Name = "VersionStartYear"; Packages = "VersionStartYear (tool/builder.versions.settings.targets)"; Previous = $baselineYear; Version = $nextYear; Slug = "versionstartyear" }
}

if ($packagesChanged) {
    Set-Content -LiteralPath $PackagesFile -Value $content -NoNewline -Encoding utf8
}
if ($settingsChanged) {
    Set-Content -LiteralPath $settingsFile -Value $settingsContent -NoNewline -Encoding utf8
}

if ($env:GITHUB_OUTPUT) {
    "changed=$($packagesChanged -or $settingsChanged)".ToLowerInvariant() >> $env:GITHUB_OUTPUT
    "has-updates=$($changes.Count -gt 0)".ToLowerInvariant() >> $env:GITHUB_OUTPUT
    $summary = if ($changes.Count -gt 0) { "Update $(($changes | ForEach-Object { "$($_.Name) to $($_.Version)" }) -join ' and ')" } else { "Align OData maintenance settings with the target branch" }
    "summary=$summary" >> $env:GITHUB_OUTPUT
    "version-suffix=$(($changes | ForEach-Object { "$($_.Slug)-$($_.Version)" }) -join '-')" >> $env:GITHUB_OUTPUT
    "body<<DEPENDENCY_CHANGES" >> $env:GITHUB_OUTPUT
    "| Component | Previous | Updated |`n| --- | --- | --- |" >> $env:GITHUB_OUTPUT
    $changes | ForEach-Object { "| $($_.Packages) | ``$($_.Previous)`` | ``$($_.Version)`` |" } >> $env:GITHUB_OUTPUT
    "DEPENDENCY_CHANGES" >> $env:GITHUB_OUTPUT
}
