# Install or Upgrade DroidDesk Windows Service
param(
    [string]$InstallDir = "$env:ProgramFiles\DroidDesk\Agent",
    [string]$SourceDir = "artifacts/release/windows-agent"
)

$ErrorActionPreference = "Stop"
$serviceName = "DroidDeskAgent"
$serviceExe = Join-Path $InstallDir "DroidDesk.Windows.Service.exe"

if (Get-Service -Name $serviceName -ErrorAction SilentlyContinue) {
    Write-Host "Stopping existing $serviceName for upgrade..."
    Stop-Service -Name $serviceName -Force
}

New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null
Copy-Item -Path "$SourceDir\*" -Destination $InstallDir -Recurse -Force

if (-not (Get-Service -Name $serviceName -ErrorAction SilentlyContinue)) {
    New-Service -Name $serviceName -BinaryPathName "`"$serviceExe`"" -DisplayName "DroidDesk Agent" -StartupType Automatic
}

sc.exe failure $serviceName reset= 86400 actions= restart/5000/restart/10000/restart/30000 | Out-Null
Start-Service -Name $serviceName
Write-Host "$serviceName installed and started from $InstallDir."
