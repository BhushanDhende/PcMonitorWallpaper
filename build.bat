@echo off
setlocal
set CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe

if not exist "%CSC%" (
    echo Could not find csc.exe .NET Framework 4.x compiler.
    exit /b 1
)

"%CSC%" /nologo /optimize+ /target:winexe /out:"%~dp0PcMonitorWallpaper.exe" ^
    /r:System.dll ^
    /r:System.Core.dll ^
    /r:System.Drawing.dll ^
    /r:System.Windows.Forms.dll ^
    "%~dp0native\Program.cs" ^
    "%~dp0native\SharedMemoryReaders.cs" ^
    "%~dp0native\WidgetConfig.cs" ^
    "%~dp0native\WallpaperForm.cs"

if errorlevel 1 exit /b %errorlevel%
echo Built "%~dp0PcMonitorWallpaper.exe" successfully.
