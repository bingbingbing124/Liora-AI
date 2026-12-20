@echo off
setlocal
cd /d "%~dp0"
if not exist ".godot\mono\temp\bin\Debug\DesktopPet.dll" (
  dotnet build DesktopPet.csproj || goto error
)
if not exist ".godot\imported\Liora_R12_Pet.glb-*.scn" (
  call tools\Godot\godot.cmd --headless --import --quit || goto error
)
start "" "tools\Godot\Godot_v4.7.2-stable_mono_win64.exe" --path "%CD%"
exit /b 0
:error
pause
exit /b 1
