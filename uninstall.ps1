param(
    [switch]$RemoveState
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$appExe = Join-Path $root 'dist\ProfileLock.exe'

Get-Process -Name 'ProfileLock','ProfileLock.Tray','ProfileLock.NativeHost' -ErrorAction SilentlyContinue |
    Stop-Process -Force -ErrorAction SilentlyContinue

if (Test-Path $appExe) {
    Start-Process -FilePath $appExe -ArgumentList '--uninstall' -Wait
} else {
    foreach ($sub in @(
        'HKCU:\Software\Google\Chrome\NativeMessagingHosts\com.wyatt.profilelock',
        'HKCU:\Software\Microsoft\Edge\NativeMessagingHosts\com.wyatt.profilelock',
        'HKCU:\Software\BraveSoftware\Brave-Browser\NativeMessagingHosts\com.wyatt.profilelock',
        'HKCU:\Software\Chromium\NativeMessagingHosts\com.wyatt.profilelock'
    )) {
        if (Test-Path $sub) { Remove-Item -Path $sub -Recurse -Force }
    }
    Remove-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'ProfileLock' -ErrorAction SilentlyContinue
    Remove-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'ProfileLockTray' -ErrorAction SilentlyContinue
}

if ($RemoveState) {
    $dataDir = Join-Path $env:LOCALAPPDATA 'ProfileLock'
    if (Test-Path $dataDir) {
        Remove-Item -Path $dataDir -Recurse -Force
    }
    Write-Host "Removed state directory: $dataDir" -ForegroundColor Yellow
}

Write-Host 'Da go cai dat ProfileLock sach se.' -ForegroundColor Green
