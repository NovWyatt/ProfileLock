param(
    [switch]$NoAutoStart,
    [switch]$NoLaunch
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$distDir = Join-Path $root 'dist'
$appProj = Join-Path $root 'companion\ProfileLock.Tray\ProfileLock.Tray.csproj'

# Stop any running old or current instances cleanly.
Get-Process -Name 'ProfileLock','ProfileLock.Tray','ProfileLock.NativeHost' -ErrorAction SilentlyContinue |
    Stop-Process -Force -ErrorAction SilentlyContinue

$legacyCompanionDir = Join-Path $distDir 'companion'
if (Test-Path $legacyCompanionDir) {
    Remove-Item -Path $legacyCompanionDir -Recurse -Force
}

Write-Host '[1/3] Publishing standalone single-file ProfileLock.exe (win-x64 Release)...' -ForegroundColor Cyan
dotnet publish $appProj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=none -o $distDir --nologo
if ($LASTEXITCODE -ne 0) { throw "Publish ProfileLock failed with exit code $LASTEXITCODE" }

$appExe = Join-Path $distDir 'ProfileLock.exe'
if (-not (Test-Path $appExe)) {
    throw "Missing built executable: $appExe"
}

Write-Host '[2/3] Cleaning up legacy Extension/NativeHost registry keys...' -ForegroundColor Cyan
Start-Process -FilePath $appExe -ArgumentList '--cleanup-legacy' -Wait

$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
Remove-ItemProperty -Path $runKey -Name 'ProfileLockTray' -ErrorAction SilentlyContinue
if (-not $NoAutoStart) {
    Set-ItemProperty -Path $runKey -Name 'ProfileLock' -Value "`"$appExe`""
    Write-Host 'Enabled Windows startup entry (HKCU\...\Run\ProfileLock).' -ForegroundColor Green
}

if (-not $NoLaunch) {
    Write-Host '[3/3] Starting ProfileLock.exe...' -ForegroundColor Cyan
    Start-Process -FilePath $appExe
}

Write-Host ''
Write-Host '=== CAI DAT PROFILELOCK HOAN TAT ===' -ForegroundColor Green
Write-Host "File ung dung duy nhat: $appExe" -ForegroundColor Yellow
Write-Host '1. Mo Brave / Chrome / Edge tai profile ban muon bao ve.'
Write-Host '2. Trong cua so ProfileLock, bam "+ Them Profile trinh duyet dang mo" -> chon profile -> dat mat khau.'
Write-Host '3. Nhan Ctrl+Alt+L (hoac khoa may Win+L) de khoa; nguoi khac van dung duoc che do Khach hoac Profile khac.'
