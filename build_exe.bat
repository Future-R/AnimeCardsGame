@echo off
setlocal enabledelayedexpansion
chcp 65001 >nul

set "ROOT=%~dp0"
if "%ROOT:~-1%"=="\" set "ROOT=%ROOT:~0,-1%"
set "GODOT_PROJ=%ROOT%\godot"
set "OUT_DIR=%ROOT%\build\windows"
set "OUT_EXE=%OUT_DIR%\AnimeCardsGame.exe"

set "NO_PAUSE=0"
if /I "%~1"=="--nopause" set "NO_PAUSE=1"

rem 系统 dotnet 可能只装了运行时（无 SDK），优先使用用户目录里带 SDK 的安装
if exist "%USERPROFILE%\.dotnet\dotnet.exe" (
    set "USER_DOTNET_OK="
    for /d %%D in ("%USERPROFILE%\.dotnet\sdk\9.*" "%USERPROFILE%\.dotnet\sdk\10.*" "%USERPROFILE%\.dotnet\sdk\11.*") do if not defined USER_DOTNET_OK set "USER_DOTNET_OK=1"
    if defined USER_DOTNET_OK set "PATH=%USERPROFILE%\.dotnet;%PATH%"
)

if defined GODOT_BIN if exist "%GODOT_BIN%" set "GODOT=%GODOT_BIN%"
if not defined GODOT (
    set "LOCAL_GODOT=%USERPROFILE%\Tools\Godot_v4.6.2-stable_mono_win64\Godot_v4.6.2-stable_mono_win64_console.exe"
    if exist "!LOCAL_GODOT!" set "GODOT=!LOCAL_GODOT!"
)
if not defined GODOT (
    set "WINGET_GODOT=%LOCALAPPDATA%\Microsoft\WinGet\Packages\GodotEngine.GodotEngine.Mono_Microsoft.Winget.Source_8wekyb3d8bbwe\Godot_v4.6.2-stable_mono_win64\Godot_v4.6.2-stable_mono_win64_console.exe"
    if exist "!WINGET_GODOT!" set "GODOT=!WINGET_GODOT!"
)
if not defined GODOT (
    for /f "delims=" %%I in ('where godot_mono_console.exe godot.exe 2^>nul') do (
        if not defined GODOT set "GODOT=%%I"
    )
)

if not defined GODOT (
    echo [ERROR] Godot 4.6.2 Mono not found. Please set GODOT_BIN.
    goto :fail
)

echo ========================================================
echo  Build Windows EXE - AnimeCardsGame
echo  Godot : %GODOT%
echo  Output: %OUT_EXE%
echo ========================================================

set "MSBUILDDISABLENODEREUSE=1"
set "DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER=1"

echo [1/2] dotnet build (Release)...
dotnet build "%GODOT_PROJ%\AnimeCardsGame.csproj" -c Release -v minimal
if errorlevel 1 goto :fail

if not exist "%OUT_DIR%" mkdir "%OUT_DIR%"

echo [2/2] Godot export Windows Desktop (x86_64)...
"%GODOT%" --headless --path "%GODOT_PROJ%" --export-release "Windows Desktop" "%OUT_EXE%"
if errorlevel 1 goto :fail

if not exist "%OUT_EXE%" (
    echo [ERROR] Output file missing: %OUT_EXE%
    goto :fail
)

for %%F in ("%OUT_EXE%") do set "SIZE_BYTES=%%~zF"
echo.
echo [SUCCESS] Windows EXE built!
echo           Dir : %OUT_DIR%
echo           File: %OUT_EXE% (!SIZE_BYTES! bytes)
if "%NO_PAUSE%"=="0" pause
exit /b 0

:fail
echo.
echo [FAILED] Windows EXE build aborted.
if "%NO_PAUSE%"=="0" pause
exit /b 1
