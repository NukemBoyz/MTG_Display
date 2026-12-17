<#
  Builds the MSIX package for the Microsoft Store into dist\msix: publishes the app on its own (dist\app, the folder
  build_windows.ps1 makes, is left alone), lays it out with installer\msix\AppxManifest.xml and the pictures in
  installer\msix\Assets, and packs it with Microsoft's makeappx and makepri. Those come from the
  Microsoft.Windows.SDK.BuildTools NuGet package (installer\msix\SdkTools.csproj), so no Windows SDK is needed.

  For the Store: the defaults are the Name, Publisher and PublisherDisplayName Partner Center shows under Product
  identity for TCG GameNight (Store ID 9NF4CK8J96RC), so leave them and the certificate out; the Store signs the package. To install a package for testing, sign it with
  -CertificateFile (a .pfx the test PC trusts) and -CertificatePassword.
  The version comes from Directory.Build.props.
#>
param(
    [string]$IdentityName = 'NDTech.TCGGameNight',
    [string]$Publisher = 'CN=61E336C2-07FA-443B-A895-705E8A172A4A',
    [string]$PublisherDisplayName = 'ND Tech',
    [string]$DisplayName = 'TCG GameNight',
    [string]$Description = 'Life counters for every table on one scoreboard, with a phone counter for each player over the local network.',
    [switch]$SkipTests,
    [string]$CertificateFile,
    [string]$CertificatePassword
)
$ErrorActionPreference = 'Stop'
Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    [xml]$props = Get-Content Directory.Build.props
    $Version = @($props.Project.PropertyGroup.Version)[0]
    if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Directory.Build.props has no plain version (found '$Version')." }

    # makeappx, makepri and signtool, fetched by restoring a project that is never built.
    $toolsPackage = 'microsoft.windows.sdk.buildtools'
    [xml]$tools = Get-Content installer\msix\SdkTools.csproj
    $toolsVersion = ($tools.Project.ItemGroup.PackageDownload.Version).Trim('[', ']')
    dotnet restore installer\msix\SdkTools.csproj --nologo | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Could not fetch the Windows SDK build tools.' }
    $nuget = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $env:USERPROFILE '.nuget\packages' }
    $bin = Get-ChildItem (Join-Path $nuget "$toolsPackage\$toolsVersion\bin") -Directory | Sort-Object Name | Select-Object -Last 1
    $sdk = Join-Path $bin.FullName 'x64'
    foreach ($tool in 'makeappx.exe', 'makepri.exe', 'signtool.exe') {
        if (-not (Test-Path (Join-Path $sdk $tool))) { throw "$tool is not in $sdk." }
    }
    Remove-Item installer\msix\obj, installer\msix\bin -Recurse -Force -ErrorAction SilentlyContinue

    if (-not $SkipTests) {
        dotnet test MTG_Display.sln -c Release --nologo
        if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
    }

    $out = 'dist\msix'
    $layout = "$out\layout"
    if (Test-Path $out) { Remove-Item $out -Recurse -Force }
    dotnet publish src\MtgDisplay.App -c Release -r win-x64 --self-contained true --nologo -o $layout `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none
    if ($LASTEXITCODE -ne 0) { throw 'Application build failed.' }
    Copy-Item LICENSE, THIRD-PARTY-NOTICES.txt $layout
    Copy-Item installer\msix\Assets "$layout\Assets" -Recurse

    $values = @{
        IdentityName = $IdentityName; Publisher = $Publisher; PublisherDisplayName = $PublisherDisplayName
        DisplayName = $DisplayName; Description = $Description; Version = "$Version.0"
    }
    $manifest = Get-Content installer\msix\AppxManifest.xml -Raw
    foreach ($key in $values.Keys) { $manifest = $manifest.Replace("`$$key`$", [Security.SecurityElement]::Escape($values[$key])) }
    if ($manifest -match '\$[A-Za-z]+\$') { throw "AppxManifest.xml still has $($Matches[0]) in it." }
    [IO.File]::WriteAllText((Join-Path (Resolve-Path $layout) 'AppxManifest.xml'), $manifest, (New-Object Text.UTF8Encoding $false))

    # resources.pri: lets Windows pick the right picture for each size and scale.
    & "$sdk\makepri.exe" new /pr $layout /cf installer\msix\priconfig.xml /mn "$layout\AppxManifest.xml" /of "$layout\resources.pri" /o | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'makepri failed.' }

    $package = "$out\TCG_GameNight_$Version.msix"
    & "$sdk\makeappx.exe" pack /d $layout /p $package /o
    if ($LASTEXITCODE -ne 0) { throw 'makeappx failed.' }

    if ($CertificateFile) {
        & "$sdk\signtool.exe" sign /fd SHA256 /f $CertificateFile /p $CertificatePassword $package
        if ($LASTEXITCODE -ne 0) { throw 'signtool failed.' }
    }
    "Built $package ($IdentityName $Version.0, $(if ($CertificateFile) { 'signed for testing' } else { 'unsigned, for the Store' }))"
} finally {
    Pop-Location
}
