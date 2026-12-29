@echo off
rem Compila o Monitor de desempenho com o compilador do .NET Framework 4 (ja vem no Windows).
cd /d "%~dp0"
if not defined SAIDA set SAIDA=MonitorDesempenho.exe
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
"%CSC%" /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 /out:%SAIDA% ^
  /r:System.dll /r:System.Core.dll /r:System.Web.Extensions.dll /r:System.Security.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Xml.dll ^
  src\*.cs
if errorlevel 1 (echo. & echo ERRO na compilacao. & if not defined SEMPAUSA pause & exit /b 1)
echo OK: %SAIDA%
