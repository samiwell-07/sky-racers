@echo off
rem Builds and starts the Godot version of Sky Racers. Double-click to play.
setlocal
if exist "%LOCALAPPDATA%\Microsoft\dotnet\dotnet.exe" (
	set "DOTNET_ROOT=%LOCALAPPDATA%\Microsoft\dotnet"
	set "PATH=%LOCALAPPDATA%\Microsoft\dotnet;%PATH%"
)
if not defined GODOT for /f "delims=" %%G in ('dir /s /b "%LOCALAPPDATA%\Microsoft\WinGet\Packages\*mono_win64.exe" 2^>nul') do set "GODOT=%%G"
if not defined GODOT (
	echo Godot 4.8 with .NET was not found. Install it, or set GODOT to its .exe file.
	pause
	exit /b 1
)
echo Building...
dotnet build "%~dp0godot\SkyRacers.csproj" --nologo -v q
if errorlevel 1 (
	pause
	exit /b 1
)
if not exist "%~dp0godot\.godot\imported" "%GODOT%" --headless --path "%~dp0godot" --import
start "" "%GODOT%" --path "%~dp0godot"
