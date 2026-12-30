@echo off
setlocal
set "MUOC_DIAG=1"
rem Optional first argument: directory holding a Release client (for example a NativeAOT publish).
set "CLIENT_DIR=%~1"
if not defined CLIENT_DIR set "CLIENT_DIR=%~dp0..\..\bin\Release"
if not exist "%CLIENT_DIR%\muoc.exe" (
    echo Client missing: "%CLIENT_DIR%\muoc.exe"
    echo Build Release first, or pass the NativeAOT publish directory.
    exit /b 1
)
pushd "%CLIENT_DIR%" || exit /b 1
start "CUO diagnostics" /wait muoc.exe
set "RESULT=%ERRORLEVEL%"
popd
exit /b %RESULT%
