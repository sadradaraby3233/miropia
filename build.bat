@echo off
rem OpenWorld build worker (Windows).
rem On Linux / macOS — or Git Bash / WSL on Windows — use build.sh instead.
rem
rem Interactive, in plain numbered menus:
rem   1. Checks for the .NET 8 SDK (the C# toolchain this game needs).
rem      If it is missing, offers to install it (winget if you have it,
rem      otherwise Microsoft's install script into %USERPROFILE%\.dotnet,
rem      no admin rights needed) and verifies the install.
rem   2. Then asks what to do: check the code, check + run tests, build
rem      the game into dist\OpenWorld\, or all of it.
rem
rem The built game lands in dist\OpenWorld\ in the layout the game looks
rem for at startup: OpenWorld.Client.exe, sounds\, server\ world data, a host\
rem folder with the dedicated server, readme.txt and changelog.txt.

setlocal EnableDelayedExpansion
cd /d "%~dp0"

set "SOLUTION=src\OpenWorld.sln"
set "CLIENT_PROJECT=src\OpenWorld.Client\OpenWorld.Client.csproj"
set "SERVER_PROJECT=src\OpenWorld.Server\OpenWorld.Server.csproj"
set "PACKER_PROJECT=src\OpenWorld.Packer\OpenWorld.Packer.csproj"
set "TEST_PROJECT=tests\OpenWorld.Tests\OpenWorld.Tests.csproj"
set "OUT_DIR=dist\OpenWorld"

setlocal DisableDelayedExpansion
echo Miropia build worker
endlocal
echo ======================

call :ensure_dotnet
if errorlevel 1 goto :eof

:menu
echo.
echo What would you like to do?
echo   1) Check the code (build only)
echo   2) Check the code and run the tests
echo   3) Build the game into %OUT_DIR%\
echo   4) Check, test, then build the game
echo   5) Quit
set "CHOICE="
set /p "CHOICE=Choose 1-5: "
if not defined CHOICE ( echo Input ended; quitting. & goto :eof )
if "%CHOICE%"=="" ( echo Input ended; quitting. & goto :eof )
if "%CHOICE%"=="1" ( call :do_check & goto menu )
if "%CHOICE%"=="2" ( call :do_tests & goto menu )
if "%CHOICE%"=="3" ( call :do_build_game & goto menu )
if "%CHOICE%"=="4" ( call :do_tests && call :do_build_game & goto menu )
if "%CHOICE%"=="5" ( echo Bye. & goto :eof )
echo Please enter a number from 1 to 5.
goto menu

rem ------------------------------------------------------------ toolchain

:ensure_dotnet
call :have_dotnet8
if not errorlevel 1 (
    echo Found the .NET SDK:
    dotnet --list-sdks
    exit /b 0
)
echo The .NET 8 SDK (the C# compiler this game is built with) was not found.
set "ANSWER="
set /p "ANSWER=Install it now? [y/N]: "
if /i not "%ANSWER%"=="y" if /i not "%ANSWER%"=="yes" (
    echo Cannot build without it. Install .NET 8 from https://dotnet.microsoft.com/download and run this script again.
    exit /b 1
)
where winget >nul 2>nul
if not errorlevel 1 (
    echo Installing the .NET 8 SDK with winget (this can take a few minutes)...
    winget install --id Microsoft.DotNet.SDK.8 --accept-source-agreements --accept-package-agreements
    rem winget puts dotnet on the machine PATH, but this window predates
    rem it, so add the default location for this session as well.
    if exist "%ProgramFiles%\dotnet\dotnet.exe" set "PATH=%ProgramFiles%\dotnet;%PATH%"
) else (
    echo Downloading Microsoft's install script...
    set "INSTALL_PS=%TEMP%\dotnet-install.ps1"
    powershell -NoProfile -ExecutionPolicy Bypass -Command "Invoke-WebRequest -UseBasicParsing https://dot.net/v1/dotnet-install.ps1 -OutFile '%INSTALL_PS%'"
    if errorlevel 1 ( echo Download failed. Check your connection and try again. & exit /b 1 )
    echo Installing .NET 8 into %USERPROFILE%\.dotnet (this can take a few minutes)...
    powershell -NoProfile -ExecutionPolicy Bypass -File "%INSTALL_PS%" -Channel 8.0 -InstallDir "%USERPROFILE%\.dotnet"
    if errorlevel 1 ( echo The install failed. & exit /b 1 )
    set "DOTNET_ROOT=%USERPROFILE%\.dotnet"
    set "PATH=%USERPROFILE%\.dotnet;%PATH%"
)
call :have_dotnet8
if errorlevel 1 (
    echo The install finished but dotnet still does not run in this window.
    echo Open a NEW command prompt and run build.bat again.
    exit /b 1
)
echo Installed and verified:
dotnet --list-sdks
exit /b 0

:have_dotnet8
where dotnet >nul 2>nul || exit /b 1
dotnet --list-sdks 2>nul | findstr /b /c:"8." >nul || exit /b 1
exit /b 0

rem ------------------------------------------------------------ actions

:do_check
echo Restoring packages and building the whole solution...
dotnet build "%SOLUTION%" -c Release
if errorlevel 1 ( echo BUILD FAILED - the messages above say what is wrong. & exit /b 1 )
echo Build succeeded: the code compiles.
exit /b 0

:do_tests
call :do_check || exit /b 1
echo Running the test suite...
dotnet run --project "%TEST_PROJECT%" -c Release
if errorlevel 1 ( echo TESTS FAILED - the messages above say which check broke. & exit /b 1 )
echo All tests passed.
exit /b 0

:do_build_game
echo Building the game into %OUT_DIR%\ ...
if not exist "%OUT_DIR%" mkdir "%OUT_DIR%"

echo   Publishing the game...
dotnet publish "%CLIENT_PROJECT%" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:MiropiaWindowsWindow=true -p:IncludeNativeLibrariesForSelfExtract=true -o "%OUT_DIR%"
if errorlevel 1 ( echo Publishing the game failed. & exit /b 1 )

echo   Publishing the dedicated server into %OUT_DIR%\host\ ...
if not exist "%OUT_DIR%\host" mkdir "%OUT_DIR%\host"
dotnet publish "%SERVER_PROJECT%" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o "%OUT_DIR%\host"
if errorlevel 1 ( echo Publishing the server failed. & exit /b 1 )

echo   Copying world data (map, items, npcs, recipes)...
rem Live player accounts and logs are the server's, not part of the game copy.
robocopy server "%OUT_DIR%\server" /E /XD players logs /XF tempbans.dat permabans.dat >nul
if errorlevel 8 ( echo Copying world data failed. & exit /b 1 )
robocopy server "%OUT_DIR%\host\server" /E /XD players logs /XF tempbans.dat permabans.dat >nul
if errorlevel 8 ( echo Copying world data failed. & exit /b 1 )

echo   Copying the manual and changelog...
copy /y dist\readme.txt "%OUT_DIR%\readme.txt" >nul
copy /y dist\changelog.txt "%OUT_DIR%\changelog.txt" >nul

echo Sounds: [1] copy the sounds folder (recommended), [2] also pack them into an encrypted sounds.owv, [3] no sounds
set "SND="
set /p "SND=Choose 1-3 [1]: "
if "%SND%"=="3" (
    echo Skipping sounds. NOTE: the game will start but warn that no sounds were found.
    goto built
)
robocopy client\sounds "%OUT_DIR%\sounds" /E >nul
if errorlevel 8 ( echo Copying the sounds failed. & exit /b 1 )
if "%SND%"=="2" (
    set "VAULT_PASS="
    set /p "VAULT_PASS=Passphrase for the sound vault (players will need it in OWV_PASSPHRASE): "
    if defined VAULT_PASS (
        set "OWV_PASSPHRASE=!VAULT_PASS!"
        dotnet run --project "%PACKER_PROJECT%" -c Release -- pack client/sounds "%OUT_DIR%\sounds.owv"
        if errorlevel 1 echo Packing the sounds failed; the loose folder is still in place.
        set "OWV_PASSPHRASE="
    ) else (
        echo No passphrase given; skipping the vault. The loose sounds folder is in place.
    )
)

:built
echo.
echo Done. The playable copy is in %OUT_DIR%\:
echo   %OUT_DIR%\OpenWorld.Client.exe          start the game with this
echo   %OUT_DIR%\host\OpenWorld.Server.exe   run a dedicated server (set OPENWORLD_DATA_KEY first)
echo Two honest notes:
echo   - Sound uses OpenAL with an SDL stereo fallback for loose Ogg and WAV sounds.
echo   - Speech uses your screen reader (Prism) where available, with a built-in voice as fallback.
exit /b 0
