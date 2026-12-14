@echo off
rem Herkese dagitilacak surum: tek exe, .NET kurulumu gerektirmez (self-contained).
rem Cikti: yayin\MonsterControl.exe
setlocal
cd /d "%~dp0"
if exist yayin rmdir /s /q yayin
dotnet publish MonsterFan.csproj -c Release -o yayin --self-contained true ^
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true ^
  -p:EnableCompressionInSingleFile=true -p:DebugType=none -p:AssemblyName=MonsterControl
if errorlevel 1 (
  echo.
  echo YAYIN DERLEMESI BASARISIZ
  pause
  exit /b 1
)
echo.
echo Hazir: %~dp0yayin\MonsterControl.exe
