@echo off
rem ============================================================
rem  ImageDesigner build script (ASCII only for cmd.exe safety)
rem  Uses the built-in .NET Framework C# compiler (no SDK needed)
rem  Output: dist\ImageDesigner.exe         (GUI main program)
rem          dist\ImageDesigner.selftest.exe (core self-test, console)
rem  Runtime: Windows 7 SP1+ with .NET Framework 4.x
rem           (Win8/10/11 have it built-in; Win7 SP1 may need 4.8)
rem ============================================================
setlocal
cd /d "%~dp0"

set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
if not exist "%CSC%" (
    echo [ERROR] .NET Framework 4.x compiler csc.exe not found.
    exit /b 1
)

if not exist dist mkdir dist

set REFS=/r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll
set SRC=src\*.cs src\Core\*.cs src\Ui\*.cs

echo [1/2] Building main program...
"%CSC%" /nologo /target:winexe /platform:anycpu /optimize+ /codepage:65001 ^
    /win32manifest:app.manifest /win32icon:assets\icon.ico /out:dist\ImageDesigner.exe %REFS% %SRC%
if errorlevel 1 (
    echo [ERROR] Main build failed.
    exit /b 1
)

echo [2/2] Building self-test program...
"%CSC%" /nologo /target:exe /platform:anycpu /optimize+ /codepage:65001 ^
    /win32manifest:app.manifest /win32icon:assets\icon.ico /out:dist\ImageDesigner.selftest.exe %REFS% %SRC%
if errorlevel 1 (
    echo [ERROR] Self-test build failed.
    exit /b 1
)

echo.
echo Build OK:
echo   dist\ImageDesigner.exe
echo   dist\ImageDesigner.selftest.exe   (run: ImageDesigner.selftest.exe --selftest)
endlocal
