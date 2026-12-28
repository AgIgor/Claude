@echo off
cd /d "%~dp0"
if not exist node_modules call npm install
if not exist web\dist\app.js node construir.mjs
start "" http://localhost:8095
node servidor.mjs
pause
