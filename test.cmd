@echo off
rem Builds and runs the tests. They never contact a printer.
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /platform:x64 /main:Tests /out:"%~dp0Tests.exe" "%~dp0tests\Tests.cs" "%~dp0LabelPrinter.cs" || exit /b 1
"%~dp0Tests.exe" "%~dp0." %*
