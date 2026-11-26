rem Keep the bundled 9.29.952.3111 compiler: newer versions change the original pixel programs.
"%~dp0fxc.exe" /T fx_2_0 /O3 /Fo "%~dp0IsometricWorld.fxc" "%~dp0IsometricWorld.fx"
"%~dp0fxc.exe" /T fx_2_0 /O3 /Fo "%~dp0xBR.fxc" "%~dp0xBR.fx"

pause
