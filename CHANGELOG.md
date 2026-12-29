# Changelog

Todas as mudanças notáveis deste projeto serão documentadas neste arquivo.

O formato é baseado em [Keep a Changelog](https://keepachangelog.com/pt-BR/1.1.0/) e este projeto adere ao [Versionamento Semântico](https://semver.org/lang/pt-BR/).

## [0.5.0] - 2026-12-29

### Adicionado

- **Layout responsivo multi-resolução (`720p HD Switch/Celular`, `1080p Full HD`, `4K TV` e `NVIDIA Surround`)**: cabeçalho em 2 colunas sem colisão, `MaxWidth="1840"` centralizado em telas ultrawide/Surround, escala proporcional (`ScaleTransform`) acima de `1200p` (4K), slots vazios compactos em `720p`, cards adaptativos (`144×194` em HD vs `174×234` em Full HD+) e rodapé sem cortes.
- **Experiência nativa por Toque (Moonlight Touch Mode)**: rolagem fluida por arrasto do dedo (`PanningMode` + `AttachDragScroll` com supressão de toque acidental acima de `10 px`) na grade de capas, nas abas horizontais de lojas e no histórico de sessões, botões maiores e toque em slot vazio para pausar o jogo atual.
- **Fast Pause e Fast Resume globais no controle**: **`L + R + ⬆`** (Fast Pause/Quick Save direto de dentro do jogo, abrindo o Dash com o slot salvo) e **`L + R + ➡`** (Fast Resume do último slot pausado), além de **`L + R + ⬇`** para abrir/fechar o Menu Dash.
- **Perfis adaptativos de botões (`DevicePromptHelper`)**: auto-detecção (`Switch` em `1280×720` com controle, `PlayStation` para DS4, `Xbox` para XInput, `Teclado` sem controle) ou seleção manual com 1 toque (`Auto` / `Switch` / `Xbox` / `PlayStation` / `Teclado`), atualizando todos os rótulos, dicas do rodapé e guia de atalhos.
- **Modal `⚙ Opções & Sistema`**: reúne seletor de perfil, guia completo de atalhos do dispositivo ativo, preferências e ações de sistema (mantendo a barra principal limpa no Switch).

### Alterado

- Texto de memória nos slots simplificado para `Liberou X MB` (mais legível em telas HD).

## [0.4.0] - 2026-12-28

### Adicionado

- **Detecção de atalhos via estado físico (`GetAsyncKeyState`, `InputGuardService`)**: contorna jogos que sequestram o teclado via *DirectInput* exclusivo, *RawInput* (`RIDEV_NOHOTKEYS`) ou *id Tech 5* (como *Wolfenstein: The Old Blood*), sem interferir em *dead keys*/acentos e com cooldown de `400 ms` contra disparo duplo com `RegisterHotKey`.
- **Novos atalhos imunes a `AltGr` (`US-International`) e RDP**: **`Ctrl + Shift + Q`** e **`Ctrl + F9`** para abrir/fechar o Overlay, **`Ctrl + Shift + P`** e **`Ctrl + F10`** para pausa rápida (mantendo `LeftCtrl + LeftAlt + Q/P` ignorando `AltGr`).
- **`Keyboard & Cursor Guard`**: libera automaticamente o cursor preso (`ClipCursor(IntPtr.Zero)`) ao abrir o Overlay/pausar jogos, restaura o layout `US-International` com acentos (`0xF0010416`) e remove (`UnloadKeyboardLayout`) o layout intruso `0x04090409` sem *dead keys* injetado por motores como *id Tech 5*. Inclui botão **`Restaurar acentos`**, checkbox **`Proteger acentos/teclado`** e opção no menu da bandeja.
- **Scripts auxiliares de teclado**: `scripts/disable-alt-shift-layout-hotkey.ps1` e `scripts/restore-alt-shift-layout-hotkey.ps1` (evitam troca acidental de idioma ao apertar `Alt + Shift` em FPS, mantendo `Win + Espaço`).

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
