@echo off
setlocal
REM PoC runner: compiles ApogeeMicPoc.cs in this folder
REM and records 3 seconds from the WinUSB-bound Apogee MiC (PID_000B or
REM PID_001B) at 48 kHz by default. No elevation needed
REM (PoC only uses WinUSB user-mode APIs). Results are written to
REM poc-result.txt in this folder.
set "OUT=build_out"
if not exist "%OUT%" mkdir "%OUT%"
echo === Apogee MiC PoC run %DATE% %TIME% === > poc-result.txt
"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /platform:x64 /optimize /target:exe /out:"%OUT%\ApogeeMicPoc.exe" "ApogeeMicPoc.cs" >> poc-result.txt 2>&1
if errorlevel 1 (
  echo COMPILE FAILED - see poc-result.txt >> poc-result.txt
  echo COMPILE FAILED. See poc-result.txt in this folder.
  pause
  exit /b 1
)
echo compile OK >> poc-result.txt
echo. >> poc-result.txt
echo === PoC capture started %DATE% %TIME% === >> poc-result.txt
".\%OUT%\ApogeeMicPoc.exe" >> poc-result.txt 2>&1
echo PoC exit code: %ERRORLEVEL% >> poc-result.txt
echo. >> poc-result.txt
echo === Done %DATE% %TIME% === >> poc-result.txt
type poc-result.txt
echo.
echo poc-result.txt written. You can close this window.
pause
exit /b 0
