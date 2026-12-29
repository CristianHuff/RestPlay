# PC Quick Resume

Utilitário leve para Windows (C# / .NET 9, zero dependências externas) inspirado no *Quick Resume* dos consoles Xbox Series e no *Nyrna*, feito para quem joga via **Sunshine + Moonlight** (Switch, celular, notebook) e trabalha via **RDP** no mesmo usuário do Windows.

## Recursos incluídos

- **Até 3 slots de Quick Resume** com miniatura da tela capturada antes de pausar.
- **Sequência segura de pausa**: remove `Topmost` → minimiza com o processo vivo → oculta da barra de tarefas (limpa o desktop de trabalho) → congela threads (`NtSuspendProcess`) → despeja a RAM do jogo para o SSD (`EmptyWorkingSet`).
- **Troca inteligente**: retomar um slot com outro jogo aberto pausa automaticamente o jogo atual (mesmo com os 3 slots cheios).
- **Menu Home / Biblioteca multi-lojas integrada (sem Playnite)**: detecta automaticamente jogos instalados em **Steam**, **Epic Games**, **GOG**, **Xbox / PC Game Pass**, **Ubisoft Connect**, **EA App**, **Battle.net**, **Amazon Games**, pasta `%LOCALAPPDATA%\PcQuickResume\Shortcuts`, pastas customizadas (`+ Pasta de jogos`) e jogos **fixados com 1 clique**, com capas sincronizadas da **Ludoteca** / loja / ícone `.exe`.
- **Contador de Tempo Real Jogado + Histórico de Sessões**: soma apenas tempo real (pausa no Quick Resume, bloqueio do Windows e RDP), exibe tempo nos cards/slots/cabeçalho, ordena por **Recentes / Mais jogados / A-Z** e permite **editar**, **excluir**, **adicionar sessão manual** e **limpar sessões de teste (`< 5 min`)**.
- **Toggle `"Fechar Steam ao pausar (parar horas)"`**: encerra apenas `steam.exe`/`steamwebhelper.exe` (preservando o jogo congelado) quando nenhum outro jogo Steam está rodando e reabre a Steam automaticamente ao retomar o slot.
- **Controle universal (`XInput` + `WinMM / DirectInput`) + teclado**:
  - Funciona tanto com controles Xbox (`XInput`) quanto com **DualShock 4 / Nintendo Switch emulado pelo Sunshine** (ignorando volantes/pedais de Sim Racing).
  - Controle: segure **`L1 + R1 + Baixo`** (recomendado no Switch), **`Select + R3`**, **`L1 + R1 + Select`** ou o botão **`Home / PS`** para abrir/fechar o Overlay.
  - Dentro do Overlay: `D-Pad/Analógico` navega (com rolagem automática), **`[A]`** retoma/abre, **`[B]`** fecha, **`[X]`** pausa o jogo atual, **`[Y]`** encerra um slot, **`[LB/RB]`** troca de loja. Há toggle **`Inverter A/B (layout Nintendo Switch)`** no topo da biblioteca.
  - Teclado (blindado via `GetAsyncKeyState` + `RegisterHotKey`, imune a `AltGr` e sequestro de jogos como *Wolfenstein*): **`Ctrl + Shift + Q`** ou **`Ctrl + F9`** (Overlay), **`Ctrl + Shift + P`** ou **`Ctrl + F10`** (pausa rápida), **`Ctrl + Alt + Shift + R`** (retomar todos em emergência).
- **Proteção de acentos e cursor (`InputGuardService`)**: libera automaticamente o mouse preso (`ClipCursor`), restaura o layout com acentos (`US-International`) e remove o layout bruto `0x04090409` injetado por jogos *id Tech 5*.
- **Blindagem para RDP (`Session Guard`)**:
  - Pausa e oculta automaticamente jogos detectados abertos se uma sessão RDP conectar.
  - Botão **"Sair do RDP -> Moonlight"** executa `tscon.exe <SessionId> /dest:console`, devolvendo a sessão imediatamente para a GPU física sem derrubar a primeira conexão do Moonlight.
  - Botão **"Hibernar PC (0W)"** para desligar sem perder o progresso e religar via *Wake-on-LAN* do Moonlight.
- **Recuperação anti-órfãos**: salva os slots ativos em `%LOCALAPPDATA%\PcQuickResume\active-slots.json`.

## Scripts auxiliares (`scripts/`)

1. **`scripts/install-scheduled-task.ps1`** (rodar como Admin): registra inicialização automática elevada no logon (sem pop-up de UAC no Moonlight). Necessário para pausar jogos protegidos do **Xbox Game Pass** e rodar `tscon.exe` sem pedir senha.
2. **`scripts/enable-rdp-gpu-protection.ps1`** (rodar como Admin): ativa GPU física e driver WDDM no RDP + `TdrDelay = 10` (evita `DXGI_ERROR_DEVICE_REMOVED`).
3. **`scripts/sair-do-rdp-modo-moonlight.bat`** (rodar como Admin): atalho rápido para encerrar o expediente no RDP já devolvendo o PC para o modo Moonlight.
4. **`scripts/disable-alt-shift-layout-hotkey.ps1`**: desativa o atalho `Alt + Shift` / `Ctrl + Shift` de troca acidental de idioma em jogos FPS (mantendo `Win + Espaço`). Use `scripts/restore-alt-shift-layout-hotkey.ps1` para desfazer.

## Compilação e testes

```powershell
dotnet build PcQuickResume.sln -c Release
dotnet run --project tests\PcQuickResume.Tests\PcQuickResume.Tests.csproj -c Release --no-build
```
