<#
  Builds TCG GameNight for Windows: runs the tests, publishes one self-contained MTG_Display.exe (no .NET install
  needed on the PC that runs it) into dist\app, and wraps it in Setup under dist\installer.

  Needs the .NET 8 SDK (or newer) and, for Setup, Inno Setup 6.   -SkipInstaller stops after dist\app.
  The version comes from Directory.Build.props.
#>
param(
    [string]$ISCC = "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    [switch]$SkipInstaller
)
$ErrorActionPreference = 'Stop'
Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    [xml]$props = Get-Content Directory.Build.props
    $Version = @($props.Project.PropertyGroup.Version)[0]
    if (-not $Version) { throw 'No <Version> in Directory.Build.props.' }

    dotnet test MTG_Display.sln -c Release --nologo
    if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }

    if (Test-Path dist\app) { Remove-Item dist\app -Recurse -Force }
    dotnet publish src\MtgDisplay.App -c Release -r win-x64 --self-contained true --nologo -o dist\app `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none
    if ($LASTEXITCODE -ne 0) { throw 'Application build failed.' }
    if (-not (Test-Path dist\app\MTG_Display.exe)) { throw 'dist\app\MTG_Display.exe was not produced.' }

    if ($SkipInstaller) { "Built dist\app\MTG_Display.exe ($Version); Setup skipped."; return }
    if (-not (Test-Path $ISCC)) { throw "Inno Setup not found at $ISCC. Install Inno Setup 6 or pass -ISCC, or use -SkipInstaller." }
    & $ISCC "/DAppVersion=$Version" installer\MTG_Display.iss
    if ($LASTEXITCODE -ne 0) { throw 'Installer build failed.' }
    "Built dist\installer\TCG_GameNight_Setup_$Version.exe"
} finally {
    Pop-Location
}
