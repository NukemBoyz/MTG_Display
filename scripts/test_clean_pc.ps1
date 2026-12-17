<#
  The pre-release check on a fresh Windows (the "Clean PC test" GitHub workflow runs it on a new virtual machine).
  Installs Setup, runs the app as a standard user, checks the firewall rule and the web server, uninstalls; then
  installs the Store package (signed with a test certificate), checks it picks up matches saved by the Setup version,
  and removes it. Needs administrator rights. Writes clean-pc\results.txt and fails if any check failed.
  What it cannot do: a real phone on Wi-Fi, a policy-managed firewall, the Store's own certification.
#>
param(
    [Parameter(Mandatory)] [string]$Setup,
    [Parameter(Mandatory)] [string]$Msix,
    [Parameter(Mandatory)] [string]$Certificate,
    # Setup of the last release under the old name (MTG Display), to check that upgrading over it tidies up.
    [string]$PreviousSetup
)
$ErrorActionPreference = 'Stop'
$out = New-Item -ItemType Directory -Force clean-pc
$results = New-Object System.Collections.Generic.List[string]
$script:failed = 0

function Note([string]$line) { $results.Add($line); Write-Host $line }
function Check([string]$what, [scriptblock]$test) {
    try { if (& $test) { Note "PASS  $what" } else { Note "FAIL  $what"; $script:failed++ } }
    catch { Note "FAIL  $what ($($_.Exception.Message))"; $script:failed++ }
}
function Get-State {
    $response = Invoke-WebRequest -UseBasicParsing -TimeoutSec 3 http://127.0.0.1:8080/api/state
    $response.Content | ConvertFrom-Json
}
function Wait-Server([int]$seconds = 40) {
    for ($i = 0; $i -lt $seconds; $i++) {
        try { $null = Get-State; return $true } catch { Start-Sleep -Seconds 1 }
    }
    $false
}
function Stop-App {
    Get-Process MTG_Display -ErrorAction SilentlyContinue | Stop-Process -Force
    for ($i = 0; $i -lt 20 -and (Get-Process MTG_Display -ErrorAction SilentlyContinue); $i++) { Start-Sleep -Milliseconds 500 }
}
function Note-AppState([string]$when) {
    # What a failed start left behind, so the log says why without a second run.
    Note "      -- $when"
    $procs = @(Get-CimInstance Win32_Process -Filter "Name = 'MTG_Display.exe'")
    if (-not $procs) { Note '      no MTG_Display process' }
    foreach ($proc in $procs) {
        $owner = Invoke-CimMethod -InputObject $proc -MethodName GetOwner
        $title = (Get-Process -Id $proc.ProcessId -ErrorAction SilentlyContinue).MainWindowTitle
        Note "      process $($proc.ProcessId) of $($owner.Domain)\$($owner.User), session $($proc.SessionId), window '$title'"
    }
    Note "      listening on 8080: $([bool](Get-NetTCPConnection -LocalPort 8080 -State Listen -ErrorAction SilentlyContinue))"
    Get-WinEvent -FilterHashtable @{ LogName = 'Application'; Level = 1, 2, 3; StartTime = (Get-Date).AddMinutes(-5) } -ErrorAction SilentlyContinue |
        Select-Object -First 4 | ForEach-Object {
            $text = $_.Message -replace '\s+', ' '
            Note ('      event ' + $_.ProviderName + ': ' + $text.Substring(0, [Math]::Min(500, $text.Length)))
        }
}
$uninstallKeys = 
'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*', 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*'
function Get-Installed { Get-ItemProperty $uninstallKeys -ErrorAction SilentlyContinue | Where-Object { $_.DisplayName -like 'TCG GameNight*' } }
$lanIp = (Get-NetIPAddress -AddressFamily IPv4 | Where-Object { $_.IPAddress -notlike '127.*' -and $_.PrefixOrigin -ne 'WellKnown' } | Select-Object -First 1).IPAddress
Note "Windows $([Environment]::OSVersion.Version), network profile: $((Get-NetConnectionProfile | Select-Object -ExpandProperty NetworkCategory) -join ', '), address $lanIp"

# ---------------------------------------------------------------- Setup
Note ''; Note '== Setup'
$p = Start-Process $Setup -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/TASKS="lan"', "/LOG=`"$out\setup.log`"" -Wait -PassThru
Check 'Setup finishes without an error' { $p.ExitCode -eq 0 }
$app = 'C:\Program Files\TCG GameNight\MTG_Display.exe'
Check 'the app is in Program Files' { Test-Path $app }
Check 'Windows lists it under Installed apps' { [bool](Get-Installed) }
$rule = Get-NetFirewallRule -DisplayName 'TCG GameNight - Local Network' -ErrorAction SilentlyContinue
Check 'the firewall rule is there and on' { $rule -and $rule.Enabled -eq 'True' -and $rule.Direction -eq 'Inbound' -and $rule.Action -eq 'Allow' }
Check 'the rule only lets in the local subnet, on every network profile' {
    ($rule | Get-NetFirewallAddressFilter).RemoteAddress -contains 'LocalSubnet' -and $rule.Profile -eq 'Any'
}

# A standard user starts the app after an administrator installed it.
$user = 'mtgplayer'
$password = [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(18)) + 'a1!'
net user $user $password /add /y | Out-Null
Set-Service seclogon -StartupType Manual; Start-Service seclogon
$credential = New-Object System.Management.Automation.PSCredential($user, (ConvertTo-SecureString $password -AsPlainText -Force))
try {
    # Start-Process -Credential hands the new user the administrator's environment, temp folder included, which that
    # user cannot write to (the single-file app unpacks itself there). Give it its own, as signing in would.
    $userHome = "C:\Users\$user"
    $temp = "$userHome\AppData\Local\Temp"
    $line = "/c (if not exist `"$temp`" mkdir `"$temp`") & set `"TEMP=$temp`" & set `"TMP=$temp`" & set `"USERPROFILE=$userHome`"" +
        " & set `"LOCALAPPDATA=$userHome\AppData\Local`" & set `"APPDATA=$userHome\AppData\Roaming`" & `"$app`""
    $started = Start-Process cmd.exe -ArgumentList $line -Credential $credential -LoadUserProfile -WorkingDirectory 'C:\Program Files\TCG GameNight' -WindowStyle Hidden -PassThru
    $answered = Wait-Server
    Check 'a standard user can start it and phones get an answer' { $answered }
    if (-not $answered) {
        Note "      started as process $($started.Id), exited: $($started.HasExited)$(if ($started.HasExited) { ', code ' + $started.ExitCode })"
        Note-AppState 'after starting it as the standard user'
        Stop-App
        Start-Process $app -WorkingDirectory 'C:\Program Files\TCG GameNight'
        Note "INFO  started by the administrator instead, it answers: $(Wait-Server)"
        if (-not (Wait-Server 1)) { Note-AppState 'after starting it as the administrator' }
    }
    Check 'the app answers on the network address the QR codes use' {
        (Invoke-WebRequest -UseBasicParsing -TimeoutSec 3 "http://${lanIp}:8080/api/server-info").StatusCode -eq 200
    }
    Check 'the phone page is served' { (Invoke-WebRequest -UseBasicParsing -TimeoutSec 3 http://127.0.0.1:8080/match/1/player/1).Content -match 'match\.js' }
    $null = Invoke-WebRequest -UseBasicParsing -TimeoutSec 3 -Method Post -ContentType 'application/json' -Body '{"player": 1, "name": "Ava"}' http://127.0.0.1:8080/api/match/1/names
    Start-Sleep -Seconds 1
    Check 'the standard user''s matches are saved in their own profile' {
        (Get-Content "C:\Users\$user\AppData\Local\MTG_Display\state.json" -Raw) -match '"Ava"'
    }
} catch {
    Note "FAIL  starting the app as a standard user ($($_.Exception.Message))"; $script:failed++
}
Stop-App

$uninstaller = 'C:\Program Files\TCG GameNight\unins000.exe'
$p = Start-Process $uninstaller -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -Wait -PassThru
for ($i = 0; $i -lt 30 -and (Test-Path $app); $i++) { Start-Sleep -Seconds 1 }   # the uninstaller hands over to a copy of itself
Check 'uninstalling removes the app' { -not (Test-Path $app) -and -not (Get-Installed) }
Check 'uninstalling removes the firewall rule' { -not (Get-NetFirewallRule -DisplayName 'TCG GameNight - Local Network' -ErrorAction SilentlyContinue) }
Check 'uninstalling keeps the saved matches' { Test-Path "C:\Users\$user\AppData\Local\MTG_Display\state.json" }
net user $user /delete | Out-Null

# ---------------------------------------------------------------- Upgrade from MTG Display
if ($PreviousSetup) {
    Note ''; Note '== Upgrade over MTG Display'
    $p = Start-Process $PreviousSetup -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/TASKS="lan,desktopicon"', "/LOG=`"$out\previous-setup.log`"" -Wait -PassThru
    $oldApp = 'C:\Program Files\MTG Display\MTG_Display.exe'
    Check 'the old version installs' { $p.ExitCode -eq 0 -and (Test-Path $oldApp) -and (Get-NetFirewallRule -DisplayName 'MTG Display - Local Network' -ErrorAction SilentlyContinue) }
    $p = Start-Process $Setup -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=`"$out\upgrade.log`"" -Wait -PassThru
    Check 'the new Setup upgrades it in place' { $p.ExitCode -eq 0 -and (Test-Path $oldApp) -and -not (Test-Path $app) }
    Check 'Installed apps lists it once, under the new name' { $entries = @(Get-ItemProperty $uninstallKeys -ErrorAction SilentlyContinue | Where-Object { $_.DisplayName -like 'MTG Display*' -or $_.DisplayName -like 'TCG GameNight*' }); $entries.Count -eq 1 -and $entries[0].DisplayName -like 'TCG GameNight*' }
    Check 'the old shortcuts are replaced by new ones' {
        $programs = [Environment]::GetFolderPath('CommonPrograms'); $desktop = [Environment]::GetFolderPath('CommonDesktopDirectory')
        -not (Test-Path "$programs\MTG Display.lnk") -and -not (Test-Path "$desktop\MTG Display.lnk") -and (Test-Path "$programs\TCG GameNight.lnk") -and (Test-Path "$desktop\TCG GameNight.lnk")
    }
    $new = Get-NetFirewallRule -DisplayName 'TCG GameNight - Local Network' -ErrorAction SilentlyContinue
    Check 'the old firewall rule is gone' { -not (Get-NetFirewallRule -DisplayName 'MTG Display - Local Network' -ErrorAction SilentlyContinue) }
    Check 'the new firewall rule is there' { [bool]$new }
    Check 'the new rule is for the upgraded program' { ($new | Get-NetFirewallApplicationFilter).Program -eq $oldApp }
    Get-NetFirewallRule -DisplayName '*Local Network*' -ErrorAction SilentlyContinue | ForEach-Object {
        Note "      rule '$($_.DisplayName)' for $(($_ | Get-NetFirewallApplicationFilter).Program), enabled $($_.Enabled)"
    }
    Note "      selected tasks: $((Get-Installed).'Inno Setup: Selected Tasks')"
    $p = Start-Process 'C:\Program Files\MTG Display\unins000.exe' -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -Wait -PassThru
    for ($i = 0; $i -lt 30 -and (Test-Path $oldApp); $i++) { Start-Sleep -Seconds 1 }
    Check 'uninstalling the upgraded app removes it and both rules' {
        -not (Test-Path $oldApp) -and -not (Get-Installed) -and -not (Get-NetFirewallRule -DisplayName 'TCG GameNight - Local Network' -ErrorAction SilentlyContinue) -and -not (Get-NetFirewallRule -DisplayName 'MTG Display - Local Network' -ErrorAction SilentlyContinue)
    }
}

# ---------------------------------------------------------------- Store package
Note ''; Note '== Store package (MSIX)'
# Matches saved by the Setup version, to see the Store version pick them up.
$saved = "$env:LOCALAPPDATA\MTG_Display"
New-Item -ItemType Directory -Force $saved | Out-Null
$seed = @{ lifeMode = 'mtg'; matches = @(@{ title = 'Carried over'; players = @(@{ name = 'Kofi'; life = 13 }, @{ name = 'Lena'; life = 20 }) }) }
$seed | ConvertTo-Json -Depth 5 | Set-Content "$saved\state.json" -Encoding utf8

Import-Certificate -FilePath $Certificate -CertStoreLocation Cert:\LocalMachine\TrustedPeople | Out-Null
try { Add-AppxPackage -Path $Msix; $installed = $true } catch { Note "FAIL  installing the package ($($_.Exception.Message))"; $script:failed++; $installed = $false }
if ($installed) {
    $package = Get-AppxPackage | Where-Object { $_.InstallLocation -and (Test-Path (Join-Path $_.InstallLocation 'MTG_Display.exe')) } | Select-Object -First 1
    Check 'the package installs' { [bool]$package }
    $packaged = Join-Path $package.InstallLocation 'MTG_Display.exe'
    $rules = Get-NetFirewallApplicationFilter | Where-Object { $_.Program -eq $packaged } | Get-NetFirewallRule
    Check 'the package adds an inbound firewall rule for the app' { @($rules | Where-Object { $_.Direction -eq 'Inbound' -and $_.Enabled -eq 'True' }).Count -ge 1 }
    Start-Process "shell:AppsFolder\$($package.PackageFamilyName)!App"
    Check 'the Store version starts and answers' { Wait-Server }
    Check 'it picks up the matches the Setup version saved' {
        $state = Get-State
        $state.matches[0].title -eq 'Carried over' -and $state.matches[0].players[0].name -eq 'Kofi' -and $state.matches[0].players[0].life -eq 13
    }
    $null = Invoke-WebRequest -UseBasicParsing -TimeoutSec 3 -Method Post -ContentType 'application/json' -Body '{"player": 1, "delta": -3}' http://127.0.0.1:8080/api/match/1/adjust
    Stop-App
    Start-Process "shell:AppsFolder\$($package.PackageFamilyName)!App"
    Check 'its changes are still there after a restart' { (Wait-Server) -and (Get-State).matches[0].players[0].life -eq 10 }
    Stop-App
    Remove-AppxPackage -Package $package.PackageFullName
    Check 'removing the package removes it and its firewall rule' {
        -not (Get-AppxPackage -Name $package.Name) -and -not (Get-NetFirewallApplicationFilter | Where-Object { $_.Program -eq $packaged })
    }
}

Note ''
Note $(if ($script:failed) { "$($script:failed) check(s) failed" } else { 'All checks passed' })
$results | Set-Content "$out\results.txt"
if ($script:failed) { exit 1 }
