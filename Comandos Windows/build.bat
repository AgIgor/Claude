@echo off
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /optimize+ /codepage:65001 /out:DesligarTimer.exe DesligarTimer.cs
if errorlevel 1 (pause & exit /b 1)
echo OK: DesligarTimer.exe
