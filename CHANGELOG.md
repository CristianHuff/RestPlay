# Changelog

Todas as mudanças notáveis deste projeto serão documentadas neste arquivo.

O formato é baseado em [Keep a Changelog](https://keepachangelog.com/pt-BR/1.1.0/) e este projeto adere ao [Versionamento Semântico](https://semver.org/lang/pt-BR/).

## [0.9.1-beta.1] - 2026-12-30

### Corrigido

- **Detecção de atualizações beta**: compara identificadores numéricos de pré-lançamento como números, permitindo que `beta.10` seja reconhecida como mais recente que `beta.9`.

## [0.9.0-beta.10] - 2026-12-29

### Adicionado

- **Teclado virtual estilo console para controle e toque/Moonlight (`VirtualKeyboardModel`)**:
  - Abre automaticamente ao acionar qualquer campo digitável (`Buscar jogo`, `Nota`, `Minutos`, `SteamGridDB API Key`, `Sentry DSN`, edição de sessões) via **controle** ou **toque** (incluindo o *Touch Mode* do Moonlight).
  - Permanece **100% oculto** ao usar **mouse físico** ou **teclado físico** (e fecha automaticamente se o usuário começar a digitar no teclado real).
  - Suporta layout completo (`ABC`, `Shift`, `?!#` com acentos PT-BR, `Colar`, `Espaço`, `Limpar`, `Cancelar`, `Concluir`) e layout **numérico compacto** para campos de minutos.
  - Navegação 2D por D-Pad/analógico + atalhos rápidos no controle (`A` digitar, `X` backspace, `Y` espaço, `LB/RB` maiúsculas, `Start/+` concluir, `B` fechar).

## [0.9.0-beta.9] - 2026-12-29

### Corrigido

- **Timeout no auto-update (`HttpClient.Timeout of 15 seconds elapsing`)**: separa o timeout da consulta à API do GitHub (**15 s**) do download do pacote `.zip` (**15 min** total + **45 s** de inatividade por chunk), passando a gravar em streaming (`HttpCompletionOption.ResponseHeadersRead`) via arquivo temporário `.part` com limpeza automática em caso de erro.
- **Retry no `apply-update.ps1`**: aumenta a espera pelo encerramento do processo (de 10 s para 20 s) e adiciona 3 tentativas de cópia por arquivo para evitar bloqueios rápidos de antivírus/Windows Defender.

### Adicionado

- **Progresso real no download de atualização**: exibe MB baixados, tamanho total e percentual (`Baixando RestPlay-...zip (24,5 MB / 70,6 MB — 35%)...`) com atualização a cada ~150 ms e logs diagnósticos em `DiagnosticLogger`.

## [0.9.0-beta.8] - 2026-12-29

### Adicionado

- **Navegação 100% por controle e setas do teclado em toda a interface**:
  - **Dashboard em 4 faixas (`DashboardZone`)**: `Topo` (`Perfil`, `Pausar`, `Histórico`, `Opções`, `Sobre`, `Hibernar`, `Fechar`) ↕ `Slots` ↕ `Barra da Biblioteca` (abas de lojas, `Buscar jogo...`, `Vista`, `Ordenar`, `Atualizar`) ↕ `Jogos`.
  - **Navegador espacial 2D em todos os 6 modais** (`Opções`, `Detalhes do Jogo`, `Histórico`, `Sobre`, `Confirmar Retomada`, `Alertas`): foco visual ciano com brilho (`DropShadowEffect`), auto-scroll suave (`BringIntoView`), ajuda contextual automática (`HelpPopover`) nas preferências focadas, suporte completo a `CheckBox`/`ComboBox`/`TextBox` e pilha de retorno de foco ao apertar `B`/`Esc`.

### Corrigido

- **Bloqueio de `WhatsApp.Root` e apps da Microsoft Store (`WindowsApps`)**: remove `\\windowsapps\\` de `InferStoreName` (evitando que apps como WhatsApp fossem rotulados como `"Xbox"`!), expande exclusões de desktop (`WhatsApp.Root`, `ChatGPT`, `Claude`, `Copilot`, `GameBar`, `PhoneExperienceHost`, etc.) e exige correspondência estrita com a biblioteca de jogos não-utilitários ou emuladores conhecidos para classificar como `GameConfidence.Confirmed`. Qualquer janela fora da biblioteca é marcada como `Unconfirmed` (aviso âmbar no cabeçalho e confirmação obrigatória antes de pausar).

## [0.9.0-beta.7] - 2026-12-29

### Corrigido

- **Sentry `RESTPLAY-4` — Bug do Nintendo Switch Pro (`0x057E:0x2009`) fechando o app sozinho**: cria o decodificador nativo [`ControllerProtocolDecoder`](src/RestPlay/Services/ControllerProtocolDecoder.cs) para ler os relatórios nativos `0x30`/`0x21`/`0x31`/`0x32`/`0x33` (ignorando o byte 1 do relógio de 60Hz que antes disparava botão `B` fantasma!) e `0x3F` (BT simples), além de bloquear o `WinMM` bugado para Nintendo (`0x057E`) e Sony (`0x054C`).
- **Nome bruto `\\?\HID#...` e perfil automático no cabeçalho**: corrige o tamanho de `RID_DEVICE_INFO` para `32` bytes no Windows x64, adiciona extração de `VID/PID` em caminhos USB e Bluetooth Classic (`VID&0002xxxx_PID&yyyy`), lê `HidD_GetProductString` e resolve nomes amigáveis (`Nintendo Switch Pro`, `PS5 DualSense`, `PS4 DualShock 4`, `Xbox Controller`, `8BitDo`, `GameSir`, `Logitech`).
- **Perfil automático por controle antes da resolução 720p**: `DevicePromptHelper` agora prioriza o controle real (`Switch`/`Joy-Con`/`DualSense`/`DS4`) antes da heurística de resolução 720p.

### Adicionado

- **Decodificação nativa universal para USB, Dongle, Bluetooth Classic e BLE**: Switch Pro / Joy-Con (`0x30` / `0x3F`), DualShock 4 (`0x01` USB/dongle e `0x11` BT), DualSense / Edge (`0x01` USB/BT simples e `0x31` BT estendido), Xbox BLE 15-botões (`HidP_GetButtonCaps` + `Page 0x02` Brake/Accel) e poda de dispositivos desconectados via `GetRawInputDeviceList`.

## [0.9.0-beta.6] - 2026-12-29

### Corrigido

- **Controle físico local em segundo plano (Windows 11)**: adiciona leitor **Raw Input HID (`RIDEV_INPUTSINK`)** nativo (`RawInputGamepadReader.cs` via `user32.dll` + `hid.dll`, zero NuGet), fallback para `XInputGetStateEx` (ordinal `#100` para botão Guide/Home) + `xinput9_1_0.dll`, deduplicação por atividade real (`120 ms` — XInput ocioso nunca mais bloqueia o controle físico!), tolerância anti-bounce (`80 ms`) nos combos e suporte a **`LT + RT + ⬇/⬆/➡`**.
- **Capas da Steam em subpastas SHA-1 & enquadramento**: `GameArtworkResolver.FindSteamCachedCover` agora busca recursivamente em `AllDirectories`, ignora mini-ícones `< 4 KB`, ajusta os cards para proporção **`2:3`** (`164×246` / `112×168` / `36×54`) e enquadra artes horizontais com fundo desfocado + `Stretch.Uniform` sem cortar logos.
- **Pluralização**: corrige `"sessão(ões)"` para `"1 sessão"` / `"N sessões"` (`Loc.FormatSessions` e `Loc.FormatShortSessionsRemoved`).

### Adicionado

- **Tag anônima `device_id` e `controller` no Sentry**: identifica qual máquina gerou cada evento sem expor nome de usuário nem nome real do PC (hash SHA-256 curto de 8 caracteres).
- **Polimento visual dark**: fundo mais opaco (`#F8090D14`), `DarkComboBoxStyle` nos filtros do Histórico (fim do fundo branco), campo de busca com ícone `🔍` e placeholder `"Buscar jogo..."`, badge de loja discreto à direita na capa e slots vazios minimalistas.

## [0.9.0-beta.5] - 2026-12-29

### Corrigido

- **Falso positivo de "Memória virtual muito baixa" ao pausar jogos**: remove o bloqueio de commit ao pausar um processo já em execução em `QuickResumeManager` (congelar com `NtSuspendProcess` + `K32EmptyWorkingSet` aloca `+0 MB` novos e *libera* RAM física).
- **Cálculo real de expansão do `pagefile.sys` (`NativeMethods.GetVirtualMemoryHeadroom`)**: detecta pagefile gerenciado automaticamente pelo Windows (`?:\pagefile.sys`), somando a folga real de expansão no SSD ao espaço livre de commit e exibindo `(auto)` no cabeçalho dos slots.

### Alterado

- O aviso de memória virtual baixa (`< 2.0 GB` reais após considerar o `pagefile.sys`) passa a aparecer apenas como confirmação opcional ao **abrir um novo jogo** enquanto já existem slots pausados.

## [0.9.0-beta.4] - 2026-12-29

### Corrigido

- **Sentry `RESTPLAY-2` (`OverflowException` no analógico)**: substitui `Math.Abs(short)` por `GamepadInputService.HasStickDeflection(short, short)` usando `Math.Abs((int)axis)` para evitar crash ao levar o analógico a `-32768`.
- **Sentry `RESTPLAY-3` (`InvalidOperationException` ao reabrir overlay)**: intercepta `OnClosing` na `OverlayWindow` para apenas ocultar o painel em vez de destruí-lo ao receber `Alt+F4` / `WM_CLOSE`.
- **Emuladores multi-janela (caso do `Fritchii v6.5`)**: enumera todas as janelas top-level visíveis do mesmo `PID`, escolhe a janela de gameplay como capa/título principal, oculta (`SW_HIDE`) e restaura todas as janelas companheiras (`CompanionWindows`).
- Remove `MessageBox.Show` brancos do Windows e títulos legados `"PC Quick Resume"`.

### Adicionado

- **Retomar sempre principal + Swap opcional**: no modal de slot, `▶ Retomar jogo` (`Enter` / `[A]`) é sempre a ação principal; `⇄ Fazer Swap` (`[X]`) só aparece se houver um jogo ou emulador confirmado aberto atrás. O *Fast Resume* (`L1+R1+Direita`) apenas retoma o slot.
- **Validação inteligente de jogo/emulador (`GameConfidence`)**: lista de desktop expandida (`olk`/`OUTLOOK`, `Teams`, `Discord`, Office, etc.), novos emuladores (`Fritchii`, `Citron`, `Eden`) e alerta escuro de confirmação ao pausar apps não reconhecidos (`Cancelar` | `Pausar esta vez` | `Pausar e Fixar como Jogo`).
- **Alertas escuros personalizados (`CustomAlertModal`)** navegáveis por controle, teclado e mouse, além de estilo escuro global para `ToolTip` e `HelpPopoverCanvas` em `ZIndex=999`.
- **Buy Me a Coffee & ⭐ Estrela no GitHub**: `.github/FUNDING.yml`, seção de apoio no `README.md` / `docs/README.pt-BR.md`, card no modal `Sobre` e links no menu da bandeja.

## [0.9.0-beta.3] - 2026-12-29

### Adicionado

- **DSN pública oficial do Sentry embutida** (`cristian-huff/restplay`): relatórios de crash e o botão **Enviar ao Sentry** já funcionam por padrão para todos os testadores, sem nenhuma configuração manual.
- **Stack traces C# nativas e breadcrumbs no `SentryReporter`**: serializa `exception.values[].stacktrace.frames` (ordem inner→outer, `in_app`, arquivo e linha) e os breadcrumbs recentes sem adicionar pacotes NuGet externos.
- **Símbolos portáteis embutidos (`<DebugType>embedded</DebugType>`) com `<PathMap>`**: releases single-file mantêm números de linha legíveis no Sentry com caminhos relativos (`src/RestPlay/...`), sem expor caminhos locais da máquina de build.

### Alterado

- Rótulo do campo de DSN em `Opções` atualizado para indicar que a DSN padrão já está ativa (`Sentry DSN customizado (opcional — padrão ativo)`).

## [0.9.0-beta.2] - 2026-12-29

### Corrigido

- **Correções de controle (`GamepadInputService`)**: ignora dispositivos WinMM que não sejam Sony/Nintendo quando há controle XInput ativo (evitando leitura duplicada em 8BitDo/Gamesir/Logitech/Redragon), aplica gate de calibração central (`20000..45535`) nos analógicos WinMM e mapeia corretamente gamepads DirectInput comuns (`0x0079`, `0x046D`, `0x0810`, `0x2563`) com `bit 1 = A` e `bit 2 = B`.
- **Escudo anti-eco do Steam Input Desktop Config**: ignora eventos fantasmas de teclado (`Esc`/`Enter`/`Space`/setas) e cliques no botão Fechar logo após input físico no controle (`450 ms`), além de debounce de `200 ms` ao abrir o overlay e edge guard de `240 ms` no gamepad.
- **Foco inicial inteligente**: quando não há slots pausados, o foco inicial vai para o primeiro card da biblioteca com `Keyboard.ClearFocus()`.

### Adicionado

- **Testador de controle ao vivo** em `Opções` exibindo botões/analógicos em tempo real.
- **Logs rotativos locais sanitizados** (`.\data\logs\restplay-YYYY-MM-DD.log`, retenção de 7 dias, máscara de usuário) e exportação em 1 clique de **diagnóstico sanitizado `.zip`** (em `Opções` e na bandeja).
- **Integração Sentry zero-NuGet** (`SentryReporter` via Envelope API v7) com handlers globais de exceção, toggle de privacidade (`SendCrashReports`), DSN opcional (`SentryDsn` / `RESTPLAY_SENTRY_DSN`) e botão manual **Enviar ao Sentry**.

## [0.9.0-beta.1] - 2026-12-29

### Adicionado

- **Primeira release pública Beta (`v0.9.0-beta.1`)** com binários portáteis `standalone` e `light` (`.zip`) gerados automaticamente pelo GitHub Actions.
- **Documentação principal em inglês otimizada para descoberta (`README.md`)** + documentação completa em português em [`docs/README.pt-BR.md`](docs/README.pt-BR.md).
- **Suporte a tags Beta / Pre-release no `UpdateService`**: fallback automático para `/releases?per_page=5` quando `/releases/latest` retorna `404`, leitura de `AssemblyInformationalVersion` (`v0.9.0-beta.1`) e comparação SemVer com sufixo de pré-lançamento (`CompareSemVerStrings`).

### Corrigido

- Workflow `.github/workflows/release.yml` ajustado para executar `RestPlay.Tests.exe` em `bin\x64\Release\`, gravar `-p:Version` a partir da tag, incluir `docs/` nos pacotes `.zip`, validar o resultado de `dotnet publish` e marcar tags com `-` como `prerelease`.
- Restaurada a fonte oficial `nuget.org` no `NuGet.Config` para permitir o download dos runtime packs `win-x64` no `dotnet publish -p:PublishSingleFile=true` do GitHub Actions.

## [0.8.0] - 2026-12-29

### Adicionado

- **Slots configuráveis + modo `∞ Sem limite` adaptativo**: novo seletor em **`⚙ Opções`** (`1`, `2`, `3 (Padrão)`, `4`, `5`, `6`, `∞ Sem limite`). De `1` a `3` slots mantém a grade larga; com `4+` slots ativa um carrossel horizontal rolável por toque/controle; no modo `∞ Sem limite` exibe apenas os jogos pausados + 1 card **`+ Novo slot`**.
- **Monitoramento de memória virtual (`GlobalMemoryStatusEx`)**: exibe `Commit livre: XX.X GB` no cabeçalho dos slots e bloqueia novas pausas caso a memória virtual livre caia abaixo de `2,5 GB` para evitar falta de memória no Windows.
- **Três modos de visualização da biblioteca (`Capas`, `Compacto` e `Lista`)**: novo botão **`Vista`** ao lado da ordenação (`LibraryViewMode` persistido em `settings.json`), com linhas detalhadas exibindo miniatura, caminho, badge da loja/emulador, tempo total, quantidade de sessões (`SessionCount`), última vez jogado e botão rápido **`▶`**, além de navegação D-Pad adaptada.

## [0.7.0] - 2026-12-29

### Adicionado

- **Rebrand oficial para `RestPlay`** (inspirado no modo descanso do PS5 e do Nintendo Switch): solution (`RestPlay.sln`), projetos (`src/RestPlay`, `tests/RestPlay.Tests`), namespaces, executável (`RestPlay.exe`), títulos, tray icon, scripts e workflow de release renomeados.
- **Suporte multilíngue ao vivo (`pt-BR` / `en-US` / `Auto`)**: novo serviço `Loc.cs` sem dependências externas (compatível com `PublishSingleFile`) e seletor de idioma em **`⚙ Opções` / `⚙ Settings`** que traduz a interface e o menu da bandeja instantaneamente.
- **Preparação para Microsoft Store (MSIX)**: detecção automática de contêiner MSIX em `AppPaths.IsRunningInMsixContainer()` (usando `%LOCALAPPDATA%\RestPlay` e desativando o self-updater em `UpdateService.IsSelfUpdateSupported` quando distribuído pela Store).
- **Balão flutuante escuro (`HelpPopoverCanvas`)** nas opções e ações do sistema (hover no PC / toque no `ⓘ` no Switch) substituindo o bloco fixo do topo.
- **Modal escuro de confirmação e Swap (`SlotConfirmModal`)** e salvamento direcionado no slot vazio clicado (`preferredSlotNumber`).
- **README bilíngue** (Português BR + English).

### Corrigido

- **Correção definitiva de hang/crash (`AppHangXProcB1`) ao pressionar `Ctrl + Shift + P`**: substituídas chamadas Win32 síncronas por `ShowWindowAsync`, `SWP_ASYNCWINDOWPOS`, `SendMessageTimeoutW`, captura de miniatura com timeout de `650 ms`, proteção contra `AttachThreadInput` em processos congelados e trava anti-reentrância `_operationGate`.
- **Fallback inteligente de jogo ativo (`GetPausableActiveGame`)**: encontra jogos visíveis atrás do menu via `EnumWindows` e nunca tenta pausar o próprio app ou um slot já congelado.
- **Textos duplicados corrigidos** no perfil `Teclado` / `Keyboard`.

## [0.6.0] - 2026-12-29

### Adicionado

- **Modo portátil (`.\data\`) com migração automática (`AppPaths`)**: centraliza `settings.json`, `playtime.json`, `active-slots.json`, `covers\`, `icon-cache\`, `thumbnails\`, `Shortcuts\` e `updates\` dentro da própria pasta do app (com fallback automático para `%LOCALAPPDATA%\PcQuickResume` apenas se o diretório não permitir escrita e migração automática de dados legados).
- **Licença `GNU GPLv3`, ícone oficial (`Assets/app.ico`) e modal `ⓘ Sobre`**: ícone multi-resolução (`16` a `256 px`) embutido no executável, janela e bandeja; créditos do autor (**Cristian Huff**), links do GitHub, caminho de `.\data\` e badge de versão no cabeçalho.
- **Busca automática de capas na Web (`WebCoverService`)**: desacoplada de ferramentas externas, consulta a Steam pública e o catálogo da GOG em segundo plano (com suporte opcional a `SteamGridDB API Key`), salva localmente em `.\data\covers\` e permite trocar a capa manualmente por imagem local.
- **Modal de detalhes do jogo (`GameDetailsModal`)**: clicar/tocar/confirmar num card abre uma janela centralizada com capa grande, tempo total, número de sessões, última sessão, histórico filtrado do jogo (editar/excluir/+ sessão manual), botão **`▶ Jogar agora`** (ou **`▶ Retomar do Slot X`** se já pausado), *Fixar/Desafixar*, *Buscar capa na Web*, *Escolher capa...*, *Abrir pasta*, *Ocultar/Reexibir* e exceção individual *"Manter Steam aberta ao pausar este jogo"*.
- **Abas dinâmicas com contadores e detecção de emuladores**: oculta lojas com `0` jogos, exibe contagens nas abas visíveis, adiciona categoria **`Emuladores`** (RetroArch, PCSX2, RPCS3, Dolphin, DuckStation, PPSSPP, Cemu, Ryujinx, Azahar/Citra, melonDS, mGBA, xemu, Xenia, shadPS4, Vita3K, Flycast, MAME, DOSBox e ScummVM), gerenciador visual de pastas em `⚙ Opções` e botão **`Detectar nos discos`**.
- **Ajuda contextual acessível em `⚙ Opções`**: painel descritivo `💡 Sobre a opção selecionada` acionado por mouse hover e toque nos ícones **`ⓘ`** (incluindo explicação detalhada sobre *"Fechar Steam ao pausar"*), além de toggles para auto-pausa RDP, capas Web e verificação de atualizações.
- **GitHub Releases e auto-updater (`UpdateService` + `.github/workflows/release.yml`)**: workflow para gerar pacotes portáteis `standalone` e `light` (`.zip`) em tags `v*`, e verificador/atualizador integrado que preserva `.\data\` e impede reinício enquanto houver jogos pausados nos slots.
- **Barras de rolagem slim dark console e ajuste dinâmico dos modais**: substituídas as barras padrão cinzas/brancas do Windows por pílula fina escura com destaque ciano (sem setas), respiro lateral nos modais, *drag-to-scroll* também em `⚙ Opções` e `ⓘ Sobre` (ignorando cliques diretos na barra) e altura máxima adaptativa à resolução da tela.

### Alterado

- Removidos todos os caminhos locais fixos do código-fonte padrão para preparar o repositório para publicação open-source.
- Suíte de testes (`PcQuickResume.Tests`) ampliada com testes portáteis, parsers de capas Web, detecção de emuladores/abas dinâmicas, parser do auto-updater e smoke test isolado para CI.

## [0.5.0] - 2026-12-29

### Adicionado

- **Layout responsivo multi-resolução (`720p HD Switch/Celular`, `1080p Full HD`, `4K TV` e `NVIDIA Surround`)**: cabeçalho em 2 colunas sem colisão, `MaxWidth="1840"` centralizado em telas ultrawide/Surround, escala proporcional (`ScaleTransform`) acima de `1200p` (4K), slots vazios compactos em `720p`, cards adaptativos (`144×194` em HD vs `174×234` em Full HD+) e rodapé sem cortes.
- **Experiência nativa por Toque (Moonlight Touch Mode)**: rolagem fluida por arrasto do dedo (`PanningMode` + `AttachDragScroll` com supressão de toque acidental acima de `10 px`) na grade de capas, nas abas horizontais de lojas e no histórico de sessões, botões maiores e toque em slot vazio para pausar o jogo atual.
- **Fast Pause e Fast Resume globais no controle**: **`L + R + ⬆`** (Fast Pause/Quick Save direto de dentro do jogo, abrindo o Dash com o slot salvo) e **`L + R + ➡`** (Fast Resume do último slot pausado), além de **`L + R + ⬇`** para abrir/fechar o Menu Dash.
- **Perfis adaptativos de botões (`DevicePromptHelper`)**: auto-detecção (`Switch` em `1280×720` com controle, `PlayStation` para DS4, `Xbox` para XInput, `Teclado` sem controle) ou seleção manual com 1 toque (`Auto` / `Switch` / `Xbox` / `PlayStation` / `Teclado`), atualizando todos os rótulos, dicas do rodapé e guia de atalhos.
- **Modal `⚙ Opções & Sistema`**: reúne seletor de perfil, guia completo de atalhos do dispositivo ativo, preferências e ações de sistema.

### Alterado

- Texto de memória nos slots simplificado para `Liberou X MB` (mais legível em telas HD).

## [0.4.0] - 2026-12-28

### Adicionado

- **Detecção de atalhos via estado físico (`GetAsyncKeyState`, `InputGuardService`)**: contorna jogos que sequestram o teclado via *DirectInput* exclusivo, *RawInput* (`RIDEV_NOHOTKEYS`) ou *id Tech 5* (como *Wolfenstein: The Old Blood*), sem interferir em *dead keys*/acentos e com cooldown de `400 ms` contra disparo duplo com `RegisterHotKey`.
- **Novos atalhos imunes a `AltGr` (`US-International`) e RDP**: **`Ctrl + Shift + Q`** e **`Ctrl + F9`** para abrir/fechar o Overlay, **`Ctrl + Shift + P`** e **`Ctrl + F10`** para pausa rápida.
- **`Keyboard & Cursor Guard`**: libera automaticamente o cursor preso (`ClipCursor(IntPtr.Zero)`), restaura o layout `US-International` com acentos (`0xF0010416`) e remove (`UnloadKeyboardLayout`) o layout intruso `0x04090409` sem *dead keys* injetado por motores como *id Tech 5*.
- **Scripts auxiliares de teclado**: `scripts/disable-alt-shift-layout-hotkey.ps1` e `scripts/restore-alt-shift-layout-hotkey.ps1`.

## [0.3.0] - 2026-12-28

### Adicionado

- **Contador de Tempo Real Jogado (`PlaytimeTrackerService`)**: registra apenas os segundos efetivamente em execução (pausa automaticamente ao colocar no Quick Resume, ao bloquear o Windows ou ao entrar via RDP), persistido em `playtime.json` com auto-save a cada 30 s.
- **Exibição de tempo na interface e ordenação**: badge `⏱ <tempo>` nos cards da biblioteca, tempo jogado nos cards dos 3 slots, contador ao vivo da sessão no cabeçalho e botão **`Ordenar`** (`Recentes` / `Mais jogados` / `A-Z`).
- **Histórico de Sessões editável**: filtro por jogo, edição inline de minutos e observação, exclusão de sessões individuais (com confirmação rápida para sessões `> 15 min`), botão **`Limpar testes (< 5 min)`** e **`+ Sessão manual`**.
- **Toggle opcional `"Fechar Steam ao pausar (parar horas)"` (`SteamClientController`)**: encerra `steam.exe` e `steamwebhelper.exe` (sem matar a árvore de processos filhos, preservando o jogo congelado!) quando não há outro jogo Steam ativo, e reabre `steam.exe -silent` automaticamente ao retomar um slot da Steam.

## [0.2.0] - 2026-12-28

### Adicionado

- **Suporte universal a controles (`XInput` + `WinMM / DirectInput`)**: detecção do Nintendo Switch via Sunshine/Moonlight (DualShock 4 `VID 0x054C`), filtro para ignorar volantes/pedais de Sim Racing, badge ao vivo do controle conectado, combo rápido **`L1 + R1 + Baixo`** e opção **`Inverter A/B`**.
- **Detecção ampliada de lojas e jogos avulsos**: `.GamingRoot` no Xbox/Game Pass, varredura multi-árvore e subpasta até 2 níveis para Battle.net/Blizzard, fallback `goggame-*.info` (GOG), `settings.yaml` (Ubisoft Connect), SQLite do Amazon Games e pastas configuráveis pelo usuário.
- **Cards verticais estilo console e UX**: miniaturas de capa com gradiente, rolagem automática ao navegar pelo controle, toggle **`Ocultar VR/Tools`**, botão **`Elevar p/ Admin`** no cabeçalho quando em usuário padrão e `ForceForegroundWindow` ao abrir o Overlay.

### Corrigido

- Adicionado `Antigravity` à lista de processos ignorados para não ser confundido com jogo em execução.
- Corrigida a detecção de jogos do Battle.net e Xbox fora de `WOW6432Node` ou `XboxGames`.

## [0.1.0] - 2026-12-28

### Adicionado

- **Motor de suspensão e retomada (até 3 slots)**: congelamento seguro de processos (`NtSuspendProcess` / `NtResumeProcess`), despejo de memória RAM para o SSD (`K32EmptyWorkingSet`), remoção temporária de `WS_EX_TOPMOST`, minimização antes do congelamento, ocultação da barra de tarefas (`SW_HIDE`) e recuperação anti-órfãos via `active-slots.json`.
- **Troca inteligente entre jogos**: retomar um slot com outro jogo ativo pausa automaticamente o jogo em execução, mesmo com os 3 slots ocupados.
- **Overlay estilo console (WPF) e bandeja do sistema (`NotifyIcon`)**: interface escura com miniaturas capturadas (`PrintWindow` com fallback `CopyFromScreen`), suporte a `--show-overlay` com IPC de instância única, navegação por controle e atalhos globais de teclado.
- **Biblioteca multi-lojas integrada**: auto-descoberta de jogos instalados em Steam, Epic Games, GOG, Xbox / PC Game Pass, Ubisoft Connect, EA App, Battle.net, pasta `Shortcuts` e fixação rápida do jogo ativo.
- **Blindagem de sessão RDP (`Session Guard`)**: pausa automática ao conectar via RDP, atalho `tscon.exe <SessionId> /dest:console`, hibernação (`0W`, compatível com *Wake-on-LAN*) e proteção contra reinício suave via `ShutdownBlockReasonCreate`.
- **Scripts auxiliares (`scripts/`)** e **suíte de testes automatizados (`PcQuickResume.Tests`)**.
