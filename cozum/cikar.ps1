<#
.SYNOPSIS
  CRM'den dışa aktarılmış çözüm zip'ini SolutionPackager ile cozum\<CozumAdi>\src klasörüne açar
  (kaynak kontrolüne alınabilir XML dosyaları).

.EXAMPLE
  .\cozum\cikar.ps1 -CozumAdi SatisSureciIyilestirme
  .\cozum\cikar.ps1 -CozumAdi SatisSureciIyilestirme -ZipDosyasi C:\indirilenler\SatisSureciIyilestirme_1_0_0_0.zip
#>
param(
    [Parameter(Mandatory = $true)] [string] $CozumAdi,
    [string] $ZipDosyasi,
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

if (-not $ZipDosyasi) { $ZipDosyasi = Join-Path $PSScriptRoot "paketler\$CozumAdi.zip" }
if (-not (Test-Path $ZipDosyasi)) { throw "Zip bulunamadı: $ZipDosyasi" }

$hedef   = Join-Path $PSScriptRoot "$CozumAdi\src"
$mapping = Join-Path $PSScriptRoot "$CozumAdi\mapping.xml"

$argumanlar = @("/action:Extract", "/zipfile:$ZipDosyasi", "/folder:$hedef", "/packagetype:Unmanaged",
                "/allowWrite:Yes", "/allowDelete:Yes", "/clobber", "/errorlevel:Warning")
if (Test-Path $mapping) { $argumanlar += "/map:$mapping" }

& $SolutionPackagerYolu @argumanlar
if ($LASTEXITCODE -ne 0) { throw "SolutionPackager hata kodu: $LASTEXITCODE" }
Write-Host "Çözüm açıldı: $hedef" -ForegroundColor Green
