# PC Quick Resume

Utilitário leve, gratuito e de código aberto (**GNU GPLv3**) para Windows (C# / .NET 9, zero dependências NuGet externas), inspirado no *Quick Resume* dos consoles Xbox Series e no *Nyrna*. Criado para pausar jogos longos offline sem save livre, alternar entre até 3 jogos e liberar recursos da máquina (CPU, GPU e RAM) para quem precisa realizar outras tarefas ao mesmo tempo — com suporte completo a **Sunshine + Moonlight** (Nintendo Switch, celular, notebook ou TV 4K) e **RDP**.

## Recursos principais

- **Até 3 slots de Quick Resume** com miniatura capturada antes de pausar e troca inteligente (retomar um slot com outro jogo aberto pausa o jogo atual automaticamente).
- **Sequência segura de pausa**: remove `Topmost` → libera o cursor (`ClipCursor`) → minimiza com o processo vivo → oculta da barra de tarefas → congela threads (`NtSuspendProcess`) → despeja a RAM do jogo para o SSD (`EmptyWorkingSet`).
- **Armazenamento portátil (`.\data\`)**: configurações, histórico de sessões, capas em cache, atalhos, slots ativos e atualizações ficam dentro da pasta `data\` junto do app (com fallback automático para `%LOCALAPPDATA%\PcQuickResume` apenas se o diretório for somente-leitura).
- **Biblioteca multi-lojas + emuladores + pastas customizadas**:
  - Auto-descoberta de jogos instalados em **Steam**, **Epic Games**, **GOG**, **Xbox / PC Game Pass**, **Ubisoft Connect**, **EA App**, **Battle.net**, **Amazon Games**, atalhos em `.\data\Shortcuts` e pastas configuráveis pelo usuário (com botão **Detectar nos discos**).
  - Reconhecimento automático de emuladores populares (**RetroArch**, **PCSX2**, **RPCS3**, **Dolphin**, **DuckStation**, **PPSSPP**, **Cemu**, **Ryujinx**, **Azahar/Citra**, **melonDS**, **mGBA**, **xemu**, **Xenia**, **shadPS4**, **Vita3K**, **Flycast**, **MAME**, **DOSBox**, **ScummVM**).
  - **Abas dinâmicas com contadores**: lojas sem jogos instalados ficam ocultas automaticamente.
- **Capas automáticas da Web + cache offline**: busca capas em segundo plano na Steam pública e catálogo GOG (com suporte opcional a API Key do **SteamGridDB**), além de permitir trocar a capa manualmente por arquivo local.
- **Modal de detalhes do jogo**: clicar/confirmar num card abre uma janela com capa grande, tempo total, histórico filtrado do jogo (editar/excluir/+ sessão manual), botão **`▶ Jogar agora`** (ou **`▶ Retomar do Slot X`** se já pausado), *Fixar/Desafixar*, *Ocultar*, *Abrir pasta* e exceção individual *"Manter Steam aberta ao pausar este jogo"*.
- **Controle universal (`XInput` + `WinMM / DirectInput`), toque e teclado**:
  - Controle global: segure **`L + R + ⬇`** (abrir/fechar Menu Dash), **`L + R + ⬆`** (**Fast Pause** direto de dentro do jogo) ou **`L + R + ➡`** (**Fast Resume** do último slot pausado). Também aceita `Select + R3`, `L + R + Select` e botão **`Home / PS`**.
  - Perfis adaptativos (`Auto` detecta Switch em `720p`, PlayStation/DS4, Xbox ou Teclado) e rolagem por toque/arrasto para o *Touch Mode* do Moonlight.
  - Teclado blindado via `GetAsyncKeyState` (imune a `AltGr` e sequestro de jogos como *id Tech 5*): **`Ctrl + Shift + Q` / `Ctrl + F9`** (Overlay), **`Ctrl + Shift + P` / `Ctrl + F10`** (Pausa rápida) e **`Ctrl + Alt + Shift + R`** (Retomar todos em emergência).
- **Opções com ajuda contextual e auto-update**:
  - Ícone **`ⓘ`** e painel descritivo dentro de **`⚙ Opções`** explicando cada opção (inclusive *"Fechar Steam ao pausar"*).
  - Modal **`ⓘ Sobre`** com créditos, links, pasta de dados e atualização automática via **GitHub Releases** (preservando `.\data\` e bloqueando restart se houver jogos pausados nos slots).
- **Blindagem de sessão RDP (`Session Guard`)**: pausa automática ao conectar via RDP, atalho **`tscon`** (*Sair do RDP -> Moonlight*) e botão **Hibernar (0W)** compatível com *Wake-on-LAN*.

## Scripts auxiliares (`scripts/`)

1. **`scripts/install-scheduled-task.ps1`** (rodar como Admin): registra inicialização automática elevada no logon (sem pop-up de UAC no Moonlight).
2. **`scripts/enable-rdp-gpu-protection.ps1`** (rodar como Admin): ativa GPU física e driver WDDM no RDP + `TdrDelay = 10`.
3. **`scripts/sair-do-rdp-modo-moonlight.bat`** (rodar como Admin): encerra o RDP devolvendo a sessão imediatamente para o modo Moonlight.
4. **`scripts/disable-alt-shift-layout-hotkey.ps1`**: desativa o atalho `Alt + Shift` / `Ctrl + Shift` de troca acidental de idioma em jogos FPS (mantendo `Win + Espaço`). Use `scripts/restore-alt-shift-layout-hotkey.ps1` para desfazer.

## Compilação e testes

```powershell
dotnet build PcQuickResume.sln -c Release
dotnet run --project tests\PcQuickResume.Tests\PcQuickResume.Tests.csproj -c Release --no-build
```

## Créditos e licença

Idealizado e desenvolvido por **Cristian Huff** ([GitHub](https://github.com/CristianHuff)).

Distribuído sob a licença **GNU General Public License v3.0 (GPLv3)** — consulte o arquivo [LICENSE](LICENSE) para detalhes.
