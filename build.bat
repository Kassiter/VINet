@echo off
rem VINet build: native host VINet.asi (MSVC, static CRT like ScriptHookVI's mods) and managed
rem VINet.dll (.NET Framework 4.8).
rem   build.bat           build into out
rem   build.bat test      build, then build and run the offline test (no game needed)
rem   build.bat install   build, then copy into %VINET_MODDIR% (the game's mods\VINet folder)
rem SHVI_DIR: a built ScriptHookVI checkout (needs sdk\main.h and out\ScriptHookVI.lib). Default: ..\ScriptHookVI
setlocal
cd /d "%~dp0"
set "SHVI=%SHVI_DIR%"
if not defined SHVI set "SHVI=%~dp0..\ScriptHookVI"
if not exist "%SHVI%\sdk\main.h" (echo ERROR: ScriptHookVI not found at "%SHVI%". Set SHVI_DIR. & exit /b 1)
if not exist "%SHVI%\out\ScriptHookVI.lib" (echo ERROR: "%SHVI%\out\ScriptHookVI.lib" missing: build ScriptHookVI first. & exit /b 1)
where cl >nul 2>nul && goto :have_cl
set "VSWHERE=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
for /f "usebackq delims=" %%i in (`call "%VSWHERE%" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "VSDIR=%%i"
if not defined VSDIR (echo ERROR: Visual Studio C++ tools not found & exit /b 1)
call "%VSDIR%\VC\Auxiliary\Build\vcvars64.bat" >nul 2>nul || exit /b 1
:have_cl
if not exist out mkdir out
set CF=/nologo /Brepro /O2 /MT /EHsc /W3 /std:c++17 /utf-8 /D_CRT_SECURE_NO_WARNINGS /Foout\ /Fdout\

cl %CF% /LD /I"%SHVI%\sdk" native\VINet.cpp /Feout\VINet.asi /link /nologo /Brepro "%SHVI%\out\ScriptHookVI.lib" || exit /b 1

set "CSC=%VSDIR%\MSBuild\Current\Bin\Roslyn\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
"%CSC%" /nologo /target:library /platform:x64 /optimize+ /langversion:7.3 /deterministic /out:out\VINet.Host.dll host\*.cs || exit /b 1
"%CSC%" /nologo /target:library /platform:x64 /optimize+ /debug:pdbonly /langversion:7.3 /reference:out\VINet.Host.dll /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /out:out\VINet.Api.dll managed\*.cs managed\Samples\*.cs || exit /b 1
rem The assembly is named VINet.Api (script DLLs reference that name; see ScriptLoader in
rem managed\VINet.cs); the host loads it from the file VINet.dll.
copy /y out\VINet.Api.dll out\VINet.dll >nul || exit /b 1
copy /y out\VINet.Api.pdb out\VINet.pdb >nul || exit /b 1

if "%~1"=="install" goto :install
if not "%~1"=="test" goto :done
if not exist out\test mkdir out\test
cl %CF% /LD test\fake_shvi.cpp /Feout\test\ScriptHookVI.dll /link /nologo || exit /b 1
cl %CF% test\run_test.cpp /Feout\test\run_test.exe /link /nologo || exit /b 1
rem Same layout as the game: the exe and ScriptHookVI.dll in one folder, VINet in a subfolder
rem (so the default AppDomain's base is not VINet's folder, as in the game).
if not exist out\test\mods mkdir out\test\mods
copy /y out\VINet.asi out\test\mods\ >nul
copy /y out\VINet.dll out\test\mods\ >nul
copy /y out\VINet.pdb out\test\mods\ >nul
copy /y out\VINet.Host.dll out\test\mods\ >nul
del /q out\test\mods\VINet.log 2>nul
pushd out\test
.\run_test.exe
set RC=%ERRORLEVEL%
echo ---- VINet.log
type mods\VINet.log
popd
exit /b %RC%
:install
rem Copies the hot-reloadable part (VINet.dll + pdb) into the game; a running game reloads it by
rem itself. VINet.asi / VINet.Host.dll are copied only when they changed and the game is closed.
set "MODDIR=%VINET_MODDIR%"
if not defined MODDIR (echo ERROR: set VINET_MODDIR to the game's mods\VINet folder & exit /b 1)
if not exist "%MODDIR%" mkdir "%MODDIR%"
copy /y out\VINet.dll "%MODDIR%\" >nul || exit /b 1
copy /y out\VINet.pdb "%MODDIR%\" >nul
fc /b out\VINet.asi "%MODDIR%\VINet.asi" >nul 2>nul || (copy /y out\VINet.asi "%MODDIR%\" >nul 2>nul || echo NOTE: VINet.asi changed; close the game and run install again)
fc /b out\VINet.Host.dll "%MODDIR%\VINet.Host.dll" >nul 2>nul || (copy /y out\VINet.Host.dll "%MODDIR%\" >nul 2>nul || echo NOTE: VINet.Host.dll changed; close the game and run install again)
echo INSTALLED to %MODDIR%
exit /b 0
:done
echo BUILD OK
exit /b 0
