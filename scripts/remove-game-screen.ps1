#Requires -Version 5.1
<#
    Gives this PC its normal Windows desktop back, for every Windows account on it. The ClubControl uninstaller runs this before
    it deletes any file: a "Shell" value that points to a deleted program would mean a black screen at the next logon.

    By hand (for example after the client folder was deleted without the uninstaller), as administrator:
      powershell -ExecutionPolicy Bypass -File remove-game-screen.ps1
    Then restart the PC.

    If the game screen is still ticked for this PC on the server and the client is still installed, the client turns it on again:
    take the tick away there first.

    Touches only values that start ClubControl.Shell.exe. Never the machine-wide (HKLM) Shell value, and it never ends explorer.exe.
#>

# Not "Stop": one account that cannot be read must not keep the others from getting their desktop back.
$ErrorActionPreference = 'Continue'
$winlogon = 'Software\Microsoft\Windows NT\CurrentVersion\Winlogon'
$failed = $false

function Remove-ShellValue([string]$Hive, [string]$Account) {
    # reg.exe instead of the registry provider: PowerShell would keep the loaded file open and it could not be unloaded again.
    $found = & reg.exe query "$Hive\$winlogon" /v Shell 2>$null | Out-String
    if ($found -notlike '*ClubControl.Shell.exe*') { return }

    & reg.exe delete "$Hive\$winlogon" /v Shell /f *> $null
    if ($LASTEXITCODE -eq 0) { Write-Host "Normal desktop restored for $Account" }
    else {
        Write-Host "FAILED for $Account (run this as administrator)"
        $script:failed = $true
    }
}

$profiles = Get-ChildItem 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList' |
    Where-Object { $_.PSChildName -like 'S-1-5-21-*' -or $_.PSChildName -like 'S-1-12-1-*' }

foreach ($item in $profiles) {
    $sid = $item.PSChildName
    $folder = $item.GetValue('ProfileImagePath')

    if (Test-Path "Registry::HKEY_USERS\$sid") {
        Remove-ShellValue "HKU\$sid" $folder
        continue
    }

    # This account is not logged on, so its settings are still only a file. Load it for a moment.
    $file = Join-Path $folder 'NTUSER.DAT'
    if (-not (Test-Path -LiteralPath $file)) { continue }
    & reg.exe load 'HKU\ClubControlTemp' $file *> $null
    if ($LASTEXITCODE -ne 0) {
        Write-Host "Could not open the settings of $folder"
        $failed = $true
        continue
    }
    Remove-ShellValue 'HKU\ClubControlTemp' $folder
    & reg.exe unload 'HKU\ClubControlTemp' *> $null
}

Unregister-ScheduledTask -TaskName 'ClubControl Game Screen' -Confirm:$false -ErrorAction SilentlyContinue

if ($failed) { exit 1 }
Write-Host 'Done. Restart the PC.'
exit 0
