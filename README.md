# RestPlay

**[🇧🇷 Português (BR)](#-português-br) • [🇺🇸 English](#-english)**

---

## 🇧🇷 Português (BR)

Utilitário leve, gratuito e de código aberto (**GNU GPLv3**) para Windows (C# / .NET 9, zero dependências NuGet externas), inspirado no **modo descanso do PS5 e do Nintendo Switch**. Criado para pausar jogos longos offline sem save livre, alternar entre até 3 jogos e liberar recursos da máquina (CPU, GPU e RAM) para quem precisa realizar outras tarefas ao mesmo tempo — com suporte completo a **Sunshine + Moonlight** (Nintendo Switch, celular, notebook ou TV 4K) e **RDP**.

### Recursos principais

- **Slots configuráveis e modo `∞ Sem limite`** com miniatura capturada antes de pausar, carrossel horizontal adaptativo para `4+` slots, indicador de memória virtual livre (`GlobalMemoryStatusEx`), salvamento no slot vazio clicado e modal escuro de confirmação para retomada ou **Swap**.
- **3 modos de visualização da biblioteca**: **`Capas`** (vitrine), **`Compacto`** (ícones menores) e **`Lista`** (dados completos com caminho, loja, tempo, sessões, última vez e botão rápido **`▶`**).
- **Sequência segura e assíncrona de pausa**: remove `Topmost`, libera o cursor (`ClipCursor`), minimiza (`ShowWindowAsync`) e oculta da barra de tarefas, congela threads (`NtSuspendProcess`) e despeja a RAM do jogo para o SSD (`EmptyWorkingSet`) sem travar a interface.
- **Multilíngue ao vivo (`pt-BR` / `en-US`)**: escolha `Auto`, `Português (BR)` ou `English` em **`⚙ Opções`** sem precisar reiniciar o app.
- **Armazenamento portátil (`.\data\`)**: configurações, histórico de sessões, capas em cache, atalhos, slots ativos e atualizações ficam em `.\data\` (com fallback automático para `%LOCALAPPDATA%\RestPlay` quando empacotado em **Microsoft Store / MSIX** ou em pasta somente-leitura).
- **Biblioteca multi-lojas + emuladores + pastas customizadas**: Steam, Epic Games, GOG, Xbox / PC Game Pass, Ubisoft Connect, EA App, Battle.net, Amazon Games, atalhos locais e 19 emuladores populares — com abas dinâmicas e contadores.
- **Capas automáticas da Web + cache offline**: busca em segundo plano na Steam pública e catálogo GOG (com suporte opcional a `SteamGridDB API Key`) e troca manual de capa local.
- **Modal de detalhes do jogo**: capa grande, tempo total, histórico filtrado (editar/excluir/+ sessão manual), botão **`▶ Jogar agora`** / **`▶ Retomar do Slot X`**, *Fixar*, *Ocultar* e exceção individual *"Manter Steam aberta ao pausar"*.
- **Controle universal (`XInput` + `WinMM / DirectInput`), toque e teclado**:
  - Controle: **`L + R + ⬇`** (Menu), **`L + R + ⬆`** (Fast Pause) e **`L + R + ➡`** (Fast Resume).
  - Teclado: **`Ctrl + Shift + Q` / `Ctrl + F9`** (Menu), **`Ctrl + Shift + P` / `Ctrl + F10`** (Pausa rápida) e **`Ctrl + Alt + Shift + R`** (Emergência: retomar todos).
- **Ajuda contextual moderna**: balão flutuante escuro (`Popover`) em cada opção e botão de **`⚙ Opções`**.
- **Distribuição atual**: GitHub Releases com auto-updater integrado (com suporte arquitetural já pronto para futura publicação na **Microsoft Store** via MSIX).

### Compilação e testes

```powershell
dotnet build RestPlay.sln -c Release
.\tests\RestPlay.Tests\bin\x64\Release\net9.0-windows\RestPlay.Tests.exe
```

---

## 🇺🇸 English

Lightweight, free, open-source (**GNU GPLv3**) Windows utility (C# / .NET 9, zero external NuGet dependencies) inspired by **PS5 and Nintendo Switch rest mode**. Built to freeze long offline games without free saves, switch between up to 3 suspended games, and free up CPU, GPU and RAM for multitasking — with full **Sunshine + Moonlight** and **RDP** support.

### Key features

- **Configurable slots & `∞ Unlimited` mode** with pre-pause thumbnail capture, adaptive horizontal carousel for `4+` slots, free commit memory readout (`GlobalMemoryStatusEx`), click any empty slot to save directly into it, and a dark confirmation / **Swap** modal before resuming.
- **3 library view modes**: **`Covers`** (showcase), **`Compact`** (smaller icons), and **`List`** (full details with path, store, playtime, session count, last played and quick **`▶`** button).
- **Safe, non-blocking pause pipeline**: removes `Topmost`, unlocks cursor (`ClipCursor`), minimizes asynchronously (`ShowWindowAsync`), hides from taskbar, suspends threads (`NtSuspendProcess`), and trims working set RAM to SSD (`EmptyWorkingSet`).
- **Live multilingual UI (`en-US` / `pt-BR`)**: switch between `Auto`, `Português (BR)` and `English` inside **`⚙ Settings`** without restarting.
- **Portable storage (`.\data\`)**: settings, playtime history, cached covers, shortcuts, active slots, and updates stay inside `.\data\` (automatically falling back to `%LOCALAPPDATA%\RestPlay` when packaged for the **Microsoft Store / MSIX** or inside a read-only directory).
- **Multi-store library + emulators + custom folders**: Steam, Epic Games, GOG, Xbox / PC Game Pass, Ubisoft Connect, EA App, Battle.net, Amazon Games, local shortcuts, and 19 popular emulators with dynamic tabs and counts.
- **Automatic Web cover art + offline cache**: background lookup via public Steam Store API and GOG catalog (optional `SteamGridDB API Key`), plus manual local cover picker.
- **Game Details modal**: large cover art, total playtime, per-game editable session history, **`▶ Play now`** / **`▶ Resume from Slot X`**, *Pin*, *Hide*, and per-game *"Keep Steam open when paused"* override.
- **Universal controller (`XInput` + `WinMM / DirectInput`), touch & keyboard**:
  - Controller: **`L + R + ⬇`** (Menu), **`L + R + ⬆`** (Fast Pause), and **`L + R + ➡`** (Fast Resume).
  - Keyboard: **`Ctrl + Shift + Q` / `Ctrl + F9`** (Menu), **`Ctrl + Shift + P` / `Ctrl + F10`** (Quick Pause), and **`Ctrl + Alt + Shift + R`** (Emergency Resume All).
- **Roadmap**: currently distributed via GitHub Releases with built-in auto-updater; MSIX container detection is already in place for a future **Microsoft Store** release.

### Build & tests

```powershell
dotnet build RestPlay.sln -c Release
.\tests\RestPlay.Tests\bin\x64\Release\net9.0-windows\RestPlay.Tests.exe
```

## Credits & license / Créditos e licença

Created and maintained by **Cristian Huff** ([GitHub](https://github.com/CristianHuff)).  
Licensed under the **GNU General Public License v3.0 (GPLv3)** — see [LICENSE](LICENSE).
