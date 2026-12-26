@echo off
setlocal
title Sensor Plus - firma la release
set "K=%~dp0chiave-sensor-plus"
set "S=%SystemRoot%\System32\OpenSSH\ssh-keygen.exe"
set "F=%~1"
if "%F%"=="" set "F=%~dp0SHA256SUMS.txt"
if not exist "%F%" (
    echo Metti SHA256SUMS.txt in questa cartella, oppure trascinalo sopra 2-firma.cmd.
    pause
    exit /b 1
)
if not exist "%K%" (
    echo Manca la chiave: prima 1-crea-la-chiave.cmd.
    pause
    exit /b 1
)
echo Stai per firmare questo elenco:
echo.
type "%F%"
echo.
if exist "%F%.sig" del "%F%.sig"
rem una chiave ripresa dalla chiavetta torna leggibile solo da te, altrimenti OpenSSH la rifiuta
icacls "%K%" /inheritance:r /grant:r "%USERDOMAIN%\%USERNAME%:F" >nul
"%S%" -Y sign -n sensor-plus-release -f "%K%" "%F%"
if not exist "%F%.sig" (
    echo Firma non fatta.
    pause
    exit /b 1
)
type "%F%.sig" | clip
echo.
echo Firma fatta e gia' copiata: incollala in chat.
pause
