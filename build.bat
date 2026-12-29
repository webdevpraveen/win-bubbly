@echo off
setlocal
cd /d "%~dp0"
set "FW=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319"
set "CSC=%FW%\csc.exe"
set "WPF=%FW%\WPF"

if not exist "%CSC%" (
    echo Error: .NET Framework 4.x compiler not found at "%CSC%"
    pause
    exit /b 1
)

if not exist "dist" mkdir "dist"

echo Building Bubbly.exe locally on this PC...
"%CSC%" /nologo /optimize+ /target:winexe /platform:anycpu ^
  /win32manifest:"app.manifest" ^
  /win32icon:"Bubbly.ico" ^
  /resource:"image.png,Bubbly.bubble.png" ^
  /out:"dist\Bubbly.exe" ^
  /r:"%WPF%\PresentationCore.dll" ^
  /r:"%WPF%\PresentationFramework.dll" ^
  /r:"%WPF%\WindowsBase.dll" ^
  /r:"%FW%\System.Xaml.dll" ^
  /r:"%FW%\System.Net.Http.dll" ^
  /r:"%FW%\System.Web.Extensions.dll" ^
  /r:"%FW%\System.Windows.Forms.dll" ^
  /r:"%FW%\System.Drawing.dll" ^
  src\AssemblyInfo.cs ^
  src\NativeMethods.cs ^
  src\AppConfig.cs ^
  src\MessageHistory.cs ^
  src\SoundEffects.cs ^
  src\FirebaseModels.cs ^
  src\FirebaseClient.cs ^
  src\TrayService.cs ^
  src\FloatingBannerWindow.cs ^
  src\ReactionVisuals.cs ^
  src\LiveReactionsWindow.cs ^
  src\BubbleWindow.cs ^
  src\ComposeWindow.cs ^
  src\SettingsWindow.cs ^
  src\Program.cs

if errorlevel 1 (
    echo Build failed!
    pause
    exit /b 1
)

echo Built dist\Bubbly.exe successfully. Launching Bubbly...
start "" "dist\Bubbly.exe"
endlocal
