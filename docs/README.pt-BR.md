# RestPlay — Modo Descanso e Quick Resume para Jogos no Windows

> **Beta Público (`v0.9.0-beta.10`)** • **[🇺🇸 Read in English](../README.md)**

O **RestPlay** é um utilitário gratuito e de código aberto (**GNU GPLv3**) para Windows (C# / .NET 9, zero dependências externas), inspirado no **modo descanso do PS5 e do Nintendo Switch**.

Ele permite pausar **jogos longos offline sem save livre** em qualquer momento, zerando o uso de CPU e GPU, despejando a RAM física para o SSD (`pagefile.sys`) e alternando entre múltiplos jogos pausados para liberar recursos da máquina para multitarefa — com suporte completo a **Sunshine + Moonlight** (Switch, celular, notebook, TV 4K) e **RDP**.

## Principais recursos

- **Slots configuráveis (`1` a `6`) ou modo `∞ Sem limite`**: grade larga (`1..3`), carrossel horizontal (`4+` / `∞` com `+ Novo slot` dinâmico), confirmação escura de retomada/Swap e monitoramento de memória virtual livre (`GlobalMemoryStatusEx`).
- **3 modos de visualização da biblioteca**: **`Capas`** (vitrine), **`Compacto`** (ícones menores) e **`Lista`** (dados completos com caminho, loja/emulador, tempo, sessões, última vez e botão rápido `▶`).
- **Biblioteca multi-lojas + 19 emuladores**: Steam, Xbox / PC Game Pass, Epic Games, GOG, Battle.net, EA App, Ubisoft Connect, Amazon Games, pastas customizadas e emuladores populares — com abas dinâmicas ocultando lojas vazias.
- **Capas automáticas da Web + cache offline**: busca em segundo plano na Steam pública e catálogo GOG (com suporte opcional a `SteamGridDB API Key`) e troca manual de capa local.
- **Multilíngue ao vivo (`pt-BR` / `en-US` / `Auto`)**: troque o idioma em **`⚙ Opções`** sem reiniciar o app.
- **Armazenamento portátil (`.\data\`)**: configurações, capas, histórico de sessões, atalhos e slots ativos ficam juntos na pasta `.\data\` (com fallback automático para `%LOCALAPPDATA%\RestPlay` em pastas somente-leitura ou futuro pacote **Microsoft Store / MSIX**).
- **Controle universal (`XInput` + `WinMM / DirectInput`), toque e teclado**: perfis adaptativos (`Auto`, `Switch`, `Xbox`, `PlayStation`, `Teclado`), drag-to-scroll para o *Touch Mode* do Moonlight e proteção contra sequestro de teclado/acentos (`InputGuardService`).
- **Contador de tempo real + histórico editável + opção de fechar Steam ao pausar**: soma apenas tempo ativo (pausa no modo descanso, bloqueio e RDP) e permite editar/excluir sessões de teste.
- **Blindagem RDP (`tscon`) e Hibernação `0W`** compatível com *Wake-on-LAN*.

## Download e início rápido (Beta Público)

Baixe na página de **[Releases](https://github.com/CristianHuff/RestPlay/releases)**:

- **`RestPlay-v*-win-x64-standalone.zip`** (recomendado): roda em qualquer PC Windows 10/11 x64 sem precisar instalar nada.
- **`RestPlay-v*-win-x64-light.zip`**: mais leve, requer o **.NET 9 Desktop Runtime (x64)**.

Extraia em uma pasta gravável e execute **`RestPlay.exe`**.

## Atalhos principais

| Ação | Controle (Switch / DS4 / Xbox) | Teclado |
| :--- | :--- | :--- |
| **Abrir / Fechar Menu** | Segure **`L + R + ⬇`** (`Select + R3` / `Home`) | **`Ctrl + Shift + Q`** ou **`Ctrl + F9`** |
| **Fast Pause** (no jogo) | Segure **`L + R + ⬆`** | **`Ctrl + Shift + P`** ou **`Ctrl + F10`** |
| **Fast Resume** (último slot) | Segure **`L + R + ➡`** | Clique no slot / **`Enter`** |
| **Retomar Todos (Emergência)** | — | **`Ctrl + Alt + Shift + R`** |
| **Trocar loja** | **`L / R`** (`LB / RB`) | Clique / toque nas abas |

## Apoie o Projeto

Se o **RestPlay** salvou suas gameplays ou deixou o PC com cara de console:
- Deixe uma **⭐ estrela no GitHub** para ajudar outros jogadores a descobrirem o projeto!
- Se quiser ajudar nos custos de desenvolvimento, você também pode apoiar pelo **[Buy Me a Coffee](https://buymeacoffee.com/cristianhuff)**.

## Dicas e limitações

- Prefira rodar jogos em **Janela sem bordas (*Borderless Windowed*)**.
- Use apenas em jogos **offline / single-player** (não suspenda jogos online com anti-cheat de kernel).
- Para desligar o PC a **0W** sem perder os jogos pausados, use **Hibernar** em vez de Desligar/Reiniciar.

## Compilação e testes

```powershell
dotnet build RestPlay.sln -c Release
.\tests\RestPlay.Tests\bin\x64\Release\net9.0-windows\RestPlay.Tests.exe
```

## Autor e licença

Criado por **Cristian Huff** ([@CristianHuff](https://github.com/CristianHuff)) sob licença **GNU GPLv3** — consulte [LICENSE](../LICENSE).
