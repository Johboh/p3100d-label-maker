@echo off
rem Builds and runs the tests. They never contact a printer.
setlocal
if not exist "%~dp0build" mkdir "%~dp0build"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /platform:x64 /main:Tests /win32icon:"%~dp0app.ico" /out:"%~dp0build\Tests.exe" "%~dp0tests\Tests.cs" "%~dp0LabelPrinter.cs" "%~dp0Bom.cs" || exit /b 1
"%~dp0build\Tests.exe" "%~dp0." %*
