@echo off
if "%~1"=="" (
    start "" "%~dp0src\NotchIsland.App\bin\Release\net10.0-windows10.0.22621.0\MacIsland.exe" --open
) else (
    start "" "%~dp0src\NotchIsland.App\bin\Release\net10.0-windows10.0.22621.0\MacIsland.exe" %*
)
