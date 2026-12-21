param(
    [string]$SignToolPath = "",
    [switch]$SkipSign
)

$ErrorActionPreference = "Stop"

$BuildDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$RootDir = Split-Path -Parent $BuildDir
$SrcDir = Join-Path $RootDir "src"
$CoreDir = Join-Path $SrcDir "core"
$WpfDir = Join-Path $SrcDir "wpf"
$AssetsDir = Join-Path $RootDir "assets"
$FontsDir = Join-Path $AssetsDir "fonts"
$IconsDir = Join-Path $AssetsDir "icons"
$IconPath = Join-Path $BuildDir "app.ico"
$ExePath = Join-Path $RootDir "HappServerExtractor.exe"
$CerPath = Join-Path $BuildDir "HappServerExtractor_SelfSigned.cer"
$FwDir = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319"
$CscPath = Join-Path $FwDir "csc.exe"
$CertSubject = "CN=Happ Server Extractor Local Signer"

function Resolve-SignTool {
    param([string]$ExplicitPath)
    if ($ExplicitPath -and (Test-Path -LiteralPath $ExplicitPath)) {
        return $ExplicitPath
    }
    if ($env:SIGNTOOL_PATH -and (Test-Path -LiteralPath $env:SIGNTOOL_PATH)) {
        return $env:SIGNTOOL_PATH
    }
    $cmd = Get-Command signtool.exe -ErrorAction SilentlyContinue
    if ($cmd) {
        return $cmd.Source
    }
    $kitRoots = @(
        (Join-Path ${env:ProgramFiles(x86)} "Windows Kits\10\bin"),
        (Join-Path $env:ProgramFiles "Windows Kits\10\bin"),
        (Join-Path ${env:ProgramFiles(x86)} "Windows Kits\8.1\bin\x64")
    )
    foreach ($root in $kitRoots) {
        if ($root -and (Test-Path -LiteralPath $root)) {
            $found = Get-ChildItem -LiteralPath $root -Filter "signtool.exe" -Recurse -ErrorAction SilentlyContinue |
                Where-Object { $_.FullName -like "*\x64\signtool.exe" } |
                Sort-Object FullName -Descending |
                Select-Object -First 1
            if ($found) {
                return $found.FullName
            }
        }
    }
    return $null
}

Write-Host "[1/5] Проверка ресурсов и multi-DPI иконки app.ico..." -ForegroundColor Cyan
if (-not (Test-Path -LiteralPath $IconPath)) {
    throw "Иконка build\app.ico не найдена: $IconPath"
}
if (-not (Test-Path -LiteralPath $CscPath)) {
    throw "Компилятор csc.exe не найден: $CscPath"
}

$EmbeddedResources = @(
    @{ Path = (Join-Path $FontsDir "Geist-Regular.ttf"); Name = "Geist-Regular.ttf" },
    @{ Path = (Join-Path $FontsDir "Geist-Medium.ttf"); Name = "Geist-Medium.ttf" },
    @{ Path = (Join-Path $FontsDir "Geist-SemiBold.ttf"); Name = "Geist-SemiBold.ttf" },
    @{ Path = (Join-Path $FontsDir "Geist-Bold.ttf"); Name = "Geist-Bold.ttf" },
    @{ Path = (Join-Path $FontsDir "GeistMono-Regular.ttf"); Name = "GeistMono-Regular.ttf" },
    @{ Path = (Join-Path $FontsDir "GeistMono-Medium.ttf"); Name = "GeistMono-Medium.ttf" },
    @{ Path = (Join-Path $FontsDir "GeistMono-SemiBold.ttf"); Name = "GeistMono-SemiBold.ttf" },
    @{ Path = (Join-Path $IconsDir "logo_dark.png"); Name = "logo_dark.png" },
    @{ Path = (Join-Path $IconsDir "logo_light.png"); Name = "logo_light.png" },
    @{ Path = $IconPath; Name = "app.ico" }
)

$ResArgs = @()
foreach ($res in $EmbeddedResources) {
    if (-not (Test-Path -LiteralPath $res.Path)) {
        throw "Не найден ресурс для встраивания: $($res.Path)"
    }
    $ResArgs += ("/resource:{0},{1}" -f $res.Path, $res.Name)
}

$CoreFiles = Get-ChildItem -LiteralPath $CoreDir -Filter "*.cs" | Sort-Object Name | ForEach-Object { $_.FullName }
$WpfFiles = Get-ChildItem -LiteralPath $WpfDir -Filter "*.cs" | Sort-Object Name | ForEach-Object { $_.FullName }
$CsFiles = @($CoreFiles) + @($WpfFiles)
if ($CsFiles.Count -eq 0) {
    throw "Не найдены исходные C# файлы в $SrcDir"
}

Write-Host "[2/5] Компиляция standalone HappServerExtractor.exe (Pure C# 5.0, x64 WinExe, встроенные шрифты и иконки)..." -ForegroundColor Cyan
$CscArgs = @(
    "/nologo",
    "/target:winexe",
    "/platform:x64",
    "/optimize+",
    "/warn:4",
    "/warnaserror+",
    "/codepage:65001",
    "/win32icon:$IconPath",
    "/r:$FwDir\WPF\PresentationFramework.dll",
    "/r:$FwDir\WPF\PresentationCore.dll",
    "/r:$FwDir\WPF\WindowsBase.dll",
    "/r:$FwDir\System.Xaml.dll",
    "/r:$FwDir\System.Core.dll",
    "/out:$ExePath"
) + $ResArgs + $CsFiles

& $CscPath @CscArgs
if ($LASTEXITCODE -ne 0) {
    throw "Ошибка компиляции csc.exe (код $LASTEXITCODE)."
}

$resolvedSignTool = if ($SkipSign) { $null } else { Resolve-SignTool -ExplicitPath $SignToolPath }

if ($SkipSign -or -not $resolvedSignTool) {
    if ($SkipSign) {
        Write-Host "[3/5] Подпись пропущена (-SkipSign)." -ForegroundColor Yellow
    } else {
        Write-Host "[3/5] signtool.exe не найден в PATH/Windows SDK — сборка завершена без цифровой подписи." -ForegroundColor Yellow
        Write-Host "      Укажите -SignToolPath <путь> или переменную окружения SIGNTOOL_PATH для SHA-256 подписи." -ForegroundColor DarkYellow
    }
} else {
    Write-Host "[3/5] Поиск или создание локального сертификата подписи..." -ForegroundColor Cyan
    $cert = Get-ChildItem -Path Cert:\CurrentUser\My -CodeSigningCert |
        Where-Object { $_.Subject -eq $CertSubject -and $_.HasPrivateKey -and $_.NotAfter -gt (Get-Date).AddDays(30) } |
        Sort-Object NotAfter -Descending |
        Select-Object -First 1

    if (-not $cert) {
        $cert = New-SelfSignedCertificate `
            -Type CodeSigningCert `
            -Subject $CertSubject `
            -FriendlyName "Happ Server Extractor Self-Signed Code Signing" `
            -CertStoreLocation "Cert:\CurrentUser\My" `
            -HashAlgorithm SHA256 `
            -KeyLength 2048 `
            -NotAfter (Get-Date).AddYears(5)
        Write-Host "Создан новый сертификат: $($cert.Thumbprint)" -ForegroundColor Green
    } else {
        Write-Host "Используется существующий сертификат: $($cert.Thumbprint)" -ForegroundColor Green
    }

    Export-Certificate -Cert $cert -FilePath $CerPath -Force | Out-Null
    Write-Host "Публичный сертификат экспортирован: $CerPath" -ForegroundColor Green

    Write-Host "[4/5] Подпись HappServerExtractor.exe через signtool.exe (SHA-256)..." -ForegroundColor Cyan
    & $resolvedSignTool sign /sha1 $cert.Thumbprint /fd SHA256 /d "Happ Server Extractor (Portable Standalone)" /v $ExePath
    if ($LASTEXITCODE -ne 0) {
        throw "Ошибка подписи signtool.exe (код $LASTEXITCODE)."
    }

    Write-Host "[5/5] Проверка Authenticode-подписи..." -ForegroundColor Cyan
    $sig = Get-AuthenticodeSignature -LiteralPath $ExePath
    $exeInfo = Get-Item -LiteralPath $ExePath
    Write-Host ("  Файл:       {0} ({1} байт)" -f $exeInfo.FullName, $exeInfo.Length)
    Write-Host ("  Subject:    {0}" -f $sig.SignerCertificate.Subject)
    Write-Host ("  Thumbprint: {0}" -f $sig.SignerCertificate.Thumbprint)
    Write-Host ("  HashAlg:    {0}" -f $sig.SignerCertificate.SignatureAlgorithm.FriendlyName)
    Write-Host ("  Статус:     {0} ({1})" -f $sig.Status, $sig.StatusMessage)
}

# Уведомляем Windows Shell об обновлении иконки EXE
try {
    Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class ShellIconNotify {
    [DllImport("shell32.dll")]
    public static extern void SHChangeNotify(int wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);
}
"@ -ErrorAction SilentlyContinue
    [ShellIconNotify]::SHChangeNotify(0x08000000, 0x0000, [IntPtr]::Zero, [IntPtr]::Zero)
    if (Test-Path "$env:SystemRoot\System32\ie4uinit.exe") {
        Start-Process -FilePath "$env:SystemRoot\System32\ie4uinit.exe" -ArgumentList "-show" -NoNewWindow -ErrorAction SilentlyContinue
    }
} catch {}

Write-Host ""
Write-Host "Готово! Standalone HappServerExtractor.exe собран (0 warnings, 0 errors, embedded Geist + icons)." -ForegroundColor Green
