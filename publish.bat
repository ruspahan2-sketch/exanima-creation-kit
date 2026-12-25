@echo off
rem Builds the whole kit into dist\ECK: the module of the game (MSVC x64), the editor, the command line, the installer of mods (.NET SDK 8 or newer)
setlocal
cd /d "%~dp0"
set OUT=dist\ECK
if exist %OUT%\userdata (echo %OUT% is in use: it has your settings. Move it away first & exit /b 1)
if exist %OUT% rmdir /s /q %OUT%
call src\Eck.Runtime\build.bat || exit /b 1
cd /d "%~dp0"
dotnet publish src\Eck.Editor\Eck.Editor.csproj -c Release -r win-x64 --self-contained -o %OUT% -nologo -v q || exit /b 1
dotnet publish src\Eck.Cli\Eck.Cli.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o %OUT%\cli -nologo -v q || exit /b 1
dotnet publish src\Eck.ModInstaller\Eck.ModInstaller.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o %OUT%\installer -nologo -v q || exit /b 1
for %%f in (BepuPhysics-Apache-2.0 ExCamera-MIT RussianLetters-OFL-1.1 meshoptimizer-MIT) do copy /y docs\licenses\%%f.txt %OUT%\ >nul
for %%f in (ExCamera-MIT RussianLetters-OFL-1.1 meshoptimizer-MIT) do copy /y docs\licenses\%%f.txt %OUT%\installer\ >nul
copy /y THIRD_PARTY.md %OUT%\ >nul
copy /y src\Eck.Editor\Assets\fonts\TenorSans-OFL.txt %OUT%\ >nul
del /s /q %OUT%\*.pdb >nul 2>nul
echo done: %OUT%\ExanimaCreationKit.exe
