@echo off
rem Builds LabelPrinter.exe with the C# compiler included with Windows. Nothing to install.
rem Usage: build.cmd [version], for example: build.cmd 1.2.3
setlocal
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
set "INFO=%~dp0build\AssemblyInfo.cs"
if not exist "%~dp0build" mkdir "%~dp0build"
> "%INFO%" echo [assembly: System.Reflection.AssemblyTitle("P3100D Label Maker")]
>> "%INFO%" echo [assembly: System.Reflection.AssemblyProduct("P3100D Label Maker")]
>> "%INFO%" echo [assembly: System.Reflection.AssemblyCopyright("Copyright (c) 2026 Johboh, MIT License")]
if not "%~1"=="" >> "%INFO%" echo [assembly: System.Reflection.AssemblyVersion("%~1.0")]
if not "%~1"=="" >> "%INFO%" echo [assembly: System.Reflection.AssemblyInformationalVersion("%~1")]
"%CSC%" /nologo /target:winexe /platform:x64 /win32icon:"%~dp0app.ico" /out:"%~dp0LabelPrinter.exe" "%~dp0LabelPrinter.cs" "%~dp0Bom.cs" "%INFO%"
