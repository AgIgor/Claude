@echo off
title MQTT Debug
cd /d "%~dp0"
where node >nul 2>nul || (echo Instale o Node.js 22.19 ou mais novo: https://nodejs.org & pause & exit /b 1)
if not exist node_modules call npm install --omit=dev
node servidor.js --abrir %*
if errorlevel 1 pause
