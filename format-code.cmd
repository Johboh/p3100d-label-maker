@echo off
rem Formats all C# and JavaScript code with clang-format. "format-code.cmd check" changes nothing, and fails if something is not formatted.
rem Another version can format differently, so exactly this one is used, here and on GitHub.
rem Note: "exit /b 1" inside parentheses can be reported as success, so this file uses goto.
setlocal enabledelayedexpansion
set "VERSION=23.1.5"
cd /d "%~dp0"
set "FILES="
for %%f in (*.cs tests\*.cs web\js\*.js web\tests\*.js) do set "FILES=!FILES! %%f"

set "TOOL=clang-format"
where clang-format >nul 2>nul
if errorlevel 1 goto pipx
clang-format --version | findstr /c:"version %VERSION%" >nul
if not errorlevel 1 goto run
:pipx
set "TOOL=pipx run clang-format==%VERSION%"
where pipx >nul 2>nul
if not errorlevel 1 goto run
echo clang-format %VERSION% is needed. Install it with: pip install clang-format==%VERSION%
exit /b 1

:run
if /i "%~1"=="check" goto check
%TOOL% -i %FILES%
exit /b %errorlevel%

:check
%TOOL% --dry-run --Werror %FILES%
if errorlevel 1 goto unformatted
echo The code is formatted.
exit /b 0

:unformatted
echo.
echo The code is not formatted. Run format-code.cmd to fix it.
exit /b 1
