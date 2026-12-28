# PC Quick Resume

Utilitário leve para Windows (C# / .NET 9, zero dependências externas) inspirado no *Quick Resume* dos consoles Xbox Series e no *Nyrna*, feito para quem joga via **Sunshine + Moonlight** (Switch, celular, notebook) e trabalha via **RDP** no mesmo usuário do Windows.

## Recursos incluídos

- **Até 3 slots de Quick Resume** com miniatura da tela capturada antes de pausar.
- **Sequência segura de pausa**: remove `Topmost` → minimiza com o processo vivo → oculta da barra de tarefas (limpa o desktop de trabalho) → congela threads (`NtSuspendProcess`) → despeja a RAM do jogo para o SSD (`EmptyWorkingSet`).
- **Troca inteligente**: retomar um slot com outro jogo aberto pausa automaticamente o jogo atual (mesmo com os 3 slots cheios).
- **Menu Home / Biblioteca multi-lojas integrada (sem Playnite)**: detecta automaticamente jogos instalados em **Steam**, **Epic Games**, **GOG**, **Xbox / PC Game Pass**, **Ubisoft Connect**, **EA App**, **Battle.net**, pasta `%LOCALAPPDATA%\PcQuickResume\Shortcuts` e jogos **fixados com 1 clique**.
- **Controle (`XInput`) + teclado**:
  - Controle: segure **`Select + R3`** (ou **`LB + RB + Select`**) por `0,45 s` para abrir/fechar o Overlay.
  - Dentro do Overlay: `D-Pad/Analógico` navega, **`[A]`** retoma/abre, **`[B]`** fecha, **`[X]`** pausa o jogo atual, **`[Y]`** encerra um slot, **`[LB/RB]`** troca de loja.
  - Teclado: **`Ctrl + Alt + Q`** (Overlay), **`Ctrl + Alt + P`** (pausa rápida), **`Ctrl + Alt + Shift + R`** (retomar todos em emergência).
- **Blindagem para RDP (`Session Guard`)**:
  - Pausa e oculta automaticamente jogos detectados abertos se uma sessão RDP conectar.
  - Botão **"Sair do RDP -> Moonlight"** executa `tscon.exe <SessionId> /dest:console`, devolvendo a sessão imediatamente para a GPU física sem derrubar a primeira conexão do Moonlight.
  - Botão **"Hibernar PC (0W)"** para desligar sem perder o progresso e religar via *Wake-on-LAN* do Moonlight.
- **Recuperação anti-órfãos**: salva os slots ativos em `%LOCALAPPDATA%\PcQuickResume\active-slots.json`.

## Scripts auxiliares (`scripts/`)

1. **`scripts/install-scheduled-task.ps1`** (rodar como Admin): registra inicialização automática elevada no logon (sem pop-up de UAC no Moonlight). Necessário para pausar jogos protegidos do **Xbox Game Pass** e rodar `tscon.exe` sem pedir senha.
2. **`scripts/enable-rdp-gpu-protection.ps1`** (rodar como Admin): ativa GPU física e driver WDDM no RDP + `TdrDelay = 10` (evita `DXGI_ERROR_DEVICE_REMOVED`).
3. **`scripts/sair-do-rdp-modo-moonlight.bat`** (rodar como Admin): atalho rápido para encerrar o expediente no RDP já devolvendo o PC para o modo Moonlight.

## Compilação e testes

```powershell
dotnet build PcQuickResume.sln -c Release
dotnet run --project tests\PcQuickResume.Tests\PcQuickResume.Tests.csproj -c Release --no-build
```
