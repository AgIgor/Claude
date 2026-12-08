@echo off
rem Compila o NtcBandeja.exe com o compilador C# que já vem no Windows (.NET Framework 4).
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /optimize /target:winexe ^
  /out:NtcBandeja.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll NtcBandeja.cs
if errorlevel 1 pause
