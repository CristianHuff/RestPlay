# Remove a tarefa agendada RestPlay (e a antiga PcQuickResume, se existir).
foreach ($taskName in @('RestPlay', 'PcQuickResume')) {
    if (Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue) {
        Unregister-ScheduledTask -TaskName $taskName -Confirm:$false
        Write-Host "Tarefa agendada '$taskName' removida." -ForegroundColor Green
    }
}
