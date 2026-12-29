$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$distDir = Join-Path $root "dist"
New-Item -ItemType Directory -Force -Path $distDir | Out-Null

$fw = Join-Path $env:SystemRoot "Microsoft.NET\Framework64\v4.0.30319"
$csc = Join-Path $fw "csc.exe"
if (-not (Test-Path $csc)) {
    throw "Built-in .NET Framework csc.exe not found at $csc"
}

$wpf = Join-Path $fw "WPF"
$outExe = Join-Path $distDir "Bubbly.exe"
$manifest = Join-Path $root "app.manifest"
$icon = Join-Path $root "Bubbly.ico"
$bubbleImg = Join-Path $root "image.png"
if (-not (Test-Path $bubbleImg)) {
    throw "Bubble image not found at $bubbleImg"
}

$sources = @(
    (Join-Path $root "src\AssemblyInfo.cs"),
    (Join-Path $root "src\NativeMethods.cs"),
    (Join-Path $root "src\AppConfig.cs"),
    (Join-Path $root "src\MessageHistory.cs"),
    (Join-Path $root "src\SoundEffects.cs"),
    (Join-Path $root "src\FirebaseModels.cs"),
    (Join-Path $root "src\FirebaseClient.cs"),
    (Join-Path $root "src\TrayService.cs"),
    (Join-Path $root "src\FloatingBannerWindow.cs"),
    (Join-Path $root "src\ReactionVisuals.cs"),
    (Join-Path $root "src\LiveReactionsWindow.cs"),
    (Join-Path $root "src\BubbleWindow.cs"),
    (Join-Path $root "src\ComposeWindow.cs"),
    (Join-Path $root "src\SettingsWindow.cs"),
    (Join-Path $root "src\Program.cs")
)

Write-Host "Building $outExe using $csc..."
& $csc `
    /nologo `
    /optimize+ `
    /target:winexe `
    /platform:anycpu `
    /win32manifest:"$manifest" `
    /win32icon:"$icon" `
    /resource:"$bubbleImg,Bubbly.bubble.png" `
    /out:"$outExe" `
    /r:"$wpf\PresentationCore.dll" `
    /r:"$wpf\PresentationFramework.dll" `
    /r:"$wpf\WindowsBase.dll" `
    /r:"$fw\System.Xaml.dll" `
    /r:"$fw\System.Net.Http.dll" `
    /r:"$fw\System.Web.Extensions.dll" `
    /r:"$fw\System.Windows.Forms.dll" `
    /r:"$fw\System.Drawing.dll" `
    $sources

if ($LASTEXITCODE -ne 0) {
    throw "Compilation failed with exit code $LASTEXITCODE"
}

$info = Get-Item $outExe
Write-Host ("Built successfully: {0} ({1:N1} KB)" -f $info.FullName, ($info.Length / 1KB))
