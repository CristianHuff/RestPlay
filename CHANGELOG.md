# Changelog

Todas as mudanças notáveis deste projeto serão documentadas neste arquivo.

O formato é baseado em [Keep a Changelog](https://keepachangelog.com/pt-BR/1.1.0/) e este projeto adere ao [Versionamento Semântico](https://semver.org/lang/pt-BR/).

## [0.3.0] - 2026-12-28

### Adicionado

- **Contador de Tempo Real Jogado (`PlaytimeTrackerService`)**: registra apenas os segundos efetivamente em execução (pausa automaticamente ao colocar no Quick Resume, ao bloquear o Windows ou ao entrar via RDP), persistido em `%LOCALAPPDATA%\PcQuickResume\playtime.json` com auto-save a cada 30 s.
- **Exibição de tempo na interface e ordenação**: badge `⏱ <tempo>` nos cards da biblioteca, tempo jogado nos cards dos 3 slots, contador ao vivo da sessão no cabeçalho e botão **`Ordenar`** (`Recentes` / `Mais jogados` / `A-Z`).
- **Histórico de Sessões editável (modal integrado ao Overlay e menu da bandeja)**: filtro por jogo, edição inline de minutos e observação, exclusão de sessões individuais (com confirmação rápida para sessões `> 15 min`), botão **`Limpar testes (< 5 min)`** e **`+ Sessão manual`**, recalculando automaticamente os totais.
- **Toggle opcional `"Fechar Steam ao pausar (parar horas)"` (`SteamClientController`)**: encerra `steam.exe` e `steamwebhelper.exe` (sem matar a árvore de processos filhos, preservando o jogo congelado!) quando não há outro jogo Steam ativo (ignorando utilitários como `Wallpaper Engine` e `SteamVR`), e reabre `steam.exe -silent` automaticamente ao retomar um slot da Steam.

## [0.2.0] - 2026-12-28

### Adicionado

- **Sincronização automática de capas com a Ludoteca (`winsqlite3.dll`)**: leitura somente-leitura de `E:\Games e Consoles\ludoteca\data\ludoteca.db` e `data\covers\`, com fallback para o cache local da Steam (`appcache\librarycache`), imagens de `MicrosoftGame.config` (Xbox) e extração em cache de ícones `.exe`.
- **Suporte universal a controles (`XInput` + `WinMM / DirectInput`)**: corrige a detecção do Nintendo Switch via Sunshine/Moonlight (que emula DualShock 4 `VID 0x054C`), com filtro para ignorar volantes/pedais de Sim Racing, badge ao vivo do controle conectado no cabeçalho, novo combo rápido **`L1 + R1 + Baixo`** (além de `Select + R3`, `L1 + R1 + Select` e `Home/PS` segurado) e opção **`Inverter A/B (layout Nintendo Switch)`**.
- **Detecção ampliada de lojas e jogos avulsos**: suporte a `.GamingRoot` no Xbox/Game Pass (`D:\Xbox`), varredura multi-árvore e subpasta até 2 níveis para Battle.net/Blizzard (`D:\Blizzard`), fallback `goggame-*.info` (GOG), `settings.yaml` (Ubisoft Connect), SQLite do Amazon Games e pastas configuráveis (`D:\Recompilados`, `E:\Games e Consoles\Recompilados`, `D:\Abandoware`, `D:\wow`) com botão **`+ Pasta de jogos`**.
- **Cards verticais estilo console e UX**: miniaturas de capa com gradiente, rolagem automática (`BringIntoView`) ao navegar pelo controle, toggle **`Ocultar VR/Tools`**, botão **`Elevar p/ Admin`** no cabeçalho quando em usuário padrão e `ForceForegroundWindow` ao abrir o Overlay.

### Corrigido

- Adicionado `Antigravity` à lista de processos ignorados para não ser confundido com jogo em execução.
- Corrigida a detecção de jogos do Battle.net e Xbox que estavam fora de `WOW6432Node` ou `XboxGames`.

## [0.1.0] - 2026-12-28

### Adicionado

- **Motor de suspensão e retomada (até 3 slots)**: congelamento seguro de processos (`NtSuspendProcess` / `NtResumeProcess`), despejo de memória RAM para o SSD (`K32EmptyWorkingSet`), remoção temporária de `WS_EX_TOPMOST`, minimização antes do congelamento para evitar janela fantasma no DWM, ocultação da barra de tarefas (`SW_HIDE`) e recuperação anti-órfãos via `active-slots.json`.
- **Troca inteligente entre jogos**: retomar um slot com outro jogo ativo pausa automaticamente o jogo em execução, mesmo com os 3 slots ocupados.
- **Overlay estilo console (WPF) e bandeja do sistema (`NotifyIcon`)**: interface escura com miniaturas capturadas (`PrintWindow` com fallback `CopyFromScreen`), ícone gerado dinamicamente em memória, suporte a `--show-overlay` com IPC de instância única, navegação completa por controle `XInput` (`Select + R3` ou `LB + RB + Select` por `0,45 s`) e atalhos globais de teclado (`Ctrl + Alt + Q`, `Ctrl + Alt + P`, `Ctrl + Alt + Shift + R`).
- **Biblioteca multi-lojas integrada (local, sem login)**: auto-descoberta de jogos instalados em Steam, Epic Games, GOG, Xbox / PC Game Pass, Ubisoft Connect, EA App, Battle.net, pasta `%LOCALAPPDATA%\PcQuickResume\Shortcuts` e fixação rápida do jogo ativo na biblioteca.
- **Blindagem de sessão RDP (`Session Guard`)**: detecção de eventos `WTSRegisterSessionNotification` com pausa automática de jogos ao conectar via RDP, atalho `tscon.exe <SessionId> /dest:console` para devolver a sessão à GPU física (`Console`), botão de hibernação (`0W`, compatível com *Wake-on-LAN*) e proteção contra reinício suave via `ShutdownBlockReasonCreate`.
- **Scripts auxiliares (`scripts/`)**: `install-scheduled-task.ps1` (elevação silenciosa com `SeDebugPrivilege` no logon), `uninstall-scheduled-task.ps1`, `enable-rdp-gpu-protection.ps1` e `sair-do-rdp-modo-moonlight.bat`.
- **Suíte de testes automatizados (`PcQuickResume.Tests`)**: testes unitários de parsers (Steam, Epic, Xbox), smoke test do scanner local e teste ponta-a-ponta do ciclo de pausa, redução de RAM, persistência e retomada.
