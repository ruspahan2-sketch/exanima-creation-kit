@echo off
rem Builds the ECK runtime module (loaded by the kit into the game of its test copy) with MSVC: bin\eck_runtime.dll
setlocal
set VCVARS=
for /d %%e in ("%ProgramFiles%\Microsoft Visual Studio\2022\*" "%ProgramFiles(x86)%\Microsoft Visual Studio\2022\*" "%ProgramFiles%\Microsoft Visual Studio\18\*") do if exist "%%~e\VC\Auxiliary\Build\vcvars64.bat" set "VCVARS=%%~e\VC\Auxiliary\Build\vcvars64.bat"
if not defined VCVARS (echo MSVC x64 tools not found & exit /b 2)
call "%VCVARS%" >nul 2>nul
where cl >nul 2>nul || (echo cl.exe not found after vcvars64 & exit /b 2)
rem vcvars does not always find the Windows SDK (vswhere lists no instance here): take the newest one by folder
if not defined WindowsSdkDir (
  set "SDK=%ProgramFiles(x86)%\Windows Kits\10"
  for /d %%v in ("%ProgramFiles(x86)%\Windows Kits\10\Include\10.*") do set "SDKVER=%%~nxv"
)
if not defined WindowsSdkDir (
  if not defined SDKVER (echo Windows SDK not found & exit /b 2)
  call set "INCLUDE=%%INCLUDE%%;%%SDK%%\Include\%%SDKVER%%\ucrt;%%SDK%%\Include\%%SDKVER%%\um;%%SDK%%\Include\%%SDKVER%%\shared"
  call set "LIB=%%LIB%%;%%SDK%%\Lib\%%SDKVER%%\ucrt\x64;%%SDK%%\Lib\%%SDKVER%%\um\x64"
)
cd /d "%~dp0"
if not exist bin mkdir bin
if not exist obj mkdir obj
cl /nologo /c /O2 /W0 /MT /GS /EHs-c- /DNDEBUG thirdparty\meshoptimizer\simplifier.cpp thirdparty\meshoptimizer\allocator.cpp /Foobj\ >nul || exit /b 1
rem (what the shaders of the editor and of the module have in common: vcvars does not always find the resource compiler either)
set "RC=rc"
where rc >nul 2>nul || for /d %%v in ("%ProgramFiles(x86)%\Windows Kits\10\bin\10.*") do set "RC=%%~v\x64\rc.exe"
"%RC%" /nologo /fo obj\eck_looks.res eck_looks.rc || exit /b 1
rem (/utf-8: eck_skills.c, eck_menu.c and eck_mods.c have Russian words in them)
cl /nologo /utf-8 /O2 /W4 /WX /MT /GS /LD eck_runtime.c eck_abilities.c eck_moves.c eck_play.c eck_words.c eck_hero.c eck_motions.c eck_body.c eck_time.c eck_camera.c eck_camera_sky.c eck_air.c eck_far.c eck_sky.c eck_ground.c eck_water.c eck_water_draw.c eck_deep.c eck_mend.c eck_open.c eck_hill.c eck_fast.c eck_hide.c eck_shade.c eck_skin.c eck_ceiling.c eck_vault.c eck_saves.c eck_keep.c eck_trade.c eck_net.c eck_awake.c eck_fallen.c eck_things.c eck_stores.c eck_roles.c eck_powers.c eck_alarm.c eck_cloth.c eck_uses.c eck_wire.c eck_form.c eck_menu.c eck_mods.c eck_slots.c eck_slotfile.c eck_skills.c obj\simplifier.obj obj\allocator.obj obj\eck_looks.res /Foobj\ /Fdobj\ /Fe:bin\eck_runtime.dll /link /IMPLIB:obj\eck_runtime.lib /MAP:obj\eck_runtime.map /DYNAMICBASE /NXCOMPAT kernel32.lib user32.lib ws2_32.lib || exit /b 1
echo built bin\eck_runtime.dll
