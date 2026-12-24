@echo off
chcp 65001 >nul
cd /d "%~dp0"
dotnet publish -c Release -o "給別人" --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none
if errorlevel 1 (pause & exit /b 1)
copy /y README.md "給別人\說明.md" >nul
echo 完成，把「給別人」整個資料夾傳出去就可以了
pause
