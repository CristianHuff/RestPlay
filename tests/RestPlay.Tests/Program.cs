using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using RestPlay.Models;
using RestPlay.Services;

namespace RestPlay.Tests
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

            Console.WriteLine("=== RestPlay Test Suite ===");
            Loc.SetLanguage("pt-BR");

            RunTest("ParseSteamLibraryFolders & ParseSteamAcf", TestSteamParsers);
            RunTest("ParseEpicManifestJson", TestEpicParser);
            RunTest("ParseXboxGameConfigXml & ParseGamingRootFile", TestXboxParser);
            RunTest("GamepadInputService.MapWinMmButtons (DS4 / Switch)", TestWinMmMapping);
            RunTest("AppPaths portable data resolution & legacy migration", TestPortablePathsAndMigration);
            RunTest("WebCoverService title cleanup & JSON parsers", TestWebCoverParsers);
            RunTest("StoreGameScanner emulator detection & dynamic tabs", TestEmulatorsAndDynamicTabs);
            RunTest("StoreGameScanner.ScanAll isolated smoke test", TestScannerSmoke);
            RunTest("UpdateService SemVer & GitHub Releases JSON parser", TestUpdateServiceParser);
            RunTest("PlaytimeTrackerService lifecycle, edit & delete", TestPlaytimeTracker);
            RunTest("SteamClientController utility exclusion", TestSteamUtilityExclusion);
            RunTest("InputGuardService layout detection & preferred accent HKL", TestInputGuard);
            RunTest("DevicePromptHelper auto-detection & dynamic glyphs", TestDevicePromptHelper);
            RunTest("LocalizationService live switch (pt-BR / en-US) & MSIX readiness", TestLocalizationAndStoreReadiness);
            RunTest("Unlimited slots, commit memory info & library view modes", TestUnlimitedSlotsAndViewModes);
            RunTest("Diagnostics logger, Sentry DSN/envelope & D-Input mapping", TestDiagnosticsSentryAndGamepadFixes);
            RunTest("Sentry fixes, GameConfidence & multi-window slot", TestSentryFixesConfidenceAndMultiWindow);
            RunTest("Beta 6: Steam SHA-1 covers, HID/trigger combos, plural & device_id", TestBeta6ControllerArtworkPluralAndSentryDeviceTag);
            RunTest("Beta 7: Universal controller protocols (Switch, DS4, DualSense, Xbox BLE)", TestUniversalControllerProtocolsMatrix);
            RunTest("Beta 8: Strict library confidence & WindowsApps/WhatsApp blocking", TestStrictLibraryConfidenceAndWindowsAppsProtection);
            RunTest("Beta 9: UpdateService streaming download, progress & .part cleanup", () => TestUpdateStreamingDownloadAndProgress().GetAwaiter().GetResult());
            RunTest("Beta 10: VirtualKeyboardModel & input modality rules", TestVirtualKeyboardModelAndModalityRules);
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
                Title = "RestPlay Dummy Game",
                Width = 320,
                Height = 200,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -500,
                Top = -500,
                ShowActivated = false,
                ShowInTaskbar = false
            };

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

            byte[] header = new byte[] { (byte)'R', (byte)'G', (byte)'B', (byte)'X', 1, 0, 0, 0 };
            byte[] body = System.Text.Encoding.Unicode.GetBytes("Xbox\0");
            byte[] full = header.Concat(body).ToArray();
            string? parsedRoot = StoreGameScanner.ParseGamingRootFile(full);
            Assert(parsedRoot == "Xbox", $"ParseGamingRootFile retornou '{parsedRoot}', esperado 'Xbox'");
        }

        private static void TestWinMmMapping()
        {
            uint ds4Buttons = (1u << 1) | (1u << 4) | (1u << 5);
            var mapped = GamepadInputService.MapWinMmButtons(0x054C, ds4Buttons, 18000);
            Assert(mapped.HasFlag(RestPlay.Interop.NativeMethods.XInputButtons.A), "Cross deveria mapear para A");
            Assert(mapped.HasFlag(RestPlay.Interop.NativeMethods.XInputButtons.LeftShoulder), "L1 deveria mapear para LeftShoulder");
            Assert(mapped.HasFlag(RestPlay.Interop.NativeMethods.XInputButtons.RightShoulder), "R1 deveria mapear para RightShoulder");
            Assert(mapped.HasFlag(RestPlay.Interop.NativeMethods.XInputButtons.DPadDown), "POV 18000 deveria mapear para DPadDown");

            var mappedHome = GamepadInputService.MapWinMmButtons(0x054C, 1u << 12, RestPlay.Interop.NativeMethods.JOY_POVCENTERED);
            Assert(mappedHome.HasFlag(RestPlay.Interop.NativeMethods.XInputButtons.Guide), "PS/Home deveria mapear para Guide");
            Assert(!mappedHome.HasFlag(RestPlay.Interop.NativeMethods.XInputButtons.DPadUp), "POV neutro não deve disparar DPadUp");
        }

        private static void TestPortablePathsAndMigration()
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "PcQuickResumePortableTest-" + Guid.NewGuid().ToString("N"));
            string fakeBase = Path.Combine(tempRoot, "app");
            string fakeLocalAppData = Path.Combine(tempRoot, "LocalAppData");
            string legacyDir = Path.Combine(fakeLocalAppData, "RestPlay");
            Directory.CreateDirectory(fakeBase);
            Directory.CreateDirectory(legacyDir);

            try
            {
                File.WriteAllText(Path.Combine(legacyDir, "settings.json"), "{\"MaxSlots\":3}");
                File.WriteAllText(Path.Combine(legacyDir, "playtime.json"), "{\"Sessions\":[]}");

                string resolved = AppPaths.ResolveDataDirectory(fakeBase, fakeLocalAppData, migrateLegacy: true);
                string expected = Path.Combine(fakeBase, "data");
                Assert(string.Equals(resolved, expected, StringComparison.OrdinalIgnoreCase),
                    $"Esperava diretório portátil '{expected}', obteve '{resolved}'");
                Assert(File.Exists(Path.Combine(resolved, "settings.json")), "settings.json deveria ser migrado");
                Assert(File.Exists(Path.Combine(resolved, "playtime.json")), "playtime.json deveria ser migrado");
            }
            finally
            {
                try { Directory.Delete(tempRoot, recursive: true); } catch { }
            }
        }

        private static void TestWebCoverParsers()
        {
            string cleaned = WebCoverService.CleanSearchTitle("reblue 1.3.1 win amd64");
            Assert(cleaned == "reblue", $"Esperava 'reblue', obteve '{cleaned}'");

            const string steamJson = @"{
  ""total"": 2,
  ""items"": [
    { ""id"": 1091500, ""name"": ""Cyberpunk 2077"" },
    { ""id"": 9999999, ""name"": ""Cyberpunk Soundtracks"" }
  ]
}";
            string? appId = WebCoverService.ParseSteamStoreSearchBestAppId(steamJson, "Cyberpunk 2077");
            Assert(appId == "1091500", $"Esperava AppID 1091500, obteve '{appId}'");

            const string gogJson = @"{
  ""products"": [
    { ""title"": ""Warcraft: Orcs & Humans"", ""image"": ""//images.gog-statics.com/abc123"" }
  ]
}";
            string? gogUrl = WebCoverService.ParseGogCatalogBestImageUrl(gogJson, "Warcraft Orcs and Humans");
            Assert(gogUrl != null && gogUrl.StartsWith("https://images.gog-statics.com/abc123"),
                $"URL GOG inesperada: '{gogUrl}'");
        }

        private static void TestEmulatorsAndDynamicTabs()
        {
            Assert(StoreGameScanner.TryClassifyEmulatorExecutable(@"E:\Emulators\PCSX2\pcsx2-qt.exe", out string pcsx2) && pcsx2 == "PCSX2",
                "PCSX2 deveria ser detectado");
            Assert(StoreGameScanner.TryClassifyEmulatorExecutable(@"C:\RetroArch\retroarch.exe", out string ra) && ra == "RetroArch",
                "RetroArch deveria ser detectado");
            Assert(!StoreGameScanner.TryClassifyEmulatorExecutable(@"D:\Games\Hades\Hades.exe", out _),
                "Jogo comum não deveria ser classificado como emulador");

            var games = new List<InstalledGame>
            {
                new InstalledGame { Id = "steam:1", Name = "Game A", Store = "Steam" },
                new InstalledGame { Id = "steam:2", Name = "Game B", Store = "Steam", IsPinned = true },
                new InstalledGame { Id = "emu:1", Name = "PCSX2", Store = "Emuladores" },
                new InstalledGame { Id = "steam:3", Name = "Hidden Game", Store = "Steam" }
            };
            var settings = new AppSettings
            {
                HiddenGameIds = new List<string> { "steam:3" }
            };

            var tabs = StoreGameScanner.BuildVisibleStoreTabs(games, settings);
            Assert(tabs.Any(t => t.Key == "Todos" && t.Label == "Todos (3)"), "Aba Todos deveria contar apenas 3 visíveis");
            Assert(tabs.Any(t => t.Key == "Fixados" && t.Label == "Fixados (1)"), "Aba Fixados deveria aparecer");
            Assert(tabs.Any(t => t.Key == "Steam" && t.Label == "Steam (2)"), "Aba Steam deveria contar 2");
            Assert(tabs.Any(t => t.Key == "Emuladores" && t.Label == "Emuladores (1)"), "Aba Emuladores deveria aparecer");
            Assert(!tabs.Any(t => t.Key == "Epic"), "Aba Epic (0 jogos) deveria estar oculta");
            Assert(!tabs.Any(t => t.Key == "GOG"), "Aba GOG (0 jogos) deveria estar oculta");
            Assert(tabs.Any(t => t.Key == "Ocultos" && t.Label == "Ocultos (1)"), "Aba Ocultos deveria aparecer");
        }

        private static void TestScannerSmoke()
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "PcQuickResumeScanTest-" + Guid.NewGuid().ToString("N"));
            string fakeDataDir = Path.Combine(tempRoot, "data");
            string customRoot = Path.Combine(tempRoot, "Custom");
            string gameDir = Path.Combine(customRoot, "MyIndieGame");
            string emuDir = Path.Combine(customRoot, "PCSX2");
            Directory.CreateDirectory(gameDir);
            Directory.CreateDirectory(emuDir);
            try
            {
                File.WriteAllBytes(Path.Combine(gameDir, "MyIndieGame.exe"), new byte[128]);
                File.WriteAllBytes(Path.Combine(emuDir, "pcsx2-qt.exe"), new byte[128]);

                var settings = new AppSettings
                {
                    CustomGameFolders = new List<string> { customRoot }
                };
                var scanner = new StoreGameScanner();
                var games = scanner.ScanAll(settings, fakeDataDir);

                Assert(games.Any(g => g.Name == "MyIndieGame" && g.Store == "Local"), "Jogo local dummy deveria ser detectado");
                Assert(games.Any(g => g.Name == "PCSX2" && g.Store == "Emuladores"), "Emulador dummy deveria ser classificado em Emuladores");
            }
            finally
            {
                try { Directory.Delete(tempRoot, recursive: true); } catch { }
            }
        }

        private static void TestUpdateServiceParser()
        {
            const string releaseJson = @"{
  ""tag_name"": ""v1.0.0"",
  ""html_url"": ""https://github.com/CristianHuff/pc-quick-resume/releases/tag/v1.0.0"",
  ""body"": ""Primeira release pública"",
  ""assets"": [
    { ""name"": ""RestPlay-v1.0.0-win-x64-light.zip"", ""browser_download_url"": ""https://example.com/light.zip"" },
    { ""name"": ""RestPlay-v1.0.0-win-x64-standalone.zip"", ""browser_download_url"": ""https://example.com/standalone.zip"" }
  ]
}";
            var resStandalone = UpdateService.ParseGitHubReleaseJson(releaseJson, new Version(0, 6, 0), isSelfContainedBuild: true);
            Assert(resStandalone.IsUpdateAvailable, "v1.0.0 deveria ser mais nova que v0.6.0");
            Assert(resStandalone.AssetName.Contains("standalone"), $"Esperava standalone, obteve '{resStandalone.AssetName}'");

            var resLight = UpdateService.ParseGitHubReleaseJson(releaseJson, new Version(0, 6, 0), isSelfContainedBuild: false);
            Assert(resLight.AssetName.Contains("light"), $"Esperava light, obteve '{resLight.AssetName}'");

            var resSame = UpdateService.ParseGitHubReleaseJson(releaseJson, new Version(1, 0, 0), isSelfContainedBuild: true);
            Assert(!resSame.IsUpdateAvailable, "v1.0.0 não deveria indicar update para v1.0.0");

            // Testa comparação SemVer com pre-release (Beta) e lista JSON de /releases
            Assert(UpdateService.CompareSemVerStrings("v0.9.0-beta.2", "v0.9.0-beta.1") > 0, "beta.2 > beta.1");
            Assert(UpdateService.CompareSemVerStrings("v0.9.0-beta.10", "v0.9.0-beta.9") > 0, "beta.10 > beta.9");
            Assert(UpdateService.CompareSemVerStrings("v0.9.0-beta.10", "v0.9.0-beta.11") < 0, "beta.10 < beta.11");
            Assert(UpdateService.CompareSemVerStrings("v0.9.0-beta.1.alpha", "v0.9.0-beta.1.1") > 0, "alphanumeric pre-release identifier > numeric identifier");
            Assert(UpdateService.CompareSemVerStrings("v0.9.0", "v0.9.0-beta.1") > 0, "0.9.0 estável > 0.9.0-beta.1");
            Assert(UpdateService.CompareSemVerStrings("v1.0.0", "v0.9.0-beta.1") > 0, "1.0.0 > 0.9.0-beta.1");
            Assert(UpdateService.CompareSemVerStrings("v0.9.0-beta.1", "v0.9.0-beta.1") == 0, "beta.1 == beta.1");

            const string preReleaseArrayJson = @"[
  {
    ""tag_name"": ""v0.9.0-beta.2"",
    ""draft"": false,
    ""prerelease"": true,
    ""html_url"": ""https://github.com/CristianHuff/RestPlay/releases/tag/v0.9.0-beta.2"",
    ""assets"": [
      { ""name"": ""RestPlay-v0.9.0-beta.2-win-x64-standalone.zip"", ""browser_download_url"": ""https://example.com/beta2.zip"" }
    ]
  }
]";
            var resBeta = UpdateService.ParseGitHubReleaseJson(preReleaseArrayJson, "v0.9.0-beta.1", isSelfContainedBuild: true);
            Assert(resBeta.IsUpdateAvailable && resBeta.LatestVersion == "v0.9.0-beta.2", "Deveria detectar update beta.1 -> beta.2 na lista de releases");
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
                tracker.TickOneSecond(fgInfo, noSlots, isSessionLocked: false, isConsoleSession: true, _ => true);
                tracker.TickOneSecond(fgInfo, noSlots, isSessionLocked: false, isConsoleSession: true, _ => true);
                tracker.TickOneSecond(fgInfo, noSlots, isSessionLocked: false, isConsoleSession: true, _ => true);
                Assert(tracker.GetTotalSecondsForGame(testGame) == 3, "Esperava 3s após 3 ticks ativos");

                tracker.TickOneSecond(fgInfo, noSlots, isSessionLocked: true, isConsoleSession: true, _ => true);
                tracker.TickOneSecond(fgInfo, noSlots, isSessionLocked: false, isConsoleSession: false, _ => true);
                Assert(tracker.GetTotalSecondsForGame(testGame) == 3, "Não deve contar tempo com tela bloqueada ou RDP");

                var pausedSlots = new[] { new SuspendedSlot { ProcessId = 4242, SlotNumber = 1 } };
                tracker.TickOneSecond(fgInfo, pausedSlots, isSessionLocked: false, isConsoleSession: true, _ => true);

                var reloaded = new PlaytimeTrackerService(tempDir);
                Assert(reloaded.GetTotalSecondsForGame(testGame) == 3, "Persistência playtime.json deveria preservar 3s");

                var sessions = reloaded.GetAllSessionsSnapshot();
                Assert(sessions.Count == 1, $"Esperava 1 sessão, obteve {sessions.Count}");
                Assert(reloaded.UpdateSession(sessions[0].Id, 1800, "Gameplay real"), "UpdateSession falhou");
                Assert(reloaded.GetTotalSecondsForGame(testGame) == 1800, "Total deveria recalcular para 1800s");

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

        private static void TestLocalizationAndStoreReadiness()
        {
            try
            {
                Loc.SetLanguage("pt-BR");
                Assert(Loc.IsPtBr, "Deveria estar em pt-BR");
                var slot = new SuspendedSlot { RamBeforeBytes = 100 * 1024 * 1024, RamAfterBytes = 10 * 1024 * 1024 };
                Assert(slot.RamSavedDisplay.StartsWith("Liberou "), $"Esperava 'Liberou ...', obteve '{slot.RamSavedDisplay}'");
                var ptTabs = StoreGameScanner.BuildVisibleStoreTabs(new List<InstalledGame> { new InstalledGame { Id = "emu:1", Name = "PCSX2", Store = "Emuladores" } }, new AppSettings());
                Assert(ptTabs.Any(t => t.Label == "Todos (1)"), "Aba PT-BR deveria ser 'Todos (1)'");
                Assert(ptTabs.Any(t => t.Label == "Emuladores (1)"), "Aba PT-BR deveria ser 'Emuladores (1)'");

                Loc.SetLanguage("en-US");
                Assert(Loc.IsEnglish, "Deveria estar em en-US");
                Assert(slot.RamSavedDisplay.StartsWith("Freed "), $"Esperava 'Freed ...', obteve '{slot.RamSavedDisplay}'");
                var enTabs = StoreGameScanner.BuildVisibleStoreTabs(new List<InstalledGame> { new InstalledGame { Id = "emu:1", Name = "PCSX2", Store = "Emuladores" } }, new AppSettings());
                Assert(enTabs.Any(t => t.Label == "All (1)"), "Aba EN-US deveria ser 'All (1)'");
                Assert(enTabs.Any(t => t.Label == "Emulators (1)"), "Aba EN-US deveria ser 'Emulators (1)'");

                var enPrompts = DevicePromptHelper.GetPrompts(ControlProfileKind.Keyboard, swapAB: false, isAuto: true);
                Assert(enPrompts.ProfileBadge.StartsWith("Profile: Keyboard"), $"Esperava 'Profile: Keyboard...', obteve '{enPrompts.ProfileBadge}'");

                // Em execução normal fora de pacote MSIX, self-update via GitHub deve estar habilitado.
                Assert(UpdateService.IsSelfUpdateSupported, "Fora de MSIX, auto-update GitHub deveria estar ativo.");
            }
            finally
            {
                Loc.SetLanguage("pt-BR");
            }
        }

        private static void TestUnlimitedSlotsAndViewModes()
        {
            var (availCommit, totalCommit) = RestPlay.Interop.NativeMethods.GetCommitMemoryInfo();
            Assert(totalCommit > 0, "TotalCommitBytes deveria ser > 0");
            Assert(availCommit > 0, "AvailCommitBytes deveria ser > 0");

            var vm = RestPlay.Interop.NativeMethods.GetVirtualMemoryHeadroom();
            Assert(vm.EffectiveAvailCommitBytes >= vm.CurrentAvailCommitBytes && vm.EffectiveAvailCommitBytes > 0,
                "EffectiveAvailCommitBytes deveria ser >= CurrentAvailCommitBytes e > 0");

            const ulong gb = 1024UL * 1024UL * 1024UL;
            var autoVm = RestPlay.Interop.NativeMethods.ComputeEffectiveCommitHeadroom(
                (ulong)(1.4 * gb),
                83UL * gb,
                64UL * gb,
                new[] { @"?:\pagefile.sys" },
                138UL * gb);
            Assert(autoVm.IsAutoExpandPageFile && autoVm.EffectiveAvailCommitBytes > 100UL * gb,
                "Pagefile automático com 138 GB livres deveria reportar > 100 GB de headroom efetivo");

            var disabledVm = RestPlay.Interop.NativeMethods.ComputeEffectiveCommitHeadroom(
                (ulong)(1.4 * gb),
                64UL * gb,
                64UL * gb,
                Array.Empty<string>(),
                138UL * gb);
            Assert(!disabledVm.IsAutoExpandPageFile && disabledVm.EffectiveAvailCommitBytes == (ulong)(1.4 * gb),
                "Sem pagefile o headroom efetivo deve permanecer igual ao commit atual");

            string tempDir = Path.Combine(Path.GetTempPath(), "RestPlaySlotsModeTest-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                string settingsPath = Path.Combine(tempDir, "settings.json");
                var settings = new AppSettings
                {
                    MaxSlots = 0,
                    LibraryViewMode = "List"
                };
                Assert(settings.IsUnlimitedSlots, "MaxSlots = 0 deveria ativar IsUnlimitedSlots");
                settings.Save(settingsPath);

                var loaded = AppSettings.Load(settingsPath);
                Assert(loaded.MaxSlots == 0 && loaded.IsUnlimitedSlots, "MaxSlots = 0 deveria persistir após Load");
                Assert(loaded.LibraryViewMode == "List", $"Esperava LibraryViewMode 'List', obteve '{loaded.LibraryViewMode}'");

                var tracker = new PlaytimeTrackerService(tempDir);
                var game = new InstalledGame { Id = "steam:999", ProductId = "999", Name = "Test Game", Store = "Steam" };
                tracker.AddManualSession(game, 600, "S1");
                tracker.AddManualSession(game, 900, "S2");
                tracker.ApplyStatsToGames(new[] { game });
                Assert(game.SessionCount == 2, $"Esperava SessionCount == 2, obteve {game.SessionCount}");
            }
            finally
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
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

                var pauseRes = await manager.PauseWindowAsync(hwnd, forceIgnoreList: true, captureScreenshot: false, preferredSlotNumber: 3);
                Assert(pauseRes.Success && pauseRes.Slot != null, $"PauseWindowAsync falhou: {pauseRes.Message}");
                Assert(pauseRes.Slot!.SlotNumber == 3, $"Esperava salvar no Slot 3 escolhido, salvou no Slot {pauseRes.Slot.SlotNumber}");
                Console.WriteLine($"       -> Pause OK: {pauseRes.Message}");

                // Testa proteção contra dupla pausa sobre janela já congelada (não deve travar).
                var dupSw = Stopwatch.StartNew();
                var dupRes = await manager.PauseWindowAsync(hwnd, forceIgnoreList: true, captureScreenshot: false);
                dupSw.Stop();
                Assert(!dupRes.Success, "Dupla pausa na mesma janela já congelada deveria ser recusada.");
                Assert(dupSw.ElapsedMilliseconds < 500, $"Dupla pausa demorou demais ({dupSw.ElapsedMilliseconds} ms).");

                Assert(pauseRes.Slot!.RamAfterBytes < pauseRes.Slot.RamBeforeBytes,
                    $"RAM deveria reduzir após EmptyWorkingSet (antes={pauseRes.Slot.RamBeforeBytes}, depois={pauseRes.Slot.RamAfterBytes})");

                string persistedFile = Path.Combine(tempDir, "active-slots.json");
                Assert(File.Exists(persistedFile), "active-slots.json não foi criado.");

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

        private static void TestDiagnosticsSentryAndGamepadFixes()
        {
            // 1. Mapeamento DirectInput comum (ex.: DragonRise / Logitech 0x046D)
            var dInput = GamepadInputService.MapWinMmButtons(0x046D, (1u << 1) | (1u << 2) | (1u << 8) | (1u << 9), RestPlay.Interop.NativeMethods.JOY_POVCENTERED);
            Assert(dInput.HasFlag(RestPlay.Interop.NativeMethods.XInputButtons.A), "D-Input bit 1 deveria mapear para A");
            Assert(dInput.HasFlag(RestPlay.Interop.NativeMethods.XInputButtons.B), "D-Input bit 2 deveria mapear para B");
            Assert(dInput.HasFlag(RestPlay.Interop.NativeMethods.XInputButtons.Back), "D-Input bit 8 deveria mapear para Back");
            Assert(dInput.HasFlag(RestPlay.Interop.NativeMethods.XInputButtons.Start), "D-Input bit 9 deveria mapear para Start");

            // 2. Sanitização de nome de usuário e Sentry DSN / Envelope
            string sample = $@"C:\Users\{Environment.UserName}\Documents\game.exe";
            string sanitized = DiagnosticLogger.Sanitize(sample);
            Assert(!sanitized.Contains(Environment.UserName, StringComparison.OrdinalIgnoreCase), "Sanitize deve mascarar o usuário");
            Assert(sanitized.Contains("<USER>"), "Sanitize deve inserir <USER>");

            bool parsedOk = SentryReporter.TryParseDsn("https://abc123@o123456.ingest.sentry.io/7890", out var parsed);
            Assert(parsedOk && parsed != null, "TryParseDsn deveria aceitar DSN válida");
            Assert(parsed!.EnvelopeEndpoint == "https://o123456.ingest.sentry.io/api/7890/envelope/", $"Endpoint inesperado: {parsed.EnvelopeEndpoint}");
            Assert(!SentryReporter.TryParseDsn("not-a-dsn", out _), "TryParseDsn deve rejeitar DSN inválida");

            Assert(!string.IsNullOrWhiteSpace(SentryReporter.BuiltInSentryDsn), "BuiltInSentryDsn deve estar configurada");
            Assert(SentryReporter.TryParseDsn(SentryReporter.BuiltInSentryDsn, out var builtInParsed) && builtInParsed != null,
                "BuiltInSentryDsn deve ser uma DSN válida");

            Exception sampleEx;
            try
            {
                throw new InvalidOperationException("Frame test");
            }
            catch (Exception ex)
            {
                sampleEx = ex;
            }

            byte[] envelope = SentryReporter.BuildSentryEnvelopeBytes(
                parsed,
                "Test event",
                "info",
                sampleEx,
                "sample log line",
                "note",
                "{}",
                out string eventId);
            string envText = System.Text.Encoding.UTF8.GetString(envelope);
            Assert(!string.IsNullOrWhiteSpace(eventId) && envText.Contains("restplay-diagnostic.log"), "Envelope Sentry deve incluir attachment");
            Assert(envText.Contains("\"stacktrace\"") && envText.Contains("\"frames\"") && envText.Contains("\"in_app\":true"),
                "Envelope Sentry deve incluir stacktrace simbolizada com frames in_app");
        }

        private static void TestSentryFixesConfidenceAndMultiWindow()
        {
            // 1. RESTPLAY-2: HasStickDeflection com short.MinValue (-32768) não deve lançar OverflowException
            Assert(GamepadInputService.HasStickDeflection(short.MinValue, 0), "short.MinValue deve indicar deflexão sem OverflowException");
            Assert(GamepadInputService.HasStickDeflection(0, short.MinValue), "short.MinValue no Y deve indicar deflexão sem OverflowException");
            Assert(!GamepadInputService.HasStickDeflection(0, 0), "Centro (0,0) não deve indicar deflexão");

            // 2. Fritchii classificado como emulador
            Assert(StoreGameScanner.TryClassifyEmulatorExecutable(@"C:\Games\Fritchii\fritchii.exe", out string emu) && emu == "Fritchii",
                "Fritchii deveria ser classificado como emulador");

            // 3. GameConfidence 3 níveis
            string tempDir = Path.Combine(Path.GetTempPath(), "RestPlayConfidenceTest-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                var mgr = new QuickResumeManager(new AppSettings(), tempDir);
                Assert(mgr.ClassifyWindowConfidence(new TrackedWindowInfo { ProcessName = "olk" }) == GameConfidence.Blocked,
                    "olk (Outlook) deveria ser Blocked");
                Assert(mgr.ClassifyWindowConfidence(new TrackedWindowInfo { ProcessName = "OUTLOOK" }) == GameConfidence.Blocked,
                    "OUTLOOK deveria ser Blocked");
                Assert(mgr.ClassifyWindowConfidence(new TrackedWindowInfo { ProcessName = "fritchii", ExecutablePath = @"C:\Games\Fritchii\fritchii.exe" }) == GameConfidence.Confirmed,
                    "Fritchii deveria ser Confirmed");
                Assert(mgr.ClassifyWindowConfidence(new TrackedWindowInfo { ProcessName = "myrandomtool", ExecutablePath = @"C:\Tools\myrandomtool.exe" }) == GameConfidence.Unconfirmed,
                    "App desconhecido deveria ser Unconfirmed");
            }
            finally
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }

            // 4. CompanionWindows serializa/desserializa corretamente
            var slot = new SuspendedSlot
            {
                SlotNumber = 1,
                ProcessId = 1234,
                ProcessName = "fritchii",
                CompanionWindows = new List<CompanionWindowState>
                {
                    new CompanionWindowState { WindowHandle = 99999, WasTopMost = true }
                }
            };
            string json = System.Text.Json.JsonSerializer.Serialize(slot);
            var restored = System.Text.Json.JsonSerializer.Deserialize<SuspendedSlot>(json);
            Assert(restored != null && restored.CompanionWindows.Count == 1 && restored.CompanionWindows[0].WindowHandle == 99999 && restored.CompanionWindows[0].WasTopMost,
                "CompanionWindows deveria persistir em JSON");
        }

        private static void TestBeta6ControllerArtworkPluralAndSentryDeviceTag()
        {
            // 1. FindSteamCachedCover busca recursivamente em subpastas SHA-1 e ignora mini-ícones < 4 KB
            string tempSteam = Path.Combine(Path.GetTempPath(), "RestPlaySteamCoverTest-" + Guid.NewGuid().ToString("N"));
            string appDir = Path.Combine(tempSteam, "1066890");
            string subDir = Path.Combine(appDir, "0faee2ce47f97562add92ba9029823cb6ed2596f");
            Directory.CreateDirectory(subDir);
            try
            {
                File.WriteAllBytes(Path.Combine(appDir, "tinyhash.jpg"), new byte[1024]);
                string expectedPortrait = Path.Combine(subDir, "library_600x900.jpg");
                File.WriteAllBytes(expectedPortrait, new byte[16384]);

                string? found = GameArtworkResolver.FindSteamCachedCover(tempSteam, "1066890");
                Assert(string.Equals(found, expectedPortrait, StringComparison.OrdinalIgnoreCase),
                    $"Esperava capa vertical em subpasta SHA-1, obteve '{found}'");
            }
            finally
            {
                try { Directory.Delete(tempSteam, recursive: true); } catch { }
            }

            // 2. Pluralização correta
            Loc.SetLanguage("pt-BR");
            Assert(Loc.FormatSessions(1) == "1 sessão", $"Esperava '1 sessão', obteve '{Loc.FormatSessions(1)}'");
            Assert(Loc.FormatSessions(5) == "5 sessões", $"Esperava '5 sessões', obteve '{Loc.FormatSessions(5)}'");
            Loc.SetLanguage("en-US");
            Assert(Loc.FormatSessions(1) == "1 session", $"Expected '1 session', got '{Loc.FormatSessions(1)}'");
            Assert(Loc.FormatSessions(5) == "5 sessions", $"Expected '5 sessions', got '{Loc.FormatSessions(5)}'");
            Loc.SetLanguage("pt-BR");

            // 3. Sentry device_id anônimo (8 chars hex, sem MachineName)
            string devId = SentryReporter.GetAnonymousDeviceId();
            Assert(devId.Length == 8 && devId.All(Uri.IsHexDigit), $"device_id inválido: '{devId}'");
            Assert(!devId.Contains(Environment.MachineName, StringComparison.OrdinalIgnoreCase), "device_id não pode expor MachineName");

            // 4. Combos com LB+RB e LT+RT + mapeamento HID (DualSense e Xbox BLE)
            Assert(GamepadInputService.IsComboSatisfied(
                RestPlay.Interop.NativeMethods.XInputButtons.LeftShoulder |
                RestPlay.Interop.NativeMethods.XInputButtons.RightShoulder |
                RestPlay.Interop.NativeMethods.XInputButtons.DPadDown,
                0, 0, RestPlay.Interop.NativeMethods.XInputButtons.DPadDown), "LB+RB+Down deveria disparar combo");
            Assert(GamepadInputService.IsComboSatisfied(
                RestPlay.Interop.NativeMethods.XInputButtons.DPadDown,
                240, 240, RestPlay.Interop.NativeMethods.XInputButtons.DPadDown), "LT+RT+Down deveria disparar combo");

            var dsButtons = GamepadInputService.MapHidButtons(0x054C, 0x0CE6, new ushort[] { 2, 5, 6, 7, 8 }, 18000, out byte lt, out byte rt);
            Assert(dsButtons.HasFlag(RestPlay.Interop.NativeMethods.XInputButtons.A) && lt == 255 && rt == 255,
                "DualSense HID deveria mapear Cross=A e L2/R2=LT/RT");
            var xbBle = GamepadInputService.MapHidButtons(0x045E, 0x02E0, new ushort[] { 1, 7, 8, 13 }, RestPlay.Interop.NativeMethods.JOY_POVCENTERED, out _, out _);
            Assert(xbBle.HasFlag(RestPlay.Interop.NativeMethods.XInputButtons.A) &&
                   xbBle.HasFlag(RestPlay.Interop.NativeMethods.XInputButtons.LeftShoulder) &&
                   xbBle.HasFlag(RestPlay.Interop.NativeMethods.XInputButtons.RightShoulder) &&
                   xbBle.HasFlag(RestPlay.Interop.NativeMethods.XInputButtons.Guide),
                "Xbox BLE HID deveria mapear A/LB/RB/Guide");
        }

        private static void TestUniversalControllerProtocolsMatrix()
        {
            // 1. Extração VID/PID em USB/BLE e Bluetooth Classic + nomes amigáveis
            ushort vid = 0, pid = 0;
            ControllerProtocolDecoder.ExtractVidPidFromDevicePath(@"\\?\HID#VID_057E&PID_2009#7&35c399e5&0&0000#{4d1e55b2}", ref vid, ref pid);
            Assert(vid == 0x057E && pid == 0x2009, $"USB VID/PID inválido: {vid:X4}:{pid:X4}");
            Assert(ControllerProtocolDecoder.ResolveFriendlyControllerName(vid, pid, null, null) == "Nintendo Switch Pro", "Nome Switch Pro incorreto");

            vid = 0; pid = 0;
            ControllerProtocolDecoder.ExtractVidPidFromDevicePath(@"\\?\HID#{00001124-0000-1000-8000-00805f9b34fb}_VID&0002054c_PID&0ce6#8&1234", ref vid, ref pid);
            Assert(vid == 0x054C && pid == 0x0CE6, $"BT Classic VID/PID inválido: {vid:X4}:{pid:X4}");
            Assert(ControllerProtocolDecoder.ResolveFriendlyControllerName(vid, pid, null, null) == "PS5 DualSense", "Nome DualSense incorreto");

            // 2. Switch Pro 0x30 (byte 1 = timer 60Hz girando + ruído IMU nos bytes 13..48 => 0 botões fantasmas!)
            int cx = 0, cy = 0;
            byte[] swIdle = new byte[49];
            swIdle[0] = 0x30;
            swIdle[6] = 0x00; swIdle[7] = 0x08; swIdle[8] = 0x80; // ~2048, ~2048
            for (int t = 0; t < 256; t++)
            {
                swIdle[1] = (byte)t;
                swIdle[15] = (byte)(t ^ 0xAA);
                Assert(ControllerProtocolDecoder.TryDecodeNintendoSwitch(0x2009, swIdle, ref cx, ref cy, out var idleDec), "Switch idle falhou");
                Assert(idleDec.Valid && idleDec.Buttons == RestPlay.Interop.NativeMethods.XInputButtons.None && idleDec.ThumbLX == 0 && idleDec.ThumbLY == 0,
                    $"Timer 60Hz (t={t}) gerou botão fantasma: {idleDec.Buttons}");
            }

            // Switch Pro 0x30 ativo: R (0x40) + ZR (0x80), Home (0x10), L (0x40) + DPadDown (0x01)
            byte[] swActive = (byte[])swIdle.Clone();
            swActive[3] = 0xC0; // R + ZR
            swActive[4] = 0x10; // Home
            swActive[5] = 0x41; // L + DPadDown
            Assert(ControllerProtocolDecoder.TryDecodeNintendoSwitch(0x2009, swActive, ref cx, ref cy, out var actDec), "Switch ativo falhou");
            Assert(actDec.Buttons.HasFlag(RestPlay.Interop.NativeMethods.XInputButtons.LeftShoulder) &&
                   actDec.Buttons.HasFlag(RestPlay.Interop.NativeMethods.XInputButtons.RightShoulder) &&
                   actDec.Buttons.HasFlag(RestPlay.Interop.NativeMethods.XInputButtons.DPadDown) &&
                   actDec.Buttons.HasFlag(RestPlay.Interop.NativeMethods.XInputButtons.Guide) &&
                   actDec.RightTrigger == 255,
                $"Switch Pro ativo incorreto: {actDec.Buttons}");

            // Switch handshake 0x81 => Valid == false
            byte[] swHandshake = new byte[] { 0x81, 0x01, 0x02 };
            Assert(ControllerProtocolDecoder.TryDecodeNintendoSwitch(0x2009, swHandshake, ref cx, ref cy, out var hsDec) && !hsDec.Valid,
                "Handshake 0x81 deve ser ignorado (Valid=false)");

            // 3. DualShock 4 USB (0x01) e Bluetooth (0x11)
            byte[] ds4Usb = new byte[12];
            ds4Usb[0] = 0x01; ds4Usb[1] = 128; ds4Usb[2] = 128;
            ds4Usb[5] = 0x20 | 0x04; // Cross (A) + DPadDown (4)
            ds4Usb[6] = 0x03;        // L1 + R1
            ds4Usb[7] = 0x01;        // PS (Guide)
            ds4Usb[8] = 200; ds4Usb[9] = 180;
            Assert(ControllerProtocolDecoder.TryDecodeSony(0x09CC, ds4Usb, out var ds4Dec) && ds4Dec.Valid &&
                   ds4Dec.Buttons.HasFlag(RestPlay.Interop.NativeMethods.XInputButtons.A) &&
                   ds4Dec.Buttons.HasFlag(RestPlay.Interop.NativeMethods.XInputButtons.DPadDown) &&
                   ds4Dec.Buttons.HasFlag(RestPlay.Interop.NativeMethods.XInputButtons.LeftShoulder) &&
                   ds4Dec.Buttons.HasFlag(RestPlay.Interop.NativeMethods.XInputButtons.RightShoulder) &&
                   ds4Dec.Buttons.HasFlag(RestPlay.Interop.NativeMethods.XInputButtons.Guide) &&
                   ds4Dec.LeftTrigger == 200 && ds4Dec.RightTrigger == 180,
                "DS4 USB 0x01 incorreto");

            byte[] ds4Bt = new byte[14];
            ds4Bt[0] = 0x11; ds4Bt[3] = 128; ds4Bt[4] = 128;
            ds4Bt[7] = 0x40 | 0x08; // Circle (B) + Hat neutral (8)
            Assert(ControllerProtocolDecoder.TryDecodeSony(0x09CC, ds4Bt, out var ds4BtDec) && ds4BtDec.Valid &&
                   ds4BtDec.Buttons == RestPlay.Interop.NativeMethods.XInputButtons.B,
                "DS4 BT 0x11 incorreto");

            // 4. DualSense Extended BT (0x31, 78 bytes, offset = 2, seq byte 8 ignorado)
            byte[] dsBt = new byte[78];
            dsBt[0] = 0x31; dsBt[2] = 128; dsBt[3] = 128;
            dsBt[6] = 250; dsBt[7] = 120; // LT / RT
            dsBt[8] = 0xFF;               // sequence counter — must be ignored!
            dsBt[9] = 0x20 | 0x08;        // Cross (A) + neutral hat
            dsBt[10] = 0x03;              // L1 + R1
            dsBt[11] = 0x01;              // PS (Guide)
            Assert(ControllerProtocolDecoder.TryDecodeSony(0x0CE6, dsBt, out var dsBtDec) && dsBtDec.Valid &&
                   dsBtDec.Buttons.HasFlag(RestPlay.Interop.NativeMethods.XInputButtons.A) &&
                   dsBtDec.Buttons.HasFlag(RestPlay.Interop.NativeMethods.XInputButtons.LeftShoulder) &&
                   dsBtDec.Buttons.HasFlag(RestPlay.Interop.NativeMethods.XInputButtons.RightShoulder) &&
                   dsBtDec.Buttons.HasFlag(RestPlay.Interop.NativeMethods.XInputButtons.Guide) &&
                   dsBtDec.LeftTrigger == 250 && dsBtDec.RightTrigger == 120,
                "DualSense Extended BT 0x31 incorreto");
        }

        private static void TestStrictLibraryConfidenceAndWindowsAppsProtection()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "RestPlayStrictConfTest-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                var mgr = new QuickResumeManager(new AppSettings(), tempDir);
                mgr.UpdateKnownGames(new[]
                {
                    new InstalledGame
                    {
                        Id = "steam:2161700",
                        Name = "Persona 3 Reload",
                        Store = "Steam",
                        InstallLocation = @"D:\SteamLibrary\steamapps\common\P3R",
                        ExecutablePath = @"D:\SteamLibrary\steamapps\common\P3R\P3R.exe",
                        IsUtility = false
                    },
                    new InstalledGame
                    {
                        Id = "steam:431960",
                        Name = "Wallpaper Engine",
                        Store = "Steam",
                        InstallLocation = @"C:\Program Files (x86)\Steam\steamapps\common\wallpaper_engine",
                        ExecutablePath = @"C:\Program Files (x86)\Steam\steamapps\common\wallpaper_engine\wallpaper64.exe",
                        IsUtility = true,
                        IsPinned = false
                    }
                });

                // 1. WhatsApp.Root em WindowsApps deve ser Blocked
                string waPath = @"C:\Program Files\WindowsApps\5319275A.WhatsAppDesktop_2.2649.103.0_x64__cv1g1gvanyjgm\WhatsApp.Root.exe";
                Assert(mgr.IsBlockedDesktopProcess("WhatsApp.Root", waPath), "WhatsApp.Root deve ser Blocked");
                Assert(mgr.ClassifyWindowConfidence(new TrackedWindowInfo { ProcessName = "WhatsApp.Root", ExecutablePath = waPath }) == GameConfidence.Blocked,
                    "WhatsApp.Root deve ter confiança Blocked");

                // 2. App desconhecido em WindowsApps NÃO pode ser Confirmed (nunca rotular como Xbox!)
                string unknownStorePath = @"C:\Program Files\WindowsApps\Publisher.SomeTool_1.0_x64\SomeCustomStoreTool.exe";
                Assert(mgr.ClassifyWindowConfidence(new TrackedWindowInfo { ProcessName = "SomeCustomStoreTool", ExecutablePath = unknownStorePath }) == GameConfidence.Unconfirmed,
                    "App desconhecido em WindowsApps deve ser Unconfirmed");

                // 3. Jogo real da biblioteca -> Confirmed; Utilitário não fixado -> Unconfirmed
                Assert(mgr.ClassifyWindowConfidence(new TrackedWindowInfo { ProcessName = "P3R", ExecutablePath = @"D:\SteamLibrary\steamapps\common\P3R\P3R.exe" }) == GameConfidence.Confirmed,
                    "P3R na biblioteca deve ser Confirmed");
                Assert(mgr.ClassifyWindowConfidence(new TrackedWindowInfo { ProcessName = "wallpaper64", ExecutablePath = @"C:\Program Files (x86)\Steam\steamapps\common\wallpaper_engine\wallpaper64.exe" }) == GameConfidence.Unconfirmed,
                    "Utilitário Steam não fixado deve ser Unconfirmed");
            }
            finally
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        }

        private sealed class FakeChunkedHandler : System.Net.Http.HttpMessageHandler
        {
            private readonly byte[] _payload;
            private readonly bool _failMidStream;

            public FakeChunkedHandler(byte[] payload, bool failMidStream)
            {
                _payload = payload;
                _failMidStream = failMidStream;
            }

            protected override System.Threading.Tasks.Task<System.Net.Http.HttpResponseMessage> SendAsync(
                System.Net.Http.HttpRequestMessage request,
                CancellationToken cancellationToken)
            {
                var stream = _failMidStream
                    ? (Stream)new FailingStream(_payload, _payload.Length / 2)
                    : new MemoryStream(_payload, writable: false);
                var content = new System.Net.Http.StreamContent(stream, 16384);
                content.Headers.ContentLength = _payload.Length;
                var resp = new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = content };
                return System.Threading.Tasks.Task.FromResult(resp);
            }
        }

        private sealed class FailingStream : Stream
        {
            private readonly byte[] _data;
            private readonly int _failAt;
            private int _pos;

            public FailingStream(byte[] data, int failAt) { _data = data; _failAt = failAt; }
            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => _data.Length;
            public override long Position { get => _pos; set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            public override int Read(byte[] buffer, int offset, int count)
            {
                if (_pos >= _failAt)
                    throw new IOException("Simulated network drop");
                int toCopy = Math.Min(count, Math.Min(_failAt - _pos, _data.Length - _pos));
                Buffer.BlockCopy(_data, _pos, buffer, offset, toCopy);
                _pos += toCopy;
                return toCopy;
            }
        }

        private static async Task TestUpdateStreamingDownloadAndProgress()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "RestPlayUpdateStreamTest-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                byte[] payload = new byte[256 * 1024];
                new Random(42).NextBytes(payload);

                string dest = Path.Combine(tempDir, "RestPlay-v0.9.0-beta.9-win-x64-standalone.zip");
                var messages = new List<string>();
                using (var client = new System.Net.Http.HttpClient(new FakeChunkedHandler(payload, failMidStream: false)) { Timeout = Timeout.InfiniteTimeSpan })
                {
                    await UpdateService.DownloadToFileWithProgressAsync(
                        client,
                        "https://example.test/update.zip",
                        dest,
                        "RestPlay-test.zip",
                        m => messages.Add(m));
                }

                Assert(File.Exists(dest), "Arquivo final não foi criado.");
                Assert(!File.Exists(dest + ".part"), "Arquivo .part residual deveria ser movido.");
                byte[] written = await File.ReadAllBytesAsync(dest);
                Assert(written.SequenceEqual(payload), "Conteúdo baixado difere do payload original.");
                Assert(messages.Any(m => m.Contains("100%") && m.Contains("MB")), "Progresso final deve exibir MB e 100%.");

                string failDest = Path.Combine(tempDir, "fail-update.zip");
                bool threw = false;
                using (var failClient = new System.Net.Http.HttpClient(new FakeChunkedHandler(payload, failMidStream: true)) { Timeout = Timeout.InfiniteTimeSpan })
                {
                    try
                    {
                        await UpdateService.DownloadToFileWithProgressAsync(
                            failClient,
                            "https://example.test/fail.zip",
                            failDest,
                            "fail-update.zip");
                    }
                    catch (IOException)
                    {
                        threw = true;
                    }
                }

                Assert(threw, "Deveria propagar IOException em queda de rede.");
                Assert(!File.Exists(failDest), "Arquivo final não deveria existir após falha.");
                Assert(!File.Exists(failDest + ".part"), "Arquivo .part deveria ser limpo após falha.");
            }
            finally
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        }

        private static void TestVirtualKeyboardModelAndModalityRules()
        {
            // 1. Regras de abertura automática (Mouse físico vs Toque vs Moonlight Touch Mode)
            Assert(!VirtualKeyboardModel.ShouldAutoOpenOnPointerTap(false, false, true, 50),
                "Mouse físico com trilha contínua não deve abrir teclado virtual.");
            Assert(VirtualKeyboardModel.ShouldAutoOpenOnPointerTap(true, false, false, 10),
                "Toque genuíno deve sempre abrir teclado virtual.");
            Assert(VirtualKeyboardModel.ShouldAutoOpenOnPointerTap(false, true, true, 600),
                "Salto direto no Moonlight Touch Mode com controle/perfil console deve abrir teclado virtual.");
            Assert(!VirtualKeyboardModel.ShouldAutoOpenOnPointerTap(false, true, false, 600),
                "Perfil Keyboard puro sem toque não deve abrir teclado virtual.");

            // 2. Layouts de texto, Shift, Símbolos/Acentos PT-BR e Numérico
            var lower = VirtualKeyboardModel.BuildRows(false, false, false, isPortuguese: true);
            Assert(lower.Count == 5, "Layout de texto deve ter 5 linhas.");
            Assert(lower[1].Any(k => k.Value == "q"), "Linha 1 normal deve conter 'q'.");

            var upper = VirtualKeyboardModel.BuildRows(false, true, false, isPortuguese: true);
            Assert(upper[1].Any(k => k.Value == "Q"), "Linha 1 Shift deve conter 'Q'.");

            var sym = VirtualKeyboardModel.BuildRows(false, false, true, isPortuguese: true);
            Assert(sym[0].Any(k => k.Value == "ç") && sym[0].Any(k => k.Value == "ã"),
                "Modo ?!# deve incluir acentos PT-BR ('ç', 'ã').");

            var num = VirtualKeyboardModel.BuildRows(true, false, false, isPortuguese: true);
            Assert(num.Count == 5 && num[0].Count == 3, "Layout numérico compacto deve ter grade 3x3 no topo.");

            // 3. Operações de texto puras
            var (t1, c1) = VirtualKeyboardModel.ApplyChar("zelda", 5, "!");
            Assert(t1 == "zelda!" && c1 == 6, "ApplyChar no final incorreto.");
            var (t2, c2) = VirtualKeyboardModel.ApplyChar(t1, 0, "The ");
            Assert(t2 == "The zelda!" && c2 == 4, "ApplyChar no início incorreto.");
            var (t3, c3) = VirtualKeyboardModel.ApplyBackspace(t2, c2);
            Assert(t3 == "Thezelda!" && c3 == 3, "ApplyBackspace no meio incorreto.");
            Assert(VirtualKeyboardModel.MoveCaret(t3, c3, -10) == 0, "MoveCaret inferior falhou.");
            Assert(VirtualKeyboardModel.MoveCaret(t3, c3, 99) == t3.Length, "MoveCaret superior falhou.");
        }
    }
}
