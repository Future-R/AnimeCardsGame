@echo off
chcp 65001 >nul
setlocal enabledelayedexpansion
pushd "%~dp0..\.."

rem 本机系统级 dotnet 可能只装了运行时、没有 SDK，所以逐个探测真正带 SDK 的安装位置
set "DOTNET="
call :probe "%USERPROFILE%\.dotnet"
call :probe "%ProgramFiles%\dotnet"
call :probe "%LOCALAPPDATA%\Microsoft\dotnet"
goto :ready

:probe
if defined DOTNET exit /b 0
if not exist "%~1\dotnet.exe" exit /b 0
for /d %%D in ("%~1\sdk\9.*" "%~1\sdk\10.*" "%~1\sdk\11.*") do if not defined DOTNET set "DOTNET=%~1\dotnet.exe"
exit /b 0

:ready
if not defined DOTNET (
    echo ====================================================
    echo  [错误] 没有找到 .NET SDK 9.0 或更高版本，编辑器无法启动。
    echo  请安装 .NET 9 SDK：https://dotnet.microsoft.com/download/dotnet/9.0
    echo ====================================================
    goto :fail
)

echo 使用 .NET：%DOTNET%
"%DOTNET%" run --project "tools\CardEditor\CardEditor.csproj" %*
if errorlevel 1 goto :fail

popd
exit /b 0

:fail
echo.
echo [启动失败] 上面是错误信息，窗口会保留，方便排查。
popd
pause
exit /b 1
