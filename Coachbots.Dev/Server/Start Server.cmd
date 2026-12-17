@echo off
rem Starts the live Coachbots server (and the Cloudflare tunnel if needed). Close the window, or Ctrl+C, to stop it.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0start-live.ps1"
