@echo off
rem Tests the web version. Needs Node.js 22 or newer, and Chrome or Edge. The tests never contact a printer.
rem Note: "exit /b 1" inside parentheses can be reported as success, so this file does not use it there.
setlocal
cd /d "%~dp0web"
node --test
if errorlevel 1 exit /b 1
node tests\run-browser.js
exit /b %errorlevel%
