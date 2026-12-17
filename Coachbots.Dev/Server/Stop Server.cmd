@echo off
rem Stops the live Coachbots server (asks first if players are on).
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0stop-live.ps1"
