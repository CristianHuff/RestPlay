# Executar como Administrador quando quiser habilitar GPU física e WDDM no RDP.
# Isso ajuda a evitar crashes DXGI_ERROR_DEVICE_REMOVED em jogos DirectX ao conectar via RDP.

$tsPolicyPath = 'HKLM:\SOFTWARE\Policies\Microsoft\Windows NT\Terminal Services'
if (-not (Test-Path $tsPolicyPath)) {
    New-Item -Path $tsPolicyPath -Force | Out-Null
}

# Usar o adaptador gráfico padrão de hardware para todas as sessões RDP
Set-ItemProperty -Path $tsPolicyPath -Name 'bEnumerateHWBeforeSW' -Type DWord -Value 1

# Usar driver de vídeo gráfico WDDM para conexões RDP
Set-ItemProperty -Path $tsPolicyPath -Name 'fEnableWddmDriver' -Type DWord -Value 1

# Aumentar TdrDelay para 10s (reduz resets de GPU em trocas rápidas de sessão)
$gfxPath = 'HKLM:\SYSTEM\CurrentControlSet\Control\GraphicsDrivers'
if (-not (Test-Path $gfxPath)) {
    New-Item -Path $gfxPath -Force | Out-Null
}
Set-ItemProperty -Path $gfxPath -Name 'TdrDelay' -Type DWord -Value 10

Write-Host 'Políticas de GPU/WDDM no RDP e TdrDelay=10 aplicados com sucesso.' -ForegroundColor Green
Write-Host 'Reinicie o PC para garantir que todas as políticas entrem em vigor.' -ForegroundColor Yellow
