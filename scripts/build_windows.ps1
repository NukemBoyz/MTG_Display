param(
    [string]$Python = 'python',
    [string]$ISCC = "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    [string]$Version = '1.2.0'
)
$ErrorActionPreference = 'Stop'
Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    & $Python -m PyInstaller --noconfirm --clean MTG_Display.spec
    if ($LASTEXITCODE -ne 0) { throw 'Application build failed.' }
    & $ISCC "/DAppVersion=$Version" installer\MTG_Display.iss
    if ($LASTEXITCODE -ne 0) { throw 'Installer build failed.' }
} finally {
    Pop-Location
}
