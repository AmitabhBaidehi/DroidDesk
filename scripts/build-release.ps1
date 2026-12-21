# DroidDesk Release Build & Checksum Script
param(
    [string]$Version = "0.1.0",
    [string]$Configuration = "Release",
    [string]$OutputRoot = "artifacts/release"
)

$ErrorActionPreference = "Stop"
New-Item -ItemType Directory -Force -Path $OutputRoot | Out-Null

Write-Host "Publishing Windows Agent (Service + SessionAgent)..."
dotnet publish src/Windows/DroidDesk.Windows.Service/DroidDesk.Windows.Service.csproj -c $Configuration -r win-x64 --self-contained false -o "$OutputRoot/windows-agent"
dotnet publish src/Windows/DroidDesk.Windows.SessionAgent/DroidDesk.Windows.SessionAgent.csproj -c $Configuration -r win-x64 --self-contained false -o "$OutputRoot/windows-agent"

Write-Host "Publishing Windows Companion..."
dotnet publish src/Windows/DroidDesk.Windows.Companion/DroidDesk.Windows.Companion.csproj -c $Configuration -r win-x64 --self-contained false -o "$OutputRoot/windows-companion"

Write-Host "Publishing Server API..."
dotnet publish src/Server/DroidDesk.Server.Api/DroidDesk.Server.Api.csproj -c $Configuration -o "$OutputRoot/server-api"

Write-Host "Generating SHA-256 checksums..."
Get-ChildItem -Path $OutputRoot -Recurse -File | ForEach-Object {
    $hash = (Get-FileHash $_.FullName -Algorithm SHA256).Hash
    "$hash  $($_.FullName.Replace((Resolve-Path $OutputRoot).Path + '\', ''))"
} | Set-Content "$OutputRoot/SHA256SUMS.txt"

Write-Host "Release artifacts written to $OutputRoot (v$Version)."
