@echo off
chcp 65001 >nul
echo [OWHudVisualizer] Building Release win-x64...
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o dist
if %errorlevel% neq 0 (
    echo [OWHudVisualizer] Build failed!
    pause
    exit /b 1
)
echo [OWHudVisualizer] Done! Output: dist\OWHudVisualizer.exe
pause
