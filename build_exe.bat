@echo off
setlocal enabledelayedexpansion
chcp 65001 >nul

set "ROOT=%~dp0"
if "%ROOT:~-1%"=="\" set "ROOT=%ROOT:~0,-1%"
set "GODOT_PROJ=%ROOT%\godot"
set "OUT_DIR=%ROOT%\build\windows"
set "OUT_EXE=%OUT_DIR%\AnimeCardsGame.exe"
set "SFX_OUT=%ROOT%\build\AnimeCardsGame-standalone.exe"
set "SFX_CFG=%TEMP%\acg_sfx.cfg"
set "EXPORT_FILE=%OUT_EXE%"

set "NO_PAUSE=0"
set "MAKE_SFX=0"
set "MAKE_ZIP=0"

:parse_args
if "%~1"=="" goto :args_ready
if /I "%~1"=="--nopause" (
    set "NO_PAUSE=1"
    shift /1
    goto :parse_args
)
if /I "%~1"=="--sfx" (
    set "MAKE_SFX=1"
    shift /1
    goto :parse_args
)
if /I "%~1"=="--zip" (
    if /I not "%~x2"==".zip" goto :usage
    set "MAKE_ZIP=1"
    set "EXPORT_FILE=%~f2"
    shift /1
    shift /1
    goto :parse_args
)
goto :usage

:args_ready
if "%MAKE_ZIP%%MAKE_SFX%"=="11" goto :usage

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
echo  Build Windows - AnimeCardsGame
echo  Godot : %GODOT%
echo  Output: %EXPORT_FILE%
echo ========================================================

set "MSBUILDDISABLENODEREUSE=1"
set "DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER=1"

echo [1/2] dotnet build (Release)...
dotnet build "%GODOT_PROJ%\AnimeCardsGame.csproj" -c Release -v minimal
if errorlevel 1 goto :fail

for %%F in ("%EXPORT_FILE%") do set "EXPORT_DIR=%%~dpF"
if not exist "%EXPORT_DIR%" mkdir "%EXPORT_DIR%"

echo [2/2] Godot export Windows Desktop (x86_64)...
"%GODOT%" --headless --path "%GODOT_PROJ%" --export-release "Windows Desktop" "%EXPORT_FILE%"
if errorlevel 1 goto :fail

if not exist "%EXPORT_FILE%" (
    echo [ERROR] Output file missing: %EXPORT_FILE%
    goto :fail
)

for %%F in ("%EXPORT_FILE%") do set "SIZE_BYTES=%%~zF"

if "%MAKE_SFX%"=="1" (
    echo.
    echo [3/3] Packaging single-file SFX ^(WinRAR^)...
    set "RAR=%WINRAR_RAR%"
    if not defined RAR set "RAR=%ProgramFiles%\WinRAR\Rar.exe"
    if not exist "!RAR!" (
        echo [ERROR] Rar.exe not found. Set WINRAR_RAR to its full path.
        goto :fail
    )
    (
        echo Setup=AnimeCardsGame.exe
        echo TempMode
        echo Silent=2
        echo Overwrite=1
        echo Title=AnimeCardsGame
    ) > "%SFX_CFG%"
    pushd "%OUT_DIR%"
    "!RAR!" a -sfxDefault64.SFX -r -m5 -md64m -z"%SFX_CFG%" "%SFX_OUT%" .
    if errorlevel 1 (
        popd
        goto :fail
    )
    popd
    del "%SFX_CFG%" >nul 2>&1
    if not exist "%SFX_OUT%" (
        echo [ERROR] SFX output missing: %SFX_OUT%
        goto :fail
    )
)

echo.
echo [SUCCESS] Windows export built!
echo           File: %EXPORT_FILE% (!SIZE_BYTES! bytes)
if "%MAKE_SFX%"=="1" (
    for %%F in ("%SFX_OUT%") do set "SFX_BYTES=%%~zF"
    echo           Single-file SFX: %SFX_OUT% (!SFX_BYTES! bytes)
)
if "%NO_PAUSE%"=="0" pause
exit /b 0

:usage
echo Usage: %~nx0 [--nopause] [--sfx ^| --zip ^<output.zip^>]
exit /b 1

:fail
echo.
echo [FAILED] Windows export aborted.
if "%NO_PAUSE%"=="0" pause
exit /b 1
