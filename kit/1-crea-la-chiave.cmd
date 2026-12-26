@echo off
setlocal
title Sensor Plus - crea la chiave
set "K=%~dp0chiave-sensor-plus"
set "S=%SystemRoot%\System32\OpenSSH\ssh-keygen.exe"
if not exist "%S%" (
    echo Manca OpenSSH: Impostazioni, Sistema, Funzionalita' facoltative, aggiungi "Client OpenSSH".
    pause
    exit /b 1
)
if exist "%K%" (
    echo La chiave esiste gia': non la tocco.
    goto mostra
)
echo Scegli una password lunga. Mentre la scrivi non si vede niente: e' normale.
echo.
"%S%" -q -t ecdsa -b 256 -C sensor-plus -f "%K%"
if errorlevel 1 (
    echo Chiave non creata.
    pause
    exit /b 1
)
"%S%" -y -P "" -f "%K%" >nul 2>&1
if not errorlevel 1 (
    del "%K%" "%K%.pub"
    echo Senza password la chiave non protegge niente: l'ho cancellata. Rilancia e scegline una.
    pause
    exit /b 1
)
:mostra
type "%K%.pub" | clip
echo.
echo Questa riga e' PUBBLICA ed e' gia' copiata: incollala in chat.
echo.
type "%K%.pub"
echo.
echo Il file "chiave-sensor-plus" senza .pub e' SEGRETO: non mandarlo a nessuno, neanche in chat.
echo Fanne una copia su una chiavetta: se lo perdi non puoi piu' firmare gli aggiornamenti.
pause
