@echo off
chcp 65001 >nul
cd /d "%~dp0"
echo === Dynamic Island: сборка ===

where dotnet >nul 2>nul
if errorlevel 1 (
  echo .NET SDK не найден. Устанавливаю через winget...
  winget install -e --id Microsoft.DotNet.SDK.8 --accept-source-agreements --accept-package-agreements
  echo.
  echo Установка завершена. ЗАКРОЙТЕ это окно и запустите build.bat ещё раз.
  pause
  exit /b
)

dotnet publish DynamicIsland.csproj -c Release -r win-x64 --self-contained true ^
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true ^
  -p:EnableCompressionInSingleFile=true -o dist
if errorlevel 1 (
  echo.
  echo СБОРКА НЕ УДАЛАСЬ. Скопируйте текст ошибки выше и отправьте мне.
  pause
  exit /b 1
)

echo.
echo ГОТОВО: %~dp0dist\DynamicIsland.exe
pause
