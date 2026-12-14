@echo off
rem Monster Control'u gelistirme icin derler: cikti\MonsterFan.exe (.NET 8 Desktop Runtime gerekir).
rem Clevo'nun InsydeDCHU.dll'i pakete konmaz; program onu kullanicinin kendi Clevo kurulumundan bulur.
setlocal
cd /d "%~dp0"
dotnet publish MonsterFan.csproj -c Release -o cikti -p:PublishSingleFile=true -p:DebugType=none
if errorlevel 1 (
  echo.
  echo DERLEME BASARISIZ
  pause
  exit /b 1
)
echo.
echo Hazir: %~dp0cikti\MonsterFan.exe
