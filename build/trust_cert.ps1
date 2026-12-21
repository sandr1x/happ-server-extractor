$ErrorActionPreference = "Stop"

$BuildDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$CerPath = Join-Path $BuildDir "HappServerExtractor_SelfSigned.cer"

if (-not (Test-Path -LiteralPath $CerPath)) {
    throw "Файл сертификата не найден: $CerPath. Сначала выполните build\build_and_sign.ps1."
}

Write-Host "Установка самоподписанного сертификата в доверенные хранилища текущего пользователя..." -ForegroundColor Cyan
Write-Host "Файл: $CerPath"
Write-Host "Хранилища: Cert:\CurrentUser\Root и Cert:\CurrentUser\TrustedPublisher"

$rootImport = Import-Certificate -FilePath $CerPath -CertStoreLocation "Cert:\CurrentUser\Root"
$pubImport = Import-Certificate -FilePath $CerPath -CertStoreLocation "Cert:\CurrentUser\TrustedPublisher"

Write-Host ("Установлено в Root:             {0}" -f $rootImport.Thumbprint) -ForegroundColor Green
Write-Host ("Установлено в TrustedPublisher: {0}" -f $pubImport.Thumbprint) -ForegroundColor Green
Write-Host "Готово! Теперь Windows будет доверять локально подписанному HappServerExtractor.exe." -ForegroundColor Green
