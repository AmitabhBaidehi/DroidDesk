# Uninstall DroidDesk Windows Service
param(
    [string]$InstallDir = "$env:ProgramFiles\DroidDesk\Agent",
    [switch]$PurgeData
)

$serviceName = "DroidDeskAgent"
if (Get-Service -Name $serviceName -ErrorAction SilentlyContinue) {
    Stop-Service -Name $serviceName -Force -ErrorAction SilentlyContinue
    sc.exe delete $serviceName | Out-Null
}

if ($PurgeData -and (Test-Path $InstallDir)) {
    Remove-Item -Path $InstallDir -Recurse -Force
}

Write-Host "$serviceName uninstalled."
