@echo off
rem Build framex_hook.dll (FRAMEX 1.2) with MinGW-w64 x64
setlocal
set GXX=C:\Users\snazo\AppData\Local\Microsoft\WinGet\Packages\BrechtSanders.WinLibs.POSIX.UCRT_Microsoft.Winget.Source_8wekyb3d8bbwe\mingw64\bin\g++.exe
if not exist "%GXX%" set GXX=g++

"%GXX%" -O2 -std=c++17 -shared -static -o "%~dp0..\..\framex_hook.dll" ^
  "%~dp0framex_hook.cpp" ^
  -ld3d11 -ldxgi -ldxguid -luser32 -lgdi32 -lole32 -static-libgcc -static-libstdc++ ^
  -Wl,--dynamicbase -Wl,--nxcompat

if errorlevel 1 (
  echo BUILD FAILED
  exit /b 1
)
echo BUILD OK: %~dp0..\..\framex_hook.dll
endlocal
