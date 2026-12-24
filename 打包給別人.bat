@echo off
chcp 65001 >nul
cd /d "%~dp0"
dotnet publish -c Release -o "給別人" --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none
pause
