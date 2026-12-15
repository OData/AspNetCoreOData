BeforeAll {
    $script:updater = Join-Path $PSScriptRoot "Update-ODataDependencies.ps1"
    $script:originalOutput = $env:GITHUB_OUTPUT
}

AfterAll {
    $env:GITHUB_OUTPUT = $script:originalOutput
}

Describe "Stable OData dependency selection" {
    BeforeEach {
        $script:packagesFile = Join-Path $TestDrive "Directory.Packages.props"
        $env:GITHUB_OUTPUT = Join-Path $TestDrive "outputs.txt"
        Set-Content $env:GITHUB_OUTPUT ""
        $script:original = @'
<Project>
  <PropertyGroup>
    <ODataLibPackageVersion>8.4.4</ODataLibPackageVersion>
    <ODataLibPackageDependency>[$(ODataLibPackageVersion), 9.0.0)</ODataLibPackageDependency>
    <ODataModelBuilderPackageVersion>2.0.0</ODataModelBuilderPackageVersion>
    <ODataModelBuilderPackageDependency>[$(ODataModelBuilderPackageVersion), 3.0.0)</ODataModelBuilderPackageDependency>
  </PropertyGroup>
</Project>
'@
        Set-Content $script:packagesFile $script:original -NoNewline
        $script:versions = @{
            "microsoft.odata.core" = @("8.4.4", "8.5.0", "9.0.0", "8.6.0-preview.1")
            "microsoft.odata.edm" = @("8.4.4", "8.5.0", "9.0.0")
            "microsoft.spatial" = @("8.4.4", "8.5.0", "9.0.0")
            "microsoft.odata.modelbuilder" = @("2.0.0", "3.0.0", "2.1.0-preview.1")
        }
        Mock Invoke-RestMethod {
            param($Uri)
            @{ versions = $script:versions[$Uri.AbsolutePath.Split("/")[-2]] }
        }
    }

    It "updates only the latest shared stable ODataLib version below the major bound" {
        . $script:updater -PackagesFile $script:packagesFile
        [xml] $result = Get-Content $script:packagesFile -Raw
        $result.Project.PropertyGroup.ODataLibPackageVersion | Should -Be "8.5.0"
        $result.Project.PropertyGroup.ODataModelBuilderPackageVersion | Should -Be "2.0.0"
        $output = Get-Content $env:GITHUB_OUTPUT -Raw
        $output | Should -Match "changed=true"
        $output | Should -Match "summary=Update ODataLib to 8.5.0"
        $output | Should -Not -Match "ModelBuilder|modelbuilder"
    }

    It "updates ModelBuilder independently when the libraries have no newer shared version" {
        $script:versions["microsoft.odata.core"] = @("8.4.4", "8.6.0")
        $script:versions["microsoft.odata.modelbuilder"] = @("2.0.0", "2.1.0", "3.0.0")
        . $script:updater -PackagesFile $script:packagesFile
        [xml] $result = Get-Content $script:packagesFile -Raw
        $result.Project.PropertyGroup.ODataLibPackageVersion | Should -Be "8.4.4"
        $result.Project.PropertyGroup.ODataModelBuilderPackageVersion | Should -Be "2.1.0"
        $output = Get-Content $env:GITHUB_OUTPUT -Raw
        $output | Should -Match "summary=Update ModelBuilder to 2.1.0"
        $output | Should -Not -Match "ODataLib|odatalib|Microsoft.OData.Core"
    }

    It "reports both groups only when both change" {
        $script:versions["microsoft.odata.modelbuilder"] = @("2.0.0", "2.1.0")
        . $script:updater -PackagesFile $script:packagesFile
        $output = Get-Content $env:GITHUB_OUTPUT -Raw
        $output | Should -Match "summary=Update ODataLib to 8.5.0 and ModelBuilder to 2.1.0"
        $output | Should -Match "version-suffix=odatalib-8.5.0-modelbuilder-2.1.0"
        $output | Should -Match "Microsoft.OData.ModelBuilder"
    }

    It "does not rewrite an unchanged file or select prereleases, major upgrades, or downgrades" {
        $script:versions["microsoft.odata.core"] = @("8.4.3", "8.4.4", "8.5.0-preview.1", "9.0.0")
        $before = [System.IO.File]::GetLastWriteTimeUtc($script:packagesFile)
        . $script:updater -PackagesFile $script:packagesFile
        (Get-Content $script:packagesFile -Raw) | Should -BeExactly $script:original
        [System.IO.File]::GetLastWriteTimeUtc($script:packagesFile) | Should -Be $before
        (Get-Content $env:GITHUB_OUTPUT -Raw) | Should -Match "changed=false"
    }

    It "does not reset an empty intersection before checking the last library" {
        $script:versions["microsoft.odata.core"] = @("8.5.0")
        $script:versions["microsoft.odata.edm"] = @("8.6.0")
        { . $script:updater -PackagesFile $script:packagesFile } | Should -Throw "*No stable version shared*"
        (Get-Content $script:packagesFile -Raw) | Should -BeExactly $script:original
    }

    It "does not ignore a package with no eligible versions" {
        $script:versions["microsoft.odata.core"] = @()
        { . $script:updater -PackagesFile $script:packagesFile } | Should -Throw "*No stable version shared*"
        (Get-Content $script:packagesFile -Raw) | Should -BeExactly $script:original
    }

    It "rejects a malformed range without changing the file" {
        $invalid = $script:original.Replace('[$(ODataLibPackageVersion), 9.0.0)', "(8.4.4, 9.0.0)")
        Set-Content $script:packagesFile $invalid -NoNewline
        { . $script:updater -PackagesFile $script:packagesFile } | Should -Throw "*Invalid dependency range*"
        (Get-Content $script:packagesFile -Raw) | Should -BeExactly $invalid
    }

    It "does not partially write a library update when the ModelBuilder lookup fails" {
        Mock Invoke-RestMethod { throw "NuGet unavailable" } -ParameterFilter { $Uri -like "*microsoft.odata.modelbuilder*" }
        { . $script:updater -PackagesFile $script:packagesFile } | Should -Throw "*NuGet unavailable*"
        (Get-Content $script:packagesFile -Raw) | Should -BeExactly $script:original
        (Get-Content $env:GITHUB_OUTPUT -Raw) | Should -Not -Match "changed="
    }
}
