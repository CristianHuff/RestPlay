# Desativa a troca acidental de idioma/teclado ao apertar Alt+Shift ou Ctrl+Shift dentro de jogos.
# Mantém Win+Espaço funcionando normalmente para trocar layout quando você quiser.

$path = 'HKCU:\Keyboard Layout\Toggle'
if (-not (Test-Path $path)) {
    New-Item -Path $path -Force | Out-Null
}

# "3" = Não atribuído (Disabled)
Set-ItemProperty -Path $path -Name 'Hotkey' -Type String -Value '3'
Set-ItemProperty -Path $path -Name 'Language Hotkey' -Type String -Value '3'
Set-ItemProperty -Path $path -Name 'Layout Hotkey' -Type String -Value '3'

Write-Host 'Atalhos Alt+Shift / Ctrl+Shift de troca de teclado desativados.' -ForegroundColor Green
Write-Host 'O atalho Win+Espaco continua ativo. Faca logoff/login para garantir efeito imediato em todos os apps.' -ForegroundColor Yellow
