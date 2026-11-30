@echo off
chcp 65001 >nul
setlocal enabledelayedexpansion

set "GODOT=%GODOT_BIN%"
if not defined GODOT set "GODOT=%USERPROFILE%\Tools\Godot_v4.6.2-stable_mono_win64\Godot_v4.6.2-stable_mono_win64.exe"
if not exist "%GODOT%" (
    echo ====================================================
    echo  [错误] 未找到 Godot 4.6.2 mono。
    echo  可下载后解压到 %%USERPROFILE%%\Tools\，或设置 GODOT_BIN 指向 exe。
    echo ====================================================
    pause
    exit /b 1
)

rem Godot 的 C# 构建是通过 PATH 调用 dotnet 的；系统目录里的 dotnet 只有运行时、
rem 没有 SDK，必须让用户目录里带 SDK 的安装排在前面，否则编辑器和 F5 都会报
rem "Could not load file or assembly 'Microsoft.Build.Framework'"。
if exist "%USERPROFILE%\.dotnet\dotnet.exe" set "PATH=%USERPROFILE%\.dotnet;%PATH%"

start "" "%GODOT%" --path "%~dp0godot" %*
exit /b 0
