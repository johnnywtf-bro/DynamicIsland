@echo off
cd /d "%~dp0"
if exist exe\DynamicIsland.exe start "" /wait exe\DynamicIsland.exe --quit
dotnet publish -c Release -o exe -p:PublishSingleFile=true -p:DebugType=none
if errorlevel 1 (pause) else (start "" exe\DynamicIsland.exe)
