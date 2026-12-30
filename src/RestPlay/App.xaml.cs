using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Interop;
using System.Windows.Threading;
using RestPlay.Interop;
using RestPlay.Models;
using RestPlay.Services;
using RestPlay.UI;

namespace RestPlay
{
    public partial class App : System.Windows.Application
    {
        private const string SingleInstanceMutexName = @"Local\PcQuickResume_SingleInstance_Mutex";
        private const string ShowOverlayEventName = @"Local\PcQuickResume_ShowOverlay_Event";

        private Mutex? _instanceMutex;
        private EventWaitHandle? _showOverlayEvent;
        private RegisteredWaitHandle? _showOverlayWaitHandle;

        private AppSettings _settings = new AppSettings();
        private QuickResumeManager _manager = null!;
        private StoreGameScanner _scanner = new StoreGameScanner();
        private PlaytimeTrackerService _playtime = null!;
        private GamepadInputService _gamepad = null!;
        private InputGuardService _inputGuard = null!;
        private RdpSessionService _rdpSession = new RdpSessionService();
        private OverlayWindow _overlay = null!;
        private DispatcherTimer _foregroundTimer = null!;
        private DispatcherTimer _playtimeTimer = null!;
        private NotifyIcon? _trayIcon;
        private Icon? _generatedIcon;
        private List<InstalledGame> _installedGames = new List<InstalledGame>();
        private bool _hasDebugPrivilege;
        private bool _isSessionLocked;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            bool showOnStart = e.Args.Any(a => string.Equals(a, "--show-overlay", StringComparison.OrdinalIgnoreCase));

            bool isNewInstance;
            _instanceMutex = new Mutex(true, SingleInstanceMutexName, out isNewInstance);
            if (!isNewInstance)
            {
                if (showOnStart)
                {
                    try
                    {
                        using var evt = EventWaitHandle.OpenExisting(ShowOverlayEventName);
                        evt.Set();
                    }
                    catch
                    {
                        // Ignore if event isn't ready.
                    }
                }
                Shutdown();
                return;
            }

            _showOverlayEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowOverlayEventName);
            _showOverlayWaitHandle = ThreadPool.RegisterWaitForSingleObject(
                _showOverlayEvent,
                (_, __) => Dispatcher.BeginInvoke(ShowOverlay),
                null,
                Timeout.Infinite,
                executeOnlyOnce: false);

            _hasDebugPrivilege = NativeMethods.EnableDebugPrivilege();
            _settings = AppSettings.Load();
            DiagnosticLogger.Initialize();
            HookGlobalExceptionHandlers();
            Loc.SetLanguage(_settings.Language);
            Loc.LanguageChanged += () => Dispatcher.BeginInvoke(RebuildTrayMenu);
            _manager = new QuickResumeManager(_settings);
            _playtime = new PlaytimeTrackerService();
            _installedGames = _scanner.ScanAll(_settings);
            _manager.UpdateKnownGames(_installedGames);
            _playtime.UpdateKnownGames(_installedGames);
            _playtime.ApplyStatsToGames(_installedGames);

            _overlay = new OverlayWindow(_settings, _manager, _scanner, _playtime, _installedGames, _hasDebugPrivilege);
            IntPtr hwnd = new WindowInteropHelper(_overlay).EnsureHandle();
            _manager.SetOverlayWindowHandle(hwnd);
            _manager.SetShutdownBlockWindowHandle(hwnd);

            _rdpSession.Attach(hwnd);
            _rdpSession.ToggleOverlayHotkeyPressed += TriggerToggleOverlayDebounced;
            _rdpSession.QuickPauseHotkeyPressed += TriggerQuickPauseDebounced;
            _rdpSession.EmergencyResumeAllHotkeyPressed += TriggerEmergencyResumeAllDebounced;
            _rdpSession.RdpConnected += OnRdpConnected;
            _rdpSession.ConsoleConnected += () => Dispatcher.BeginInvoke(() => _overlay.RefreshSessionStatus());
            _rdpSession.SessionLocked += () => _isSessionLocked = true;
            _rdpSession.SessionUnlocked += () => _isSessionLocked = false;

            _inputGuard = new InputGuardService();
            _inputGuard.ToggleOverlayRequested += ToggleOverlay;
            _inputGuard.QuickPauseRequested += async () => await QuickPauseActiveGameAsync();
            _inputGuard.EmergencyResumeAllRequested += EmergencyResumeAll;
            if (_settings.AutoRestoreKeyboardLayout)
            {
                _inputGuard.RestoreKeyboardAndCursor(unloadIntrusiveUsLayout: true);
            }
            _inputGuard.Start();

            _gamepad = new GamepadInputService(_settings.GamepadCombo, _settings.ComboHoldMs)
            {
                SwapConfirmCancelButtons = _settings.SwapConfirmCancelButtons
            };
            _gamepad.AttachWindowHandle(hwnd);
            _gamepad.ToggleOverlayRequested += ToggleOverlay;
            _gamepad.QuickPauseRequested += async () => await QuickPauseActiveGameAsync(openOverlayAfterPause: true);
            _gamepad.QuickResumeLastRequested += async () => await QuickResumeLastSlotAsync();
            _gamepad.NavigateDirection += dir => _overlay.HandleGamepadDirection(dir);
            _gamepad.ActionA += () => _overlay.HandleGamepadA();
            _gamepad.ActionB += () => _overlay.HandleGamepadB();
            _gamepad.ActionX += () => _overlay.HandleGamepadX();
            _gamepad.ActionY += () => _overlay.HandleGamepadY();
            _gamepad.ActionStart += () => _overlay.HandleGamepadStart();
            _gamepad.PrevTab += () => _overlay.HandleGamepadTab(-1);
            _gamepad.NextTab += () => _overlay.HandleGamepadTab(1);
            _gamepad.ControllerStatusChanged += label => Dispatcher.BeginInvoke(() => _overlay.SetControllerStatus(label));
            _gamepad.DiagnosticTraceChanged += trace => Dispatcher.BeginInvoke(() => _overlay.UpdateLiveControllerTrace(trace));
            _gamepad.Start();

            _overlay.SetControllerDumpProvider(() => _gamepad.BuildControllersDiagnosticJson());
            _overlay.SetControllerStatus(_gamepad.ActiveControllerLabel);
            _overlay.OverlayHidden += () => _gamepad.IsOverlayOpen = false;
            _overlay.SwapButtonsChanged += swap => _gamepad.SwapConfirmCancelButtons = swap;
            _overlay.ElevateRequested += RestartAsAdmin;
            _overlay.LibraryReloaded += games =>
            {
                _installedGames = games;
                _manager.UpdateKnownGames(games);
                _playtime.UpdateKnownGames(games);
                _playtime.ApplyStatsToGames(games);
            };
            _overlay.BeforeHibernate += () => _playtime.FlushAndStop();
            _overlay.GamePausedHook += OnGamePaused;
            _overlay.BeforeGameResumedHook += OnBeforeGameResumedAsync;
            _overlay.RestoreKeyboardRequested += () => _inputGuard.RestoreKeyboardAndCursor(unloadIntrusiveUsLayout: true);

            _foregroundTimer = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromMilliseconds(500)
            };
            _foregroundTimer.Tick += (_, __) =>
            {
                if (!_overlay.IsVisible)
                    _manager.TrackForegroundWindow();
            };
            _foregroundTimer.Start();

            _playtimeTimer = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromSeconds(1)
            };
            _playtimeTimer.Tick += (_, __) =>
            {
                bool isConsole = RdpSessionService.IsCurrentSessionConsole();
                _playtime.TickOneSecond(_manager.LastActiveGameWindow, _manager.Slots, _isSessionLocked, isConsole);
                if (_overlay.IsVisible)
                    _overlay.UpdateLiveActiveGameHeader();
            };
            _playtimeTimer.Start();

            SetupTrayIcon();

            if (showOnStart)
            {
                ShowOverlay();
            }
            else
            {
                _trayIcon?.ShowBalloonTip(
                    2500,
                    Loc.Pick("RestPlay ativo", "RestPlay is running"),
                    Loc.Format("Atalhos: {0} ou segure L1 + R1 + Baixo no controle.", "Hotkeys: {0} or hold L1 + R1 + Down on controller.", _settings.ToggleOverlayHotkey),
                    ToolTipIcon.Info);
            }
        }

        private void SetupTrayIcon()
        {
            _generatedIcon = LoadAppIcon() ?? CreateTrayIcon();
            _trayIcon = new NotifyIcon
            {
                Icon = _generatedIcon,
                Text = "RestPlay",
                Visible = true
            };
            _trayIcon.DoubleClick += (_, __) => ToggleOverlay();
            RebuildTrayMenu();
        }

        private void RebuildTrayMenu()
        {
            if (_trayIcon == null)
                return;

            var menu = new ContextMenuStrip();
            menu.Items.Add(Loc.Pick("Abrir RestPlay (Ctrl+Shift+Q / Ctrl+F9)", "Open RestPlay (Ctrl+Shift+Q / Ctrl+F9)"), null, (_, __) => ShowOverlay());
            menu.Items.Add(Loc.Pick("Histórico de Sessões", "Session History"), null, (_, __) =>
            {
                ShowOverlay();
                _overlay.OpenHistoryModal();
            });
            menu.Items.Add(Loc.Pick("Pausar Jogo Atual (Ctrl+Shift+P / Ctrl+F10)", "Pause Active Game (Ctrl+Shift+P / Ctrl+F10)"), null, async (_, __) => await QuickPauseActiveGameAsync());
            menu.Items.Add(Loc.Pick("Retomar Todos os Jogos (Ctrl+Alt+Shift+R)", "Resume All Games (Ctrl+Alt+Shift+R)"), null, (_, __) => EmergencyResumeAll());
            menu.Items.Add(Loc.Pick("Restaurar Acentos / Teclado e Mouse", "Restore Keyboard & Cursor"), null, (_, __) =>
            {
                string msg = _inputGuard.RestoreKeyboardAndCursor(unloadIntrusiveUsLayout: true);
                _trayIcon?.ShowBalloonTip(2500, "RestPlay", msg, ToolTipIcon.Info);
            });
            menu.Items.Add(Loc.Pick("Exportar Diagnóstico (.zip)", "Export Diagnostic (.zip)"), null, (_, __) =>
            {
                try
                {
                    string zip = DiagnosticLogger.CreateDiagnosticZip(_settings, _gamepad.BuildControllersDiagnosticJson());
                    System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{zip}\"");
                }
                catch (Exception ex)
                {
                    DiagnosticLogger.Error("Diagnostics", "Tray export failed.", ex);
                }
            });
            if (!_hasDebugPrivilege)
            {
                menu.Items.Add(Loc.Pick("Reiniciar como Administrador", "Restart as Administrator"), null, (_, __) => RestartAsAdmin());
            }
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(Loc.Pick("Sair do RDP -> Modo Console (tscon)", "Return RDP -> Console Mode (tscon)"), null, (_, __) =>
            {
                if (!RdpSessionService.DisconnectRdpToConsole(out string msg))
                {
                    _trayIcon?.ShowBalloonTip(3000, "RestPlay", msg, ToolTipIcon.Warning);
                }
            });
            menu.Items.Add(Loc.Pick("Hibernar PC (0W / Wake-on-LAN)", "Hibernate PC (0W / Wake-on-LAN)"), null, (_, __) =>
            {
                _playtime.FlushAndStop();
                if (!RdpSessionService.HibernatePc(out string msg))
                {
                    _trayIcon?.ShowBalloonTip(3000, "RestPlay", msg, ToolTipIcon.Warning);
                }
            });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(Loc.Pick("⭐ Dar Estrela no GitHub", "⭐ Star on GitHub"), null, (_, __) => OpenExternalUrl(UpdateService.RepoPageUrl));
            menu.Items.Add(Loc.Pick("☕ Apoiar (Buy Me a Coffee)", "☕ Support (Buy Me a Coffee)"), null, (_, __) => OpenExternalUrl(UpdateService.BuyMeACoffeeUrl));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(Loc.Pick("Sair", "Exit"), null, (_, __) => ExitApplication());

            _trayIcon.ContextMenuStrip?.Dispose();
            _trayIcon.ContextMenuStrip = menu;
        }

        private static Icon? LoadAppIcon()
        {
            try
            {
                string? exePath = Environment.ProcessPath;
                if (!string.IsNullOrWhiteSpace(exePath) && System.IO.File.Exists(exePath))
                {
                    return Icon.ExtractAssociatedIcon(exePath);
                }
            }
            catch
            {
                // Fallback to generated icon.
            }
            return null;
        }

        private static Icon CreateTrayIcon()
        {
            using var bmp = new Bitmap(32, 32);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using var bg = new SolidBrush(Color.FromArgb(255, 13, 17, 23));
                using var border = new Pen(Color.FromArgb(255, 56, 189, 248), 2.5f);
                g.FillEllipse(bg, 2, 2, 28, 28);
                g.DrawEllipse(border, 2, 2, 28, 28);

                // Símbolo de pause/resume estilizado
                using var fg = new SolidBrush(Color.FromArgb(255, 56, 189, 248));
                g.FillRectangle(fg, 10, 10, 4, 12);
                var triangle = new[] { new PointF(17, 10), new PointF(24, 16), new PointF(17, 22) };
                g.FillPolygon(fg, triangle);
            }

            IntPtr hIcon = bmp.GetHicon();
            return Icon.FromHandle(hIcon);
        }

        private void TriggerToggleOverlayDebounced()
        {
            if (_inputGuard.TryTriggerWithCooldown("toggle"))
                ToggleOverlay();
        }

        private async void TriggerQuickPauseDebounced()
        {
            if (_inputGuard.TryTriggerWithCooldown("pause"))
                await QuickPauseActiveGameAsync();
        }

        private void TriggerEmergencyResumeAllDebounced()
        {
            if (_inputGuard.TryTriggerWithCooldown("resume_all"))
                EmergencyResumeAll();
        }

        private void ToggleOverlay()
        {
            if (_overlay.IsVisible)
                HideOverlay();
            else
                ShowOverlay();
        }

        private void ShowOverlay()
        {
            _manager.TrackForegroundWindow();
            if (_settings.AutoRestoreKeyboardLayout)
                _inputGuard.RestoreKeyboardAndCursor(unloadIntrusiveUsLayout: true);
            _overlay.PrepareAndShow();
            _gamepad.IsOverlayOpen = true;
            _gamepad.NotifyOverlayOpened();
        }

        private void HookGlobalExceptionHandlers()
        {
            DispatcherUnhandledException += (_, args) =>
            {
                DiagnosticLogger.Error("Crash.Dispatcher", "Unhandled UI exception.", args.Exception);
                _ = SentryReporter.CaptureAndSendAsync(
                    _settings,
                    args.Exception.Message,
                    "fatal",
                    args.Exception,
                    "DispatcherUnhandledException",
                    _gamepad?.BuildControllersDiagnosticJson());
                args.Handled = true;
            };

            AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            {
                var ex = args.ExceptionObject as Exception;
                DiagnosticLogger.Error("Crash.AppDomain", $"Unhandled domain exception (IsTerminating={args.IsTerminating}).", ex);
                if (ex != null)
                {
                    try
                    {
                        SentryReporter.CaptureAndSendAsync(
                            _settings,
                            ex.Message,
                            "fatal",
                            ex,
                            $"AppDomain.UnhandledException (IsTerminating={args.IsTerminating})",
                            _gamepad?.BuildControllersDiagnosticJson()).GetAwaiter().GetResult();
                    }
                    catch
                    {
                        // Best-effort only.
                    }
                }
            };

            System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, args) =>
            {
                DiagnosticLogger.Error("Crash.Task", "Unobserved task exception.", args.Exception);
                _ = SentryReporter.CaptureAndSendAsync(
                    _settings,
                    args.Exception.Message,
                    "error",
                    args.Exception,
                    "TaskScheduler.UnobservedTaskException",
                    _gamepad?.BuildControllersDiagnosticJson());
                args.SetObserved();
            };
        }

        private void HideOverlay()
        {
            _overlay.HideOverlay();
            if (!_overlay.IsVisible)
                _gamepad.IsOverlayOpen = false;
        }

        private static void OpenExternalUrl(string url)
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = url,
                    UseShellExecute = true
                });
            }
            catch
            {
            }
        }

        private async System.Threading.Tasks.Task QuickPauseActiveGameAsync(bool openOverlayAfterPause = false)
        {
            if (_manager.IsBusy)
                return;

            var info = _manager.GetPausableActiveGame();
            if (info == null)
            {
                if (_overlay.IsVisible)
                {
                    _overlay.RefreshAll("Nenhum jogo em execução atrás do menu para pausar.");
                }
                else if (openOverlayAfterPause)
                {
                    ShowOverlay();
                    _overlay.RefreshAll("Nenhum jogo ativo detectado para pausar.");
                }
                else
                {
                    _trayIcon?.ShowBalloonTip(2500, "RestPlay", "Nenhum jogo ativo detectado para pausar.", ToolTipIcon.Info);
                }
                return;
            }

            if (_manager.ClassifyWindowConfidence(info) == GameConfidence.Unconfirmed)
            {
                ShowOverlay();
                await _overlay.RequestPauseWithValidationAsync(info);
                return;
            }

            var result = await _manager.PauseWindowAsync(info.WindowHandle);
            string extraMsg = string.Empty;
            if (result.Success && result.Slot != null)
            {
                extraMsg = OnGamePaused(result.Slot);
            }
            string fullMsg = string.IsNullOrWhiteSpace(extraMsg) ? result.Message : $"{result.Message} {extraMsg}";
            _trayIcon?.ShowBalloonTip(
                3000,
                "RestPlay",
                fullMsg,
                result.Success ? ToolTipIcon.Info : ToolTipIcon.Warning);

            if (openOverlayAfterPause && result.Success && !_overlay.IsVisible)
            {
                ShowOverlay();
            }
            if (_overlay.IsVisible)
                _overlay.RefreshAll(fullMsg);
        }

        private async System.Threading.Tasks.Task QuickResumeLastSlotAsync()
        {
            var slot = _manager.Slots.OrderByDescending(s => s.PausedAtUtc).FirstOrDefault();
            if (slot == null)
            {
                if (_overlay.IsVisible)
                    _overlay.RefreshAll("Nenhum jogo pausado nos slots.");
                else
                {
                    ShowOverlay();
                    _overlay.RefreshAll("Nenhum jogo pausado nos slots para retomar.");
                }
                return;
            }

            if (_overlay.IsVisible)
                _overlay.ForceCloseOverlay();
            _gamepad.IsOverlayOpen = false;

            await OnBeforeGameResumedAsync(slot);
            var result = await _manager.ResumeOrSwapSlotAsync(slot.SlotNumber, IntPtr.Zero);
            if (!result.Success)
            {
                ShowOverlay();
                _overlay.RefreshAll(result.Message);
            }
        }

        private string OnGamePaused(SuspendedSlot slot)
        {
            _playtime.FinalizeSessionForProcess(slot.ProcessId);
            if (_settings.AutoRestoreKeyboardLayout)
                _inputGuard.RestoreKeyboardAndCursor(unloadIntrusiveUsLayout: true);

            if (_settings.CloseSteamWhenPaused && string.Equals(slot.StoreName, "Steam", StringComparison.OrdinalIgnoreCase))
            {
                bool skipForGame = !string.IsNullOrWhiteSpace(slot.GameKey) &&
                                   _settings.NeverCloseSteamGameKeys.Contains(slot.GameKey, StringComparer.OrdinalIgnoreCase);
                if (!skipForGame)
                {
                    SteamClientController.CloseSteamForPausedSlot(_manager.Slots, _installedGames, out string steamMsg);
                    return steamMsg;
                }
                return "Steam mantida aberta (exceção configurada para este jogo).";
            }
            return string.Empty;
        }

        private async System.Threading.Tasks.Task OnBeforeGameResumedAsync(SuspendedSlot slot)
        {
            if (string.Equals(slot.StoreName, "Steam", StringComparison.OrdinalIgnoreCase) &&
                (_settings.CloseSteamWhenPaused || SteamClientController.WasClosedByQuickResume))
            {
                await SteamClientController.EnsureSteamRunningAsync();
            }
        }

        private void EmergencyResumeAll()
        {
            int count = _manager.EmergencyResumeAll();
            string msg = count > 0
                ? $"{count} jogo(s) descongelado(s) e restaurado(s)."
                : "Nenhum jogo estava pausado nos slots.";
            _trayIcon?.ShowBalloonTip(2500, "RestPlay", msg, ToolTipIcon.Info);
            if (_overlay.IsVisible)
                _overlay.RefreshAll(msg);
        }

        private async void OnRdpConnected()
        {
            if (!_settings.AutoPauseOnRdpConnect)
                return;

            var info = _manager.TrackForegroundWindow();
            if (info == null || _manager.ClassifyWindowConfidence(info) != GameConfidence.Confirmed)
                return;

            var result = await _manager.PauseWindowAsync(info.WindowHandle);
            if (result.Success && result.Slot != null)
            {
                string extra = OnGamePaused(result.Slot);
                _trayIcon?.ShowBalloonTip(
                    3500,
                    "Proteção RDP ativada",
                    string.IsNullOrWhiteSpace(extra)
                        ? $"Conexão RDP detectada: {result.Message}"
                        : $"Conexão RDP detectada: {result.Message} {extra}",
                    ToolTipIcon.Info);
            }
        }

        private void RestartAsAdmin()
        {
            try
            {
                string? exePath = Environment.ProcessPath;
                if (string.IsNullOrWhiteSpace(exePath))
                    return;

                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = exePath,
                    Arguments = "--show-overlay",
                    UseShellExecute = true,
                    Verb = "runas"
                };

                System.Diagnostics.Process.Start(psi);
                Shutdown();
            }
            catch
            {
                // Usuário cancelou o prompt de UAC.
            }
        }

        private async void ExitApplication()
        {
            if (_manager.Slots.Count > 0)
            {
                ShowOverlay();
                var choice = await _overlay.ShowCustomAlertAsync(
                    Loc.Pick("SAIR DO RESTPLAY", "EXIT RESTPLAY"),
                    Loc.Format("Há {0} jogo(s) pausado(s)", "{0} paused game(s) in slots", _manager.Slots.Count),
                    Loc.Pick(
                        "Deseja retomar e reexibir todos os jogos antes de sair?\nOu prefere mantê-los pausados para recuperar na próxima abertura do RestPlay?",
                        "Do you want to resume and show all paused games before exiting?\nOr keep them paused to recover next time RestPlay opens?"),
                    primaryText: Loc.Pick("Retomar e Sair", "Resume & Exit"),
                    cancelText: Loc.Pick("Cancelar", "Cancel"),
                    secondaryText: Loc.Pick("Manter pausados e Sair", "Keep paused & Exit"),
                    isWarning: true);

                if (choice == CustomAlertResult.Cancel)
                    return;
                if (choice == CustomAlertResult.Primary)
                    _manager.EmergencyResumeAll();
            }

            Shutdown();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            if (_overlay != null && !_overlay.IsPermanentlyClosed)
            {
                _overlay.AllowRealClose = true;
                _overlay.Close();
            }
            _playtimeTimer?.Stop();
            _playtime?.FlushAndStop();
            _foregroundTimer?.Stop();
            _inputGuard?.Dispose();
            _gamepad?.Dispose();
            _rdpSession?.Dispose();
            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
            }
            _generatedIcon?.Dispose();
            _showOverlayWaitHandle?.Unregister(null);
            _showOverlayEvent?.Dispose();
            _instanceMutex?.ReleaseMutex();
            _instanceMutex?.Dispose();
            base.OnExit(e);
        }
    }
}
