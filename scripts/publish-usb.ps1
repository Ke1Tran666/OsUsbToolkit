param(
    [string]$OutputDir = "$PSScriptRoot\..\dist\OSUSB_Tools"
)

$ErrorActionPreference = "Stop"
$RootDir = Resolve-Path "$PSScriptRoot\.."

Write-Host "=== OS USB Toolkit - Build & Package for USB ===" -ForegroundColor Cyan
Write-Host "Root:   $RootDir"
Write-Host "Output: $OutputDir"

if (Test-Path $OutputDir) {
    Remove-Item -Recurse -Force $OutputDir
}
New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null
New-Item -ItemType Directory -Path "$OutputDir\catalogs" -Force | Out-Null
New-Item -ItemType Directory -Path "$OutputDir\drivers_offline\network" -Force | Out-Null
New-Item -ItemType Directory -Path "$OutputDir\drivers_offline\sdio" -Force | Out-Null
New-Item -ItemType Directory -Path "$OutputDir\apps_offline" -Force | Out-Null
New-Item -ItemType Directory -Path "$OutputDir\linux" -Force | Out-Null

Write-Host "`n[1/3] Publishing WPF Desktop App (self-contained win-x64)..." -ForegroundColor Yellow
dotnet publish "$RootDir\src\OsUsbToolkit.App\OsUsbToolkit.App.csproj" `
    -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -o "$OutputDir"

Write-Host "`n[2/3] Publishing WinPE Console Helper (self-contained win-x64)..." -ForegroundColor Yellow
dotnet publish "$RootDir\src\OsUsbToolkit.WinPE\OsUsbToolkit.WinPE.csproj" `
    -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -o "$OutputDir"

Write-Host "`n[3/3] Copying catalogs and Linux post-install script..." -ForegroundColor Yellow
Copy-Item "$RootDir\src\OsUsbToolkit.Core\Assets\os_profiles.json" "$OutputDir\catalogs\os_profiles.json" -Force
Copy-Item "$RootDir\src\OsUsbToolkit.Core\Assets\apps_catalog.json" "$OutputDir\catalogs\apps_catalog.json" -Force
Copy-Item "$RootDir\src\OsUsbToolkit.Core\Assets\iso_catalog.json" "$OutputDir\catalogs\iso_catalog.json" -Force
Copy-Item "$RootDir\src\OsUsbToolkit.Core\Assets\linux_post_install.sh" "$OutputDir\linux\post_install.sh" -Force

$marker = @{
    toolkitName = "OS USB Toolkit"
    version     = "1.0.0"
    createdUtc  = (Get-Date).ToUniversalTime().ToString("o")
} | ConvertTo-Json
Set-Content -Path "$OutputDir\OSUSB_MARKER.json" -Value $marker -Encoding UTF8

Write-Host "`n[DONE] USB package ready at: $OutputDir" -ForegroundColor Green
