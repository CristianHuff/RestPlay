# Registra o PcQuickResume para iniciar no logon com privilégio de Administrador (sem popup de UAC).
# Isso permite pausar/esvaziar RAM de jogos protegidos do Xbox Game Pass e rodar tscon.exe direto.

param(
    [string]$ExePath = (Join-Path $PSScriptRoot '..\src\PcQuickResume\bin\x64\Release\net9.0-windows\PcQuickResume.exe')
)

$resolved = (Resolve-Path $ExePath -ErrorAction SilentlyContinue)
if (-not $resolved) {
    $fallback = Join-Path $PSScriptRoot '..\src\PcQuickResume\bin\Release\net9.0-windows\PcQuickResume.exe'
    $resolved = Resolve-Path $fallback -ErrorAction Stop
}

$taskName = 'PcQuickResume'
$action = New-ScheduledTaskAction -Execute $resolved.Path -WorkingDirectory (Split-Path $resolved.Path -Parent)
$trigger = New-ScheduledTaskTrigger -AtLogOn -User $env:USERNAME
$principal = New-ScheduledTaskPrincipal -UserId "$env:USERDOMAIN\$env:USERNAME" -LogonType Interactive -RunLevel Highest
$settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit (New-TimeSpan -Seconds 0)

Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $trigger -Principal $principal -Settings $settings -Force | Out-Null
Write-Host "Tarefa agendada '$taskName' registrada para: $($resolved.Path)" -ForegroundColor Green
Write-Host "Ela iniciará automaticamente no seu próximo logon com SeDebugPrivilege." -ForegroundColor Cyan
