# Changelog

Todas as mudanças notáveis deste projeto serão documentadas neste arquivo.

O formato é baseado em [Keep a Changelog](https://keepachangelog.com/pt-BR/1.1.0/) e este projeto adere ao [Versionamento Semântico](https://semver.org/lang/pt-BR/).

## [0.1.0] - 2026-12-28

### Adicionado

- **Motor de suspensão e retomada (até 3 slots)**: congelamento seguro de processos (`NtSuspendProcess` / `NtResumeProcess`), despejo de memória RAM para o SSD (`K32EmptyWorkingSet`), remoção temporária de `WS_EX_TOPMOST`, minimização antes do congelamento para evitar janela fantasma no DWM, ocultação da barra de tarefas (`SW_HIDE`) e recuperação anti-órfãos via `active-slots.json`.
- **Troca inteligente entre jogos**: retomar um slot com outro jogo ativo pausa automaticamente o jogo em execução, mesmo com os 3 slots ocupados.
- **Overlay estilo console (WPF) e bandeja do sistema (`NotifyIcon`)**: interface escura com miniaturas capturadas (`PrintWindow` com fallback `CopyFromScreen`), ícone gerado dinamicamente em memória, suporte a `--show-overlay` com IPC de instância única, navegação completa por controle `XInput` (`Select + R3` ou `LB + RB + Select` por `0,45 s`) e atalhos globais de teclado (`Ctrl + Alt + Q`, `Ctrl + Alt + P`, `Ctrl + Alt + Shift + R`).
- **Biblioteca multi-lojas integrada (local, sem login)**: auto-descoberta de jogos instalados em Steam, Epic Games, GOG, Xbox / PC Game Pass, Ubisoft Connect, EA App, Battle.net, pasta `%LOCALAPPDATA%\PcQuickResume\Shortcuts` e fixação rápida do jogo ativo na biblioteca.
- **Blindagem de sessão RDP (`Session Guard`)**: detecção de eventos `WTSRegisterSessionNotification` com pausa automática de jogos ao conectar via RDP, atalho `tscon.exe <SessionId> /dest:console` para devolver a sessão à GPU física (`Console`), botão de hibernação (`0W`, compatível com *Wake-on-LAN*) e proteção contra reinício suave via `ShutdownBlockReasonCreate`.
- **Scripts auxiliares (`scripts/`)**: `install-scheduled-task.ps1` (elevação silenciosa com `SeDebugPrivilege` no logon), `uninstall-scheduled-task.ps1`, `enable-rdp-gpu-protection.ps1` e `sair-do-rdp-modo-moonlight.bat`.
- **Suíte de testes automatizados (`PcQuickResume.Tests`)**: testes unitários de parsers (Steam, Epic, Xbox), smoke test do scanner local e teste ponta-a-ponta do ciclo de pausa, redução de RAM, persistência e retomada.
