@echo off
rem Stops the live Coachbots server (asks first if players are on), then starts it again in a new window.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0stop-live.ps1" -Restart
