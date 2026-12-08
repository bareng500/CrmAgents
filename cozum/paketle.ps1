<#
.SYNOPSIS
  cozum\<CozumAdi>\src klasöründeki açılmış çözümü SolutionPackager ile zip paketine dönüştürür.

.EXAMPLE
  .\cozum\paketle.ps1 -CozumAdi SatisSureciIyilestirme
  .\cozum\paketle.ps1 -CozumAdi SatisSureciIyilestirme -PaketTipi Both
  .\cozum\paketle.ps1 -CozumAdi SatisSureciIyilestirme -SolutionPackagerYolu D:\araclar\SolutionPackager.exe

.NOTES
  SolutionPackager.exe, Microsoft.CrmSdk.CoreTools NuGet paketiyle gelir. Yol verilmezse depo kökündeki
  araclar\ klasöründe aranır. Kurmak için:
    nuget install Microsoft.CrmSdk.CoreTools -OutputDirectory araclar
  Alternatif (Power Platform CLI):  pac solution pack --zipfile ... --folder ... --packagetype Both
#>
param(
    [Parameter(Mandatory = $true)] [string] $CozumAdi,
    [ValidateSet("Unmanaged", "Managed", "Both")] [string] $PaketTipi = "Unmanaged",
    [string] $SolutionPackagerYolu
)

$ErrorActionPreference = "Stop"
$kok = Split-Path -Parent $PSScriptRoot

if (-not $SolutionPackagerYolu) {
    $araclar = Join-Path $kok "araclar"
    $exe = $null
    if (Test-Path $araclar) {
        $exe = Get-ChildItem $araclar -Recurse -Filter SolutionPackager.exe -ErrorAction SilentlyContinue |
               Sort-Object FullName -Descending | Select-Object -First 1
    }
    if (-not $exe) {
        throw "SolutionPackager.exe bulunamadı. 'nuget install Microsoft.CrmSdk.CoreTools -OutputDirectory araclar' çalıştırın veya -SolutionPackagerYolu verin."
    }
    $SolutionPackagerYolu = $exe.FullName
}

$kaynak  = Join-Path $PSScriptRoot "$CozumAdi\src"
$mapping = Join-Path $PSScriptRoot "$CozumAdi\mapping.xml"
$hedef   = Join-Path $PSScriptRoot "paketler\$CozumAdi.zip"

if (-not (Test-Path $kaynak)) { throw "Açılmış çözüm klasörü yok: $kaynak (önce cikar.ps1 çalıştırın)" }
New-Item -ItemType Directory -Force -Path (Split-Path $hedef) | Out-Null

$argumanlar = @("/action:Pack", "/zipfile:$hedef", "/folder:$kaynak", "/packagetype:$PaketTipi", "/errorlevel:Warning")
if (Test-Path $mapping) { $argumanlar += "/map:$mapping" }

Write-Host "SolutionPackager: $SolutionPackagerYolu" -ForegroundColor Cyan
& $SolutionPackagerYolu @argumanlar
if ($LASTEXITCODE -ne 0) { throw "SolutionPackager hata kodu: $LASTEXITCODE" }
Write-Host "Paket hazır: $hedef" -ForegroundColor Green
