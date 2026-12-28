@echo off
title Sair do RDP - Modo Moonlight
echo Devolvendo a sessao atual para a placa de video fisica (Console)...
for /f "tokens=3" %%i in ('query session ^| findstr /C:"Active" /C:"Ativo"') do (
    echo Redirecionando sessao %%i para /dest:console...
    %windir%\System32\tscon.exe %%i /dest:console
)
