@echo off
setlocal EnableExtensions DisableDelayedExpansion
set "PSModulePath=%SystemRoot%\System32\WindowsPowerShell\v1.0\Modules"
set "APP=%USERPROFILE%\Programs\DraftPreviewDesktop\v1.1.0"
if not exist "%APP%\runtime\node.exe" goto missing
if not exist "%APP%\login.mjs" goto missing
echo Draft Preview Ctrl+G - start at Windows sign-in for this user
echo 1. Enable or update
echo 2. Disable
echo 3. Cancel
choice /c 123 /n /m "Choose 1, 2 or 3: "
if errorlevel 3 exit /b 0
if errorlevel 2 goto disable
if not errorlevel 1 exit /b 0
"%APP%\runtime\node.exe" "%APP%\login.mjs" enable
goto done
:disable
"%APP%\runtime\node.exe" "%APP%\login.mjs" disable
goto done
:missing
echo Run Install-Windows.cmd first.
:done
pause
