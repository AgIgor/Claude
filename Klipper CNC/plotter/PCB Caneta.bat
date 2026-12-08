@echo off
REM Abre o PCB Caneta no navegador. Feche esta janela para encerrar.
python "%~dp0pcb_plotter.py" %*
if %ERRORLEVEL% neq 0 pause
