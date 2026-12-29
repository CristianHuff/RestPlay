# Restaura o comportamento padrão do Windows para troca de idioma/teclado (Alt+Shift).

$path = 'HKCU:\Keyboard Layout\Toggle'
if (-not (Test-Path $path)) {
    New-Item -Path $path -Force | Out-Null
}

Set-ItemProperty -Path $path -Name 'Hotkey' -Type String -Value '1'
Set-ItemProperty -Path $path -Name 'Language Hotkey' -Type String -Value '1'
Set-ItemProperty -Path $path -Name 'Layout Hotkey' -Type String -Value '2'

Write-Host 'Atalhos padrao de troca de teclado restaurados.' -ForegroundColor Green
