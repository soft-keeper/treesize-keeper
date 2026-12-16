@echo off
setlocal
cd /d "%~dp0"

echo === Building TreesizeKeeper (Release / net48) ===
dotnet build "src\TreesizeKeeper\TreesizeKeeper.csproj" -c Release --nologo
if errorlevel 1 (
  echo Build failed.
  exit /b 1
)

if not exist "dist" mkdir "dist"
copy /y "src\TreesizeKeeper\bin\Release\net48\TreesizeKeeper.exe" "dist\" >nul
copy /y "src\TreesizeKeeper\bin\Release\net48\TreesizeKeeper.exe.config" "dist\" >nul

echo.
echo Output:
dir /b "dist"
echo.
echo Done. Run dist\TreesizeKeeper.exe to start.
endlocal
