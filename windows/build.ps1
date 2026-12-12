<#
  MOG derleme + paketleme betiği (Windows, PowerShell 5.1+).
  Gereksinimler: .NET 8 SDK; kurulum paketi için Inno Setup 6 (ISCC.exe PATH'te veya varsayılan konumda).
  Kullanım:   .\build.ps1 [-Version 1.0.0] [-SkipInstaller]
#>
param(
  [string]$Version = "1.0.0",
  [switch]$SkipInstaller
)
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$pub  = Join-Path $root "publish"
if (Test-Path $pub) { Remove-Item $pub -Recurse -Force }

Write-Host "==> MOG.exe (self-contained, tek dosya, x64)"
dotnet publish "$root\src\MOG\MOG.csproj" -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
  -p:Version=$Version -p:AssemblyVersion="$Version.0" -p:FileVersion="$Version.0" -o $pub
if ($LASTEXITCODE -ne 0) { throw "MOG yayınlanamadı" }

Write-Host "==> MOG.Watchdog.exe (bağımsız kurtarma süreci, küçük)"
dotnet publish "$root\src\MOG.Watchdog\MOG.Watchdog.csproj" -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:PublishTrimmed=true -p:EnableCompressionInSingleFile=true -p:Version=$Version -o $pub
if ($LASTEXITCODE -ne 0) { throw "Watchdog yayınlanamadı" }

Get-ChildItem $pub -Filter *.pdb | Remove-Item -Force

if (-not $SkipInstaller) {
  $iscc = (Get-Command ISCC.exe -ErrorAction SilentlyContinue).Source
  if (-not $iscc) { $iscc = "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" }
  if (-not (Test-Path $iscc)) { throw "Inno Setup 6 bulunamadı (ISCC.exe). https://jrsoftware.org/isinfo.php" }
  Write-Host "==> Setup.exe (Inno Setup)"
  & $iscc "/DMyVersion=$Version" "$root\installer\MOG.iss"
  if ($LASTEXITCODE -ne 0) { throw "Inno Setup başarısız" }
  Write-Host "Hazır: $root\dist\MOG-Setup-$Version.exe"
}
Compress-Archive -Path "$pub\*" -DestinationPath "$root\dist\MOG-portable-$Version.zip" -Force -ErrorAction SilentlyContinue
Write-Host "Tamam."
