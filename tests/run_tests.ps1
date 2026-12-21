$ErrorActionPreference = "Stop"

$TestsDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$RootDir = Split-Path -Parent $TestsDir
$CoreDir = Join-Path $RootDir "src\core"
$WpfDir = Join-Path $RootDir "src\wpf"
$FwDir = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319"
$CscPath = Join-Path $FwDir "csc.exe"
$RunnerExe = Join-Path $TestsDir "TestRunner.exe"

$CoreFiles = Get-ChildItem -LiteralPath $CoreDir -Filter "*.cs" | Sort-Object Name | ForEach-Object { $_.FullName }
$WpfFiles = Get-ChildItem -LiteralPath $WpfDir -Filter "*.cs" |
    Where-Object { $_.Name -ne "Program.cs" -and $_.Name -ne "AssemblyInfo.cs" } |
    Sort-Object Name |
    ForEach-Object { $_.FullName }

$TestFile = Join-Path $TestsDir "TestRunner.cs"
$AllCs = @($CoreFiles) + @($WpfFiles) + @($TestFile)

Write-Host "[1/2] Компиляция C# автотестов (x64, C# 5.0, /warnaserror+)..." -ForegroundColor Cyan
$CscArgs = @(
    "/nologo",
    "/target:exe",
    "/platform:x64",
    "/optimize+",
    "/warn:4",
    "/warnaserror+",
    "/codepage:65001",
    "/r:$FwDir\WPF\PresentationFramework.dll",
    "/r:$FwDir\WPF\PresentationCore.dll",
    "/r:$FwDir\WPF\WindowsBase.dll",
    "/r:$FwDir\System.Xaml.dll",
    "/r:$FwDir\System.Core.dll",
    "/out:$RunnerExe"
) + $AllCs

& $CscPath @CscArgs
if ($LASTEXITCODE -ne 0) {
    throw "Ошибка компиляции автотестов (код $LASTEXITCODE)."
}

Write-Host "[2/2] Запуск 16 автотестов..." -ForegroundColor Cyan
& $RunnerExe
$exitCode = $LASTEXITCODE
Remove-Item -LiteralPath $RunnerExe -Force -ErrorAction SilentlyContinue
if ($exitCode -ne 0) {
    throw "Автотесты завершились с ошибками (код $exitCode)."
}
