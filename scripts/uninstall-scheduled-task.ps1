# Remove a tarefa agendada PcQuickResume.
$taskName = 'PcQuickResume'
if (Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue) {
    Unregister-ScheduledTask -TaskName $taskName -Confirm:$false
    Write-Host "Tarefa agendada '$taskName' removida." -ForegroundColor Green
} else {
    Write-Host "Tarefa agendada '$taskName' não encontrada." -ForegroundColor Yellow
}
