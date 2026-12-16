@echo off
setlocal EnableExtensions EnableDelayedExpansion
cd /d "%~dp0"

set "UNSIGNED=0"
if /i "%~1"=="--unsigned" set "UNSIGNED=1"

echo === Building TreesizeKeeper (Release / net48) ===
call "%~dp0build.bat"
if errorlevel 1 (
  echo Build failed.
  exit /b 1
)

set "ISCC="
if exist "%LocalAppData%\Programs\Inno Setup 6\ISCC.exe" set "ISCC=%LocalAppData%\Programs\Inno Setup 6\ISCC.exe"
if not defined ISCC if exist "%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe" set "ISCC=%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe"
if not defined ISCC if exist "%ProgramFiles%\Inno Setup 6\ISCC.exe" set "ISCC=%ProgramFiles%\Inno Setup 6\ISCC.exe"
if not defined ISCC for %%I in (ISCC.exe) do if exist "%%~$PATH:I" set "ISCC=%%~$PATH:I"
if not defined ISCC (
  echo Inno Setup 6 compiler ^(ISCC.exe^) was not found.
  echo Install Inno Setup 6 from https://jrsoftware.org/isdl.php and try again.
  exit /b 1
)

set "CERT=%~dp0installer\certs\treesizekeeper-test.pfx"
if not defined TREESIZEKEEPER_CERT_PASSWORD set "TREESIZEKEEPER_CERT_PASSWORD=TreesizeKeeper-Test-2026"

if "%UNSIGNED%"=="1" (
  echo === Compiling unsigned installer ===
  "!ISCC!" "%~dp0installer\TreesizeKeeper.iss"
  if errorlevel 1 exit /b 1
) else (
  if not exist "!CERT!" (
    echo Test signing certificate not found: !CERT!
    echo Run build-installer.bat --unsigned for an unsigned test build.
    exit /b 1
  )

  set "SIGNTOOL="
  for /f "delims=" %%I in ('where signtool.exe 2^>nul') do if not defined SIGNTOOL set "SIGNTOOL=%%I"
  if not defined SIGNTOOL (
    set "KITS=%ProgramFiles(x86)%\Windows Kits\10\bin"
    if exist "!KITS!" (
      for /f "delims=" %%D in ('dir /b /ad /o-n "!KITS!" 2^>nul') do call :try_kits "%%D"
    )
  )
  if not defined SIGNTOOL (
    echo signtool.exe was not found ^(Windows SDK^).
    echo Install the Windows SDK or run build-installer.bat --unsigned.
    exit /b 1
  )

  echo SignTool: !SIGNTOOL!
  echo === Signing application executable ===
  "!SIGNTOOL!" sign /f "!CERT!" /p "!TREESIZEKEEPER_CERT_PASSWORD!" /fd sha256 "%~dp0dist\TreesizeKeeper.exe"
  if errorlevel 1 exit /b 1

  echo === Compiling signed installer ===
  set "SIGN_CMD=!SIGNTOOL! sign /f "!CERT!" /p "!TREESIZEKEEPER_CERT_PASSWORD!" /fd sha256 $f"
  "!ISCC!" "/Streesizekeeper=!SIGN_CMD!" "/DSIGN=1" "%~dp0installer\TreesizeKeeper.iss"
  if errorlevel 1 exit /b 1
)

echo.
echo Output:
dir /b "dist\TreesizeKeeper-Setup-*.exe"
echo.
echo Done.
exit /b 0

:try_kits
if defined SIGNTOOL exit /b 0
if exist "!KITS!\%~1\x64\signtool.exe" set "SIGNTOOL=!KITS!\%~1\x64\signtool.exe"
exit /b 0
