@echo off
setlocal
cd /d "%~dp0"

net session >nul 2>&1
if errorlevel 1 (
  echo Administrator privileges are required. Right-click this file and choose "Run as administrator".
  exit /b 1
)

certutil -addstore -f "Root" "%~dp0treesizekeeper-test.cer" >nul
if errorlevel 1 (
  echo Failed to add the certificate to the Trusted Root store.
  exit /b 1
)

certutil -addstore -f "TrustedPublisher" "%~dp0treesizekeeper-test.cer" >nul
if errorlevel 1 (
  echo Failed to add the certificate to the Trusted Publishers store.
  exit /b 1
)

echo Test certificate installed into LocalMachine Root and TrustedPublisher.
echo Remove it after testing when it is no longer needed.
endlocal
