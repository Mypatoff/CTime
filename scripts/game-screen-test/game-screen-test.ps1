<#
.SYNOPSIS
    One-PC test for the planned "game screen": can Windows 11 run without explorer.exe for this
    account, and do the games still start then? Changes nothing permanently.

.DESCRIPTION
    Double-click game-screen-test.bat while logged in as the account the players use.

    1. Without parameters: shows what kind of account this is, asks for a YES, sets the Shell value
       of THIS account only (HKCU, never the whole machine) to this script and restarts the PC.
    2. After the restart Windows starts this script instead of explorer.exe (-AsShell). The very
       first thing it does is remove the Shell value again, so the next restart always brings the
       normal desktop back. Then it shows a list of the desktop shortcuts: start a game,
       close it again, press "Works" or "Does not work".
    3. "Finish" restarts the PC. The result is on the desktop: game-screen-test.txt

    Black screen after the restart (the script could not start at all)? Press Ctrl+Alt+Del, Task
    Manager, "Run new task", and type:   C:\Users\Public\undo.bat

    Plain ASCII on purpose: Windows PowerShell 5.1 reads a script without a BOM as ANSI.
#>
param([switch]$AsShell)

$ErrorActionPreference = 'Stop'

$ShellKey = 'HKCU:\Software\Microsoft\Windows NT\CurrentVersion\Winlogon'
$TestDir = Join-Path $env:LOCALAPPDATA 'ClubControlTest'
$UndoFile = 'C:\Users\Public\undo.bat'
$ReportFile = Join-Path ([Environment]::GetFolderPath('Desktop')) 'game-screen-test.txt'

function Write-Report([string]$Text) {
    $line = '{0:yyyy-MM-dd HH:mm:ss}  {1}' -f (Get-Date), $Text
    Write-Host $line
    Add-Content -Path $ReportFile -Value $line -Encoding UTF8
}

function Get-AccountFacts {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $isElevated = (New-Object Security.Principal.WindowsPrincipal $identity).IsInRole(
        [Security.Principal.WindowsBuiltInRole]::Administrator)
    # Lists the Administrators group even when UAC has switched it off for this program.
    $isAdminAccount = [bool]((& whoami.exe /groups) -match 'S-1-5-32-544')
    $system = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System'

    [pscustomobject]@{
        Windows      = (Get-CimInstance Win32_OperatingSystem).Caption + ', build ' + [Environment]::OSVersion.Version.Build
        Account      = $identity.Name
        AdminAccount = $isAdminAccount
        UacOn        = $system.EnableLUA -ne 0
        AdminRights  = $isElevated
    }
}

function Write-Facts($Facts) {
    Write-Report "Windows: $($Facts.Windows)"
    Write-Report "Account: $($Facts.Account), admin account: $($Facts.AdminAccount), UAC on: $($Facts.UacOn)"
    Write-Report "This program has full admin rights right now: $($Facts.AdminRights)"
}

# ---------------------------------------------------------------- 1. set up, then restart

if (-not $AsShell) {
    $old = (Get-ItemProperty $ShellKey -ErrorAction SilentlyContinue).Shell
    if ($old -like '*game-screen-test.ps1*') {
        # The test removes the value as its first step, so finding it here means Windows never started it.
        Remove-ItemProperty -Path $ShellKey -Name Shell
        Write-Report 'RESULT the Shell value of this account works: False (Windows started the normal desktop anyway)'
        Write-Host 'The value is removed again. Send the report file on the desktop.'
        exit 1
    }
    if ($old) {
        Write-Host "This account already has its own Shell value: $old"
        Write-Host 'Nothing was changed. Remove it first (or ask), then run the test again.'
        exit 1
    }

    Write-Report '--- test prepared ---'
    Write-Facts (Get-AccountFacts)

    Write-Host ''
    Write-Host 'The PC will restart WITHOUT the Windows desktop, one time. You will see a test screen with your games.'
    Write-Host 'If ClubControl locks the PC, unlock it as usual (Ctrl+Shift+F12) or start a session on it.'
    Write-Host 'Any later restart brings the normal desktop back.'
    Write-Host ''
    Write-Host 'If you only get a black screen: Ctrl+Alt+Del > Task Manager > Run new task, and type'
    Write-Host "    $UndoFile"
    Write-Host 'Write that down or take a photo now.'
    Write-Host ''
    if ((Read-Host 'Close your programs, then type YES to restart') -ne 'YES') {
        Write-Report 'Cancelled, nothing was changed.'
        exit 0
    }

    # A copy on this disk, because the test may have been started from a USB stick.
    New-Item -ItemType Directory -Force -Path $TestDir | Out-Null
    $copy = Join-Path $TestDir 'game-screen-test.ps1'
    if ($PSCommandPath -ne $copy) { Copy-Item $PSCommandPath $copy -Force }

    # The way back exists before anything is changed.
    Set-Content -Path $UndoFile -Encoding ASCII -Value @(
        '@echo off'
        'reg delete "HKCU\Software\Microsoft\Windows NT\CurrentVersion\Winlogon" /v Shell /f'
        'shutdown /r /t 3'
    )

    if (-not (Test-Path $ShellKey)) { New-Item -Path $ShellKey -Force | Out-Null }
    $powershell = Join-Path $env:WINDIR 'System32\WindowsPowerShell\v1.0\powershell.exe'
    $value = "$powershell -NoProfile -STA -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$copy`" -AsShell"
    Set-ItemProperty -Path $ShellKey -Name Shell -Value $value -Type String

    Write-Report 'Shell value set, restarting.'
    & shutdown.exe /r /t 3
    exit 0
}

# ---------------------------------------------------------------- 2. running instead of explorer.exe

# First of all, before anything can go wrong: the next restart is a normal one again.
Remove-ItemProperty -Path $ShellKey -Name Shell -ErrorAction SilentlyContinue
if ((Get-ItemProperty $ShellKey -ErrorAction SilentlyContinue).Shell) {
    Write-Report "PROBLEM: the Shell value could not be removed. Run $UndoFile to get the normal desktop back."
}

Add-Type -AssemblyName System.Windows.Forms, System.Drawing
[System.Windows.Forms.Application]::EnableVisualStyles()

try {
    $me = Get-CimInstance Win32_Process -Filter "ProcessId = $PID"
    $parent = Get-Process -Id $me.ParentProcessId -ErrorAction SilentlyContinue
    $explorers = @(Get-Process explorer -ErrorAction SilentlyContinue | Where-Object { $_.SessionId -eq (Get-Process -Id $PID).SessionId })
    Write-Report '--- running as the shell ---'
    Write-Report "RESULT the Shell value of this account works: True (started by: $($parent.ProcessName))"
    Write-Report "explorer.exe is running: $($explorers.Count -gt 0)"
    Write-Facts (Get-AccountFacts)
}
catch { Write-Report "Could not collect the facts: $_" }

$form = New-Object System.Windows.Forms.Form
$form.Text = 'Game screen test'
$form.FormBorderStyle = 'None'
$form.WindowState = 'Maximized'
$form.BackColor = [System.Drawing.Color]::FromArgb(20, 26, 46)
$form.ForeColor = [System.Drawing.Color]::White
$form.Font = New-Object System.Drawing.Font('Segoe UI', 11)

$list = New-Object System.Windows.Forms.FlowLayoutPanel
$list.Dock = 'Fill'
$list.FlowDirection = 'TopDown'
$list.WrapContents = $false
$list.AutoScroll = $true
$list.Padding = New-Object System.Windows.Forms.Padding(24)

$title = New-Object System.Windows.Forms.Label
$title.AutoSize = $true
$title.Text = "Game screen test: no explorer.exe. Start a game, look if it runs well, then close it (or try Alt+Tab) and press Works or Does not work.`r`n" +
    'Try Steam, one Steam game, CS 1.6, and FACEIT if your players use it.'
$list.Controls.Add($title)

function New-TestButton([string]$Text, [int]$Width, [scriptblock]$OnClick, $Tag) {
    $button = New-Object System.Windows.Forms.Button
    $button.Text = $Text
    $button.Width = $Width
    $button.Height = 34
    $button.FlatStyle = 'Flat'
    $button.Tag = $Tag
    $button.Add_Click($OnClick)
    $button
}

function Add-ProgramRow([string]$Name, [string]$Path) {
    $row = New-Object System.Windows.Forms.FlowLayoutPanel
    $row.AutoSize = $true
    $row.WrapContents = $false
    $tag = [pscustomobject]@{ Name = $Name; Path = $Path }

    $row.Controls.Add((New-TestButton "Start: $Name" 420 {
        $item = $this.Tag
        try {
            $start = @{ FilePath = $item.Path }
            # Old games load files next to their exe; a shortcut knows its own start folder.
            if ($item.Path -like '*.exe') { $start.WorkingDirectory = Split-Path $item.Path }
            Start-Process @start
            Write-Report "Started: $($item.Name)"
        }
        catch { Write-Report "RESULT $($item.Name): Windows could not start it ($_)" }
    } $tag))
    $row.Controls.Add((New-TestButton 'Works' 110 {
        Write-Report "RESULT $($this.Tag.Name): works"
        $this.BackColor = [System.Drawing.Color]::SeaGreen
    } $tag))
    $row.Controls.Add((New-TestButton 'Does not work' 150 {
        Write-Report "RESULT $($this.Tag.Name): DOES NOT WORK"
        $this.BackColor = [System.Drawing.Color]::Firebrick
    } $tag))
    $list.Controls.Add($row)
}

$desktops = [Environment]::GetFolderPath('Desktop'), [Environment]::GetFolderPath('CommonDesktopDirectory')
Get-ChildItem -Path $desktops -File -ErrorAction SilentlyContinue |
    Where-Object { $_.Extension -in '.lnk', '.url', '.exe' } |
    Sort-Object BaseName |
    ForEach-Object { Add-ProgramRow $_.BaseName $_.FullName }

# Expected: this one does not open without explorer. If it does, the blocking has to close it.
Add-ProgramRow 'Windows Settings' 'ms-settings:'

$bottom = New-Object System.Windows.Forms.FlowLayoutPanel
$bottom.Dock = 'Bottom'
$bottom.Height = 60
$bottom.Padding = New-Object System.Windows.Forms.Padding(24, 8, 24, 8)
$bottom.Controls.Add((New-TestButton 'Add a program...' 180 {
    $dialog = New-Object System.Windows.Forms.OpenFileDialog
    $dialog.Filter = 'Programs|*.exe;*.lnk;*.url'
    $dialog.DereferenceLinks = $false
    if ($dialog.ShowDialog() -eq 'OK') {
        Add-ProgramRow ([IO.Path]::GetFileNameWithoutExtension($dialog.FileName)) $dialog.FileName
    }
} $null))
$bottom.Controls.Add((New-TestButton 'Finish: restart to the normal desktop' 320 {
    Write-Report '--- finished, restarting to the normal desktop ---'
    if (-not (Get-ItemProperty $ShellKey -ErrorAction SilentlyContinue).Shell) {
        Remove-Item $UndoFile -ErrorAction SilentlyContinue
    }
    & shutdown.exe /r /t 0
} $null))

$form.Controls.Add($list)
$form.Controls.Add($bottom)
# Closing the window would leave an empty black screen, so only "Finish" (or a shutdown) ends it.
$form.Add_FormClosing({ if ($_.CloseReason -eq 'UserClosing') { $_.Cancel = $true } })

[System.Windows.Forms.Application]::Run($form)
