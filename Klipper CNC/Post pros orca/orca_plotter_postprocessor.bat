@echo off
REM Wrapper para Orca Slicer Post-Processor
REM Este arquivo permite usar o script Python no Orca Slicer

if "%1"=="" (
    echo Uso: orca_plotter_postprocessor.bat arquivo.gcode
    echo.
    echo Este script esta pronto para usar como pos-processador no Orca Slicer
    exit /b 1
)

REM Encontra o diretorio do script
set SCRIPT_DIR=%~dp0
set SCRIPT_NAME=orca_plotter_postprocessor.py

REM Verifica se o arquivo Python existe
if not exist "%SCRIPT_DIR%%SCRIPT_NAME%" (
    echo Erro: Nao encontrado %SCRIPT_NAME%
    echo Arquivo esperado: %SCRIPT_DIR%%SCRIPT_NAME%
    exit /b 1
)

REM Executa o script Python
python "%SCRIPT_DIR%%SCRIPT_NAME%" "%~1"

if %ERRORLEVEL% neq 0 (
    echo Erro na conversao do arquivo
    exit /b 1
)

exit /b 0
