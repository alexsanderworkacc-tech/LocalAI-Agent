@echo off
chcp 65001 > nul
set "FX=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319"
set "WPF=%FX%\WPF"
set "CSC=%FX%\csc.exe"
set "DIR=%~dp0"
if "%DIR:~-1%"=="\" set "DIR=%DIR:~0,-1%"

if not exist "%CSC%" (
    echo [ERROR] csc.exe not found in %FX%
    pause
    exit /b 1
)

echo Compiling standalone native LocalAI.exe (direct llama.dll + mtmd.dll, no llama-server / no browsers)...
"%CSC%" /nologo /target:winexe /platform:x64 /optimize+ /utf8output ^
  "/out:%DIR%\LocalAI.exe" ^
  "/resource:%DIR%\SETTINGS.md,LocalAI.SettingsGuide" ^
  "/r:System.dll" "/r:System.Core.dll" "/r:System.Drawing.dll" "/r:System.Windows.Forms.dll" ^
  "/r:System.Web.Extensions.dll" "/r:System.Security.dll" "/r:%FX%\System.Xaml.dll" ^
  "/r:%WPF%\PresentationFramework.dll" "/r:%WPF%\PresentationCore.dll" "/r:%WPF%\WindowsBase.dll" ^
  "/r:%WPF%\UIAutomationClient.dll" "/r:%WPF%\UIAutomationTypes.dll" ^
  "%DIR%\src\Config.cs" "%DIR%\src\LocalSecurity.cs" "%DIR%\src\DesktopTools.cs" "%DIR%\src\NativeLlama.cs" "%DIR%\src\McpManager.cs" "%DIR%\src\QwenTemplate.cs" "%DIR%\src\AgentEngine.cs" "%DIR%\src\MarkdownWpf.cs" "%DIR%\src\MainWindow.cs" "%DIR%\src\Program.cs"

if errorlevel 1 (
    echo [ERROR] Build failed!
    exit /b 1
)

echo [OK] Standalone native LocalAI.exe built successfully!
