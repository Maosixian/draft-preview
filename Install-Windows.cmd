@echo off
setlocal EnableExtensions DisableDelayedExpansion
pushd "%~dp0" || exit /b 1
set "PSModulePath=%SystemRoot%\System32\WindowsPowerShell\v1.0\Modules"
set "DP_CHECK="
if /i "%~1"=="--check" set "DP_CHECK=--check"
if /i "%~1"=="--stage-only" set "DP_CHECK=--stage-only"
set "DP_CACHE=%LOCALAPPDATA%\DraftPreviewDesktop\downloads"
if defined DP_CHECK if defined DP_TEST_PARENT set "DP_CACHE=%DP_TEST_PARENT%\downloads"
set "DP_ZIP=%DP_CACHE%\node-v24.15.0-win-x64.zip"
set "DP_PS=%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe"
echo Draft Preview - Windows x64
if not exist "%DP_CACHE%" mkdir "%DP_CACHE%" || goto fail
if exist "%DP_ZIP%" call :zipok
if exist "%DP_ZIP%" if not errorlevel 1 goto extract
echo Downloading Node.js from nodejs.org ...
"%SystemRoot%\System32\curl.exe" -fSL --proto "=https" --proto-redir "=https" --retry 3 --connect-timeout 25 --max-time 600 -o "%DP_ZIP%" "https://nodejs.org/dist/v24.15.0/node-v24.15.0-win-x64.zip" || goto fail
call :zipok || goto fail
:extract
"%SystemRoot%\System32\tar.exe" -xf "%DP_ZIP%" -C "%DP_CACHE%" || goto fail
set "DP_NODE=%DP_CACHE%\node-v24.15.0-win-x64\node.exe"
:verify
"%DP_PS%" -NoProfile -NonInteractive -Command "$ErrorActionPreference='Stop'; if ((Get-FileHash -LiteralPath $env:DP_NODE -Algorithm SHA256 -ErrorAction Stop).Hash -ne '3331E1FFE19874215472217C5E94F5A0C6D8E18C4AC7111D3937AA0AD5E9B4A5') { exit 1 }" || goto fail
"%DP_NODE%" --no-warnings "windows\install.mjs" %DP_CHECK% || goto fail
popd
if not defined DP_CHECK timeout /t 5 >nul
exit /b 0
:zipok
"%DP_PS%" -NoProfile -NonInteractive -Command "$ErrorActionPreference='Stop'; if ((Get-FileHash -LiteralPath $env:DP_ZIP -Algorithm SHA256 -ErrorAction Stop).Hash -ne 'cc5149eabd53779ce1e7bdc5401643622d0c7e6800ade18928a767e940bb0e62') { exit 1 }"
exit /b %errorlevel%
:fail
echo Setup stopped. Check the message above. No existing copy has been replaced.
popd
if not defined DP_CHECK pause
exit /b 1
