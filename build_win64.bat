@echo off
rem Builds build\FlightCore.dll (C + C++) and packs it into one self-contained dist\Landingz.exe
rem Needs: .NET SDK 8 or newer, plus MSVC (Visual Studio "Desktop C++") or MinGW-w64 g++.
setlocal
cd /d "%~dp0"
if not exist build mkdir build

set "SRC=src\cpp\FlightPhysicsEngine.cpp"
where cl >nul 2>nul && goto msvc
set "VSWHERE=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
if not exist "%VSWHERE%" goto mingw
set "VSDIR="
for /f "usebackq delims=" %%I in (`"%VSWHERE%" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "VSDIR=%%I"
if not defined VSDIR goto mingw
call "%VSDIR%\VC\Auxiliary\Build\vcvars64.bat" >nul 2>nul
where cl >nul 2>nul || goto mingw

:msvc
set "CRT_HEADER="
for %%F in (math.h) do set "CRT_HEADER=%%~$INCLUDE:F"
if not defined CRT_HEADER goto msvc_nosdk
echo [1/2] FlightCore.dll with MSVC
cl /nologo /O2 /W3 /MT /LD /Fo:build\ src\c\math_platform.c %SRC% /link /OUT:build\FlightCore.dll /IMPLIB:build\FlightCore.lib || goto fail
goto csharp

:msvc_nosdk
rem Visual C++ is present but the Windows SDK is not: import straight from ucrtbase.dll and
rem kernel32.dll (both ship with Windows 10+) through import libraries generated here.
echo [1/2] FlightCore.dll with MSVC, no Windows SDK found
(
  echo LIBRARY ucrtbase
  echo EXPORTS
  for %%F in (sin cos tan asin acos atan2 sqrt pow exp fabs fmod tanh calloc free memcpy memset memmove) do echo %%F
) > build\ucrt.def
(
  echo LIBRARY kernel32
  echo EXPORTS
  echo QueryPerformanceCounter
  echo QueryPerformanceFrequency
) > build\k32.def
lib /nologo /def:build\ucrt.def /machine:x64 /out:build\ucrt_min.lib >nul || goto fail
lib /nologo /def:build\k32.def /machine:x64 /out:build\k32_min.lib >nul || goto fail
cl /nologo /c /O2 /W3 /GS- /Zl /DFC_NO_WINSDK /Fo:build\ src\c\math_platform.c %SRC% || goto fail
link /nologo /DLL /NOENTRY /NODEFAULTLIB /MACHINE:X64 /OUT:build\FlightCore.dll build\math_platform.obj build\FlightPhysicsEngine.obj build\ucrt_min.lib build\k32_min.lib || goto fail
goto csharp

:mingw
where g++ >nul 2>nul || goto nocompiler
echo [1/2] FlightCore.dll with MinGW
gcc -O2 -c src/c/math_platform.c -o build/math_platform.o || goto fail
g++ -O2 -shared -static -o build/FlightCore.dll src/cpp/FlightPhysicsEngine.cpp build/math_platform.o || goto fail

:csharp
where dotnet >nul 2>nul || goto nodotnet
echo [2/2] Landingz.exe
dotnet publish src\csharp\Landingz.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o dist --nologo -v minimal || goto fail
echo.
echo Done: %~dp0dist\Landingz.exe
exit /b 0

:nocompiler
echo ERROR: no C++ compiler. Install Visual Studio with "Desktop development with C++", or MinGW-w64.
exit /b 1
:nodotnet
echo ERROR: the .NET SDK (8 or newer) is not on PATH.
exit /b 1
:fail
echo BUILD FAILED
exit /b 1
