# Verification script for DroidDesk .NET solution
$ErrorActionPreference = "Stop"

Write-Host "Restoring .NET solution..."
dotnet restore

Write-Host "Building .NET solution..."
dotnet build --no-restore

Write-Host "Running .NET tests..."
dotnet test --no-build --verbosity normal
