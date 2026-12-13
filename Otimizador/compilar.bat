@echo off
rem Compila o Otimizador com o compilador do .NET Framework 4 (ja vem no Windows).
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not defined MANIFESTO set MANIFESTO=app.manifest
if not defined SAIDA set SAIDA=Otimizador.exe
"%CSC%" /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 /win32manifest:%MANIFESTO% /out:%SAIDA% ^
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Management.dll /r:System.Xml.dll ^
  src\*.cs
if errorlevel 1 (echo. & echo ERRO na compilacao. & if not defined SEMPAUSA pause & exit /b 1)
echo OK: %SAIDA%
