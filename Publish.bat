@echo off
rem Builds DriveDesk as a single self-contained exe (runs on any Windows 10/11 x64 PC, no .NET install needed).
rem Result: publish\DriveDesk.exe
dotnet publish DriveDesk.csproj -c Release -r win-x64 --self-contained true ^
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true ^
  -p:EnableCompressionInSingleFile=true -p:DebugType=none -o publish
echo.
echo Done: publish\DriveDesk.exe
pause
