using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using PcQuickResume.Models;
using PcQuickResume.Services;

namespace PcQuickResume.Tests
{
    internal static class Program
    {
        private static int _passed;
        private static int _failed;

        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Contains("--dummy-window"))
            {
                return RunDummyWindowChild();
            }

            Console.WriteLine("=== PcQuickResume Test Suite ===");

            RunTest("ParseSteamLibraryFolders & ParseSteamAcf", TestSteamParsers);
            RunTest("ParseEpicManifestJson", TestEpicParser);
            RunTest("ParseXboxGameConfigXml & ParseGamingRootFile", TestXboxParser);
            RunTest("GamepadInputService.MapWinMmButtons (DS4 / Switch)", TestWinMmMapping);
            RunTest("StoreGameScanner.ScanAll + Ludoteca artwork", TestScannerSmoke);
            RunTest("PlaytimeTrackerService lifecycle, edit & delete", TestPlaytimeTracker);
            RunTest("SteamClientController utility exclusion", TestSteamUtilityExclusion);
            RunTest("InputGuardService layout detection & preferred accent HKL", TestInputGuard);
            RunTest("DevicePromptHelper auto-detection & dynamic glyphs", TestDevicePromptHelper);
            RunTest("QuickResumeManager end-to-end suspend/trim/persist/resume", () => TestSuspendResumeCycle().GetAwaiter().GetResult());

            Console.WriteLine();
            Console.WriteLine($"Resultado: {_passed} passou(ram), {_failed} falhou(ram).");
            return _failed == 0 ? 0 : 1;
        }

        private static int RunDummyWindowChild()
        {
            var app = new System.Windows.Application();
            var win = new Window
            {
                Title = "PcQuickResume Dummy Game",
                Width = 320,
                Height = 200,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -500,
                Top = -500,
                ShowActivated = false,
                ShowInTaskbar = false
            };

            // Aloca ~24 MB para validar redução real de Working Set com EmptyWorkingSet.
            byte[] buffer = new byte[24 * 1024 * 1024];
            for (int i = 0; i < buffer.Length; i += 4096)
                buffer[i] = 42;

            win.Tag = buffer;
            win.Show();
            var hwnd = new System.Windows.Interop.WindowInteropHelper(win).EnsureHandle();
            Console.WriteLine($"HWND:{hwnd.ToInt64()}");
            Console.Out.Flush();
            app.Run(win);
            return 0;
        }

        private static void RunTest(string name, Action testAction)
        {
            try
            {
                testAction();
                _passed++;
                Console.WriteLine($"[PASS] {name}");
            }
            catch (Exception ex)
            {
                _failed++;
                Console.WriteLine($"[FAIL] {name}: {ex.Message}");
            }
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }

        private static void TestSteamParsers()
        {
            const string vdf = @"
""libraryfolders""
{
    ""0""
    {
        ""path"" ""C:\\Program Files (x86)\\Steam""
    }
    ""1""
    {
        ""path"" ""E:\\SteamLibrary""
    }
}";
            var paths = StoreGameScanner.ParseSteamLibraryFolders(vdf);
            Assert(paths.Count == 2, $"Esperava 2 caminhos, obteve {paths.Count}");
            Assert(paths[1] == @"E:\SteamLibrary", $"Caminho inesperado: {paths[1]}");

            const string acf = @"
""AppState""
{
    ""appid"" ""1086940""
    ""name"" ""Baldur's Gate 3""
    ""installdir"" ""Baldurs Gate 3""
}";
            var game = StoreGameScanner.ParseSteamAcf(acf, @"E:\SteamLibrary\steamapps");
            Assert(game != null, "ParseSteamAcf retornou null");
            Assert(game!.Name == "Baldur's Gate 3", $"Nome inesperado: {game.Name}");
            Assert(game.LaunchTarget == "steam://rungameid/1086940", $"LaunchTarget inesperado: {game.LaunchTarget}");

            const string redistAcf = @"
""AppState""
{
    ""appid"" ""228980""
    ""name"" ""Steamworks Common Redistributables""
}";
            Assert(StoreGameScanner.ParseSteamAcf(redistAcf) == null, "Redistributable deveria ser ignorado");
        }

        private static void TestEpicParser()
        {
            const string json = @"{
  ""DisplayName"": ""Alan Wake 2"",
  ""LaunchExecutable"": ""AlanWake2.exe"",
  ""InstallLocation"": ""E:\\EpicGames\\AlanWake2"",
  ""CatalogNamespace"": ""ns1"",
  ""CatalogItemId"": ""item1"",
  ""AppName"": ""app1"",
  ""bIsIncompleteInstall"": false
}";
            var game = StoreGameScanner.ParseEpicManifestJson(json);
            Assert(game != null, "ParseEpicManifestJson retornou null");
            Assert(game!.Store == "Epic", $"Loja inesperada: {game.Store}");
            Assert(game.LaunchTarget.StartsWith("com.epicgames.launcher://apps/"), $"LaunchTarget inesperado: {game.LaunchTarget}");

            const string incompleteJson = @"{
  ""DisplayName"": ""Incompleto"",
  ""LaunchExecutable"": ""Game.exe"",
  ""bIsIncompleteInstall"": true
}";
            Assert(StoreGameScanner.ParseEpicManifestJson(incompleteJson) == null, "Jogo incompleto deveria ser ignorado");
        }

        private static void TestXboxParser()
        {
            const string xml = @"<?xml version=""1.0"" encoding=""utf-8""?>
<Game configVersion=""1"">
  <ShellVisuals DefaultDisplayName=""Clair Obscur: Expedition 33"" />
  <ExecutableList>
    <Executable Name=""Expedition33.exe"" />
  </ExecutableList>
</Game>";
            var game = StoreGameScanner.ParseXboxGameConfigXml(xml, @"C:\XboxGames\Expedition33\Content");
            Assert(game != null, "ParseXboxGameConfigXml retornou null");
            Assert(game!.Store == "Xbox", $"Loja inesperada: {game.Store}");
            Assert(game.Name == "Clair Obscur: Expedition 33", $"Nome inesperado: {game.Name}");

            // Testa .GamingRoot binário RGBX + uint32 + UTF-16LE "Xbox\0"
            byte[] header = new byte[] { (byte)'R', (byte)'G', (byte)'B', (byte)'X', 1, 0, 0, 0 };
            byte[] body = System.Text.Encoding.Unicode.GetBytes("Xbox\0");
            byte[] full = header.Concat(body).ToArray();
            string? parsedRoot = StoreGameScanner.ParseGamingRootFile(full);
            Assert(parsedRoot == "Xbox", $"ParseGamingRootFile retornou '{parsedRoot}', esperado 'Xbox'");
        }

        private static void TestWinMmMapping()
        {
            // DualShock 4 (VID 0x054C) usado pelo Sunshine para Nintendo Switch
            uint ds4Buttons = (1u << 1) | (1u << 4) | (1u << 5); // Cross (A) + L1 + R1
            var mapped = GamepadInputService.MapWinMmButtons(0x054C, ds4Buttons, 18000); // POV Down
            Assert(mapped.HasFlag(PcQuickResume.Interop.NativeMethods.XInputButtons.A), "Cross deveria mapear para A");
            Assert(mapped.HasFlag(PcQuickResume.Interop.NativeMethods.XInputButtons.LeftShoulder), "L1 deveria mapear para LeftShoulder");
            Assert(mapped.HasFlag(PcQuickResume.Interop.NativeMethods.XInputButtons.RightShoulder), "R1 deveria mapear para RightShoulder");
            Assert(mapped.HasFlag(PcQuickResume.Interop.NativeMethods.XInputButtons.DPadDown), "POV 18000 deveria mapear para DPadDown");

            var mappedHome = GamepadInputService.MapWinMmButtons(0x054C, 1u << 12, PcQuickResume.Interop.NativeMethods.JOY_POVCENTERED);
            Assert(mappedHome.HasFlag(PcQuickResume.Interop.NativeMethods.XInputButtons.Guide), "PS/Home deveria mapear para Guide");
            Assert(!mappedHome.HasFlag(PcQuickResume.Interop.NativeMethods.XInputButtons.DPadUp), "POV neutro não deve disparar DPadUp");
        }

        private static void TestScannerSmoke()
        {
            var scanner = new StoreGameScanner();
            var settings = new AppSettings();
            var games = scanner.ScanAll(settings);
            Assert(games != null, "ScanAll retornou null");
            Console.WriteLine($"       -> {games!.Count} jogo(s) detectado(s) localmente.");
            foreach (var grp in games.GroupBy(g => g.Store).OrderBy(g => g.Key))
            {
                Console.WriteLine($"          {grp.Key}: {grp.Count()}");
            }

            int withLudoteca = games.Count(g => g.ArtworkSource == "Ludoteca");
            int withStore = games.Count(g => g.ArtworkSource == "Loja");
            int withIcon = games.Count(g => g.ArtworkSource == "Ícone");
            Console.WriteLine($"       -> Capas/Ícones: Ludoteca={withLudoteca}, Loja={withStore}, Ícone={withIcon}, Sem arte={games.Count - withLudoteca - withStore - withIcon}");

            Assert(games.Any(g => g.Store != "Steam"), "Esperava detectar pelo menos 1 jogo fora da Steam (Xbox/Battle.net/Local).");
            Assert(withLudoteca + withStore > 0, "Esperava sincronizar capas da Ludoteca ou do cache local da loja.");
        }

        private static void TestPlaytimeTracker()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "PcQuickResumePlaytimeTest-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                var tracker = new PlaytimeTrackerService(tempDir);
                var testGame = new InstalledGame
                {
                    Id = "steam:1086940",
                    ProductId = "1086940",
                    Name = "Baldur's Gate 3",
                    Store = "Steam",
                    InstallLocation = @"D:\SteamLibrary\steamapps\common\Baldurs Gate 3",
                    ExecutablePath = @"D:\SteamLibrary\steamapps\common\Baldurs Gate 3\bin\bg3.exe"
                };
                tracker.UpdateKnownGames(new[] { testGame });

                var fgInfo = new TrackedWindowInfo
                {
                    ProcessId = 4242,
                    ProcessName = "bg3",
                    WindowTitle = "Baldur's Gate 3",
                    ExecutablePath = testGame.ExecutablePath,
                    StoreName = "Steam"
                };

                var noSlots = Array.Empty<SuspendedSlot>();
                // 3 ticks normais (Console desbloqueado)
                tracker.TickOneSecond(fgInfo, noSlots, isSessionLocked: false, isConsoleSession: true, _ => true);
                tracker.TickOneSecond(fgInfo, noSlots, isSessionLocked: false, isConsoleSession: true, _ => true);
                tracker.TickOneSecond(fgInfo, noSlots, isSessionLocked: false, isConsoleSession: true, _ => true);
                Assert(tracker.GetTotalSecondsForGame(testGame) == 3, "Esperava 3s após 3 ticks ativos");

                // Bloqueado ou RDP NÃO deve contar
                tracker.TickOneSecond(fgInfo, noSlots, isSessionLocked: true, isConsoleSession: true, _ => true);
                tracker.TickOneSecond(fgInfo, noSlots, isSessionLocked: false, isConsoleSession: false, _ => true);
                Assert(tracker.GetTotalSecondsForGame(testGame) == 3, "Não deve contar tempo com tela bloqueada ou RDP");

                // Pausa no Quick Resume encerra sessão ativa imediatamente
                var pausedSlots = new[] { new SuspendedSlot { ProcessId = 4242, SlotNumber = 1 } };
                tracker.TickOneSecond(fgInfo, pausedSlots, isSessionLocked: false, isConsoleSession: true, _ => true);

                // Recarrega do disco (playtime.json)
                var reloaded = new PlaytimeTrackerService(tempDir);
                Assert(reloaded.GetTotalSecondsForGame(testGame) == 3, "Persistência playtime.json deveria preservar 3s");

                // Editar duração e nota da sessão
                var sessions = reloaded.GetAllSessionsSnapshot();
                Assert(sessions.Count == 1, $"Esperava 1 sessão, obteve {sessions.Count}");
                Assert(reloaded.UpdateSession(sessions[0].Id, 1800, "Gameplay real"), "UpdateSession falhou");
                Assert(reloaded.GetTotalSecondsForGame(testGame) == 1800, "Total deveria recalcular para 1800s");

                // Adicionar sessão curta de teste (90s) e limpar testes (< 300s)
                reloaded.AddManualSession(testGame, 90, "Teste de controle");
                Assert(reloaded.GetTotalSecondsForGame(testGame) == 1890, "Total deveria somar 1890s");
                int removed = reloaded.DeleteShortTestSessions(300);
                Assert(removed == 1, $"Esperava remover 1 sessão curta, removeu {removed}");
                Assert(reloaded.GetTotalSecondsForGame(testGame) == 1800, "Total deveria voltar para 1800s após limpar testes");
            }
            finally
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        }

        private static void TestSteamUtilityExclusion()
        {
            var games = new[]
            {
                new InstalledGame
                {
                    Name = "Wallpaper Engine",
                    Store = "Steam",
                    InstallLocation = @"D:\SteamLibrary\steamapps\common\wallpaper_engine",
                    IsUtility = true
                },
                new InstalledGame
                {
                    Name = "SteamVR",
                    Store = "Steam",
                    InstallLocation = @"C:\Program Files (x86)\Steam\steamapps\common\SteamVR",
                    IsUtility = true
                },
                new InstalledGame
                {
                    Name = "Valheim",
                    Store = "Steam",
                    InstallLocation = @"D:\SteamLibrary\steamapps\common\Valheim",
                    IsUtility = false
                }
            };

            Assert(SteamClientController.IsUtilityPath(@"D:\SteamLibrary\steamapps\common\wallpaper_engine\wallpaper64.exe", games),
                "Wallpaper Engine deveria ser reconhecido como utilitário");
            Assert(SteamClientController.IsUtilityPath(@"C:\Program Files (x86)\Steam\steamapps\common\SteamVR\bin\win64\vrserver.exe", games),
                "SteamVR deveria ser reconhecido como utilitário");
            Assert(!SteamClientController.IsUtilityPath(@"D:\SteamLibrary\steamapps\common\Valheim\valheim.exe", games),
                "Valheim não deveria ser utilitário");
        }

        private static void TestInputGuard()
        {
            var rawUs = new IntPtr(unchecked((int)0x04090409));
            var ptBrUsIntl = new IntPtr(unchecked((int)0xF0010416));
            var enUsIntl = new IntPtr(unchecked((int)0xF0010409));
            var abnt2 = new IntPtr(unchecked((int)0xF0100416));

            Assert(InputGuardService.IsIntrusiveRawUsLayout(rawUs), "0x04090409 deve ser detectado como layout bruto sem acentos");
            Assert(!InputGuardService.IsIntrusiveRawUsLayout(ptBrUsIntl), "PT-BR US-Int não é intruso");
            Assert(!InputGuardService.IsIntrusiveRawUsLayout(enUsIntl), "EN US-Int não é intruso");
            Assert(!InputGuardService.IsIntrusiveRawUsLayout(abnt2), "ABNT2 não é intruso");

            var selected = InputGuardService.SelectPreferredAccentLayout(new[] { rawUs, abnt2, ptBrUsIntl, enUsIntl });
            Assert(selected == ptBrUsIntl, $"Esperava PT-BR US-Int (0xF0010416), obteve 0x{selected.ToInt64():X}");

            var selectedFallback = InputGuardService.SelectPreferredAccentLayout(new[] { rawUs, enUsIntl });
            Assert(selectedFallback == enUsIntl, "Fallback deveria escolher EN US-Int");

            using var guard = new InputGuardService();
            Assert(guard.TryTriggerWithCooldown("test", 400), "Primeiro trigger deveria passar");
            Assert(!guard.TryTriggerWithCooldown("test", 400), "Segundo trigger imediato deveria ser bloqueado pelo cooldown");
        }

        private static void TestDevicePromptHelper()
        {
            // Caso real da foto do Nintendo Switch em 1280x720 via Moonlight
            var switchAuto = DevicePromptHelper.ResolveEffectiveProfile("Auto", "Xbox (XInput #0)", 1280, 720);
            Assert(switchAuto == ControlProfileKind.Switch, $"Esperava Switch em 1280x720, obteve {switchAuto}");

            var xboxAuto = DevicePromptHelper.ResolveEffectiveProfile("Auto", "Xbox (XInput #0)", 1920, 1080);
            Assert(xboxAuto == ControlProfileKind.Xbox, $"Esperava Xbox em 1080p, obteve {xboxAuto}");

            var psAuto = DevicePromptHelper.ResolveEffectiveProfile("Auto", "DS4 / Switch (Sunshine)", 1920, 1080);
            Assert(psAuto == ControlProfileKind.PlayStation, $"Esperava PlayStation para DS4 em 1080p, obteve {psAuto}");

            var promptsPositional = DevicePromptHelper.GetPrompts(ControlProfileKind.Switch, swapAB: false, isAuto: true);
            Assert(promptsPositional.Confirm == "[B ↓]", $"Confirm inesperado: {promptsPositional.Confirm}");
            Assert(promptsPositional.Pause == "[Y ←]", $"Pause inesperado: {promptsPositional.Pause}");
            Assert(promptsPositional.FastPauseCombo == "L+R+⬆", $"FastPauseCombo inesperado: {promptsPositional.FastPauseCombo}");

            var promptsSwapped = DevicePromptHelper.GetPrompts(ControlProfileKind.Switch, swapAB: true, isAuto: false);
            Assert(promptsSwapped.Confirm == "[A]", $"Confirm swapped inesperado: {promptsSwapped.Confirm}");
            Assert(promptsSwapped.Cancel == "[B]", $"Cancel swapped inesperado: {promptsSwapped.Cancel}");
        }

        private static async Task TestSuspendResumeCycle()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "PcQuickResumeTest-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);

            string selfExe = Environment.ProcessPath ?? throw new InvalidOperationException("ProcessPath indisponível");
            var psi = new ProcessStartInfo
            {
                FileName = selfExe,
                Arguments = "--dummy-window",
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = false
            };

            using var child = Process.Start(psi) ?? throw new InvalidOperationException("Falha ao iniciar processo filho");
            try
            {
                // Aguarda janela estar criada e pronta.
                IntPtr hwnd = IntPtr.Zero;
                var waitStart = Stopwatch.StartNew();
                while (hwnd == IntPtr.Zero && waitStart.ElapsedMilliseconds < 10000)
                {
                    if (child.StandardOutput.Peek() >= 0)
                    {
                        string? line = child.StandardOutput.ReadLine();
                        if (line != null && line.StartsWith("HWND:") && long.TryParse(line.Substring(5), out long rawHwnd))
                        {
                            hwnd = new IntPtr(rawHwnd);
                            break;
                        }
                    }
                    child.Refresh();
                    if (child.MainWindowHandle != IntPtr.Zero)
                    {
                        hwnd = child.MainWindowHandle;
                        break;
                    }
                    Thread.Sleep(50);
                }

                Assert(hwnd != IntPtr.Zero, "Não foi possível obter HWND do processo filho.");

                var settings = new AppSettings
                {
                    MaxSlots = 3,
                    HideFromTaskbarWhenPaused = true,
                    TrimRamToSsdOnPause = true
                };
                var manager = new QuickResumeManager(settings, tempDir);

                var pauseRes = await manager.PauseWindowAsync(hwnd, forceIgnoreList: true, captureScreenshot: false);
                Assert(pauseRes.Success && pauseRes.Slot != null, $"PauseWindowAsync falhou: {pauseRes.Message}");
                Console.WriteLine($"       -> Pause OK: {pauseRes.Message}");

                Assert(pauseRes.Slot!.RamAfterBytes < pauseRes.Slot.RamBeforeBytes,
                    $"RAM deveria reduzir após EmptyWorkingSet (antes={pauseRes.Slot.RamBeforeBytes}, depois={pauseRes.Slot.RamAfterBytes})");

                string persistedFile = Path.Combine(tempDir, "active-slots.json");
                Assert(File.Exists(persistedFile), "active-slots.json não foi criado.");

                // Testa recuperação anti-órfãos em nova instância do manager.
                var manager2 = new QuickResumeManager(settings, tempDir);
                Assert(manager2.Slots.Count == 1, $"Recuperação esperava 1 slot, obteve {manager2.Slots.Count}");
                Assert(manager2.Slots[0].ProcessId == child.Id, "PID recuperado difere do processo filho.");

                var resumeRes = await manager2.ResumeOrSwapSlotAsync(manager2.Slots[0].SlotNumber);
                Assert(resumeRes.Success, $"ResumeOrSwapSlotAsync falhou: {resumeRes.Message}");
                Assert(manager2.Slots.Count == 0, "Slot deveria estar vazio após retomada.");
                Console.WriteLine($"       -> Resume OK: {resumeRes.Message}");
            }
            finally
            {
                try
                {
                    if (!child.HasExited)
                        child.Kill(entireProcessTree: true);
                }
                catch
                {
                }

                try
                {
                    if (Directory.Exists(tempDir))
                        Directory.Delete(tempDir, recursive: true);
                }
                catch
                {
                }
            }
        }
    }
}
