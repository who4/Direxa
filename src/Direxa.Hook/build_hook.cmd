@echo off
REM Build the native hook DLL for a given platform.
REM Usage: build_hook.cmd <x64|Win32>
setlocal
cd /d "%~dp0"
set PLAT=%1
if "%PLAT%"=="" set PLAT=x64

call "C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvars64.bat"
if errorlevel 1 exit /b 1

msbuild Direxa.Hook.vcxproj /p:Configuration=Release /p:Platform=%PLAT% /p:OutDir=bin\%PLAT%\Release\ /p:IntDir=obj\%PLAT%\Release\ /nologo /v:minimal
exit /b %errorlevel%
