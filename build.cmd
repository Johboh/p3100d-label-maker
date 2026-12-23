@echo off
rem Builds LabelPrinter.exe with the C# compiler included with Windows. Nothing to install.
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /platform:x64 /out:"%~dp0LabelPrinter.exe" "%~dp0LabelPrinter.cs"
