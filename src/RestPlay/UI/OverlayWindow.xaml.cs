using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RestPlay.Interop;
using RestPlay.Models;
using RestPlay.Services;

namespace RestPlay.UI
{
    public enum CustomAlertResult
    {
        Cancel,
        Secondary,
        Primary
    }

    public partial class OverlayWindow : Window
    {
        private readonly AppSettings _settings;
        private readonly QuickResumeManager _manager;
        private readonly StoreGameScanner _scanner;
        private readonly PlaytimeTrackerService _playtime;
        private readonly bool _hasDebugPrivilege;
        private List<InstalledGame> _allGames;
        private List<InstalledGame> _filteredGames = new List<InstalledGame>();
        private readonly List<Border> _libraryCardBorders = new List<Border>();
        private bool _initializingOptions = true;

        private enum DashboardZone
        {
            TopBar,
            Slots,
            LibraryToolbar,
            LibraryItems
        }

        private List<(string Key, string Label)> _storeTabs = new List<(string Key, string Label)>();
        private string _selectedTabKey = "Todos";
        private bool _focusInSlots = true;
        private DashboardZone _dashZone = DashboardZone.Slots;
        private int _topBarIndex;
        private int _toolbarIndex;
        private int _selectedSlotIndex;
        private int _selectedGameIndex;
        private readonly List<int> _renderedSlotNumbers = new List<int>();
        private readonly List<Border> _renderedSlotBorders = new List<Border>();
        private readonly Dictionary<FrameworkElement, (Brush? Brush, Thickness Thickness)> _savedBorders =
            new Dictionary<FrameworkElement, (Brush? Brush, Thickness Thickness)>();
        private readonly Stack<(DashboardZone Zone, int TopIdx, int SlotIdx, int ToolIdx, int GameIdx)> _focusReturnStack =
            new Stack<(DashboardZone, int, int, int, int)>();
        private FrameworkElement? _focusedModalControl;

        // Responsividade e dispositivo
        private bool _isCompactLayout;
        private double _effectiveWidth = 1920;
        private double _effectiveHeight = 1080;
        private string _activeControllerLabel = "Sem controle";
        private DevicePrompts _currentPrompts = DevicePromptHelper.GetPrompts(ControlProfileKind.Keyboard, false, true);

        // Drag-to-scroll (Modo Toque Moonlight)
        private bool _suppressTapFromDrag;

        // Estado dos modais
        private bool _isSettingsOpen;
        private bool _isHistoryOpen;
        private bool _isGameDetailsOpen;
        private bool _isAboutOpen;
        private bool _isSlotConfirmOpen;
        private SuspendedSlot? _pendingConfirmSlot;
        private bool _canSwapInSlotConfirm;
        private IntPtr _pendingSwapTargetHwnd;

        private bool _isCustomAlertOpen;
        private System.Threading.Tasks.TaskCompletionSource<CustomAlertResult>? _customAlertTcs;
        private int _customAlertFocusedIndex = 2;

        // Estado do Teclado Virtual (Controle / Toque / Moonlight)
        private bool _isVirtualKeyboardOpen;
        private TextBox? _vkTargetTextBox;
        private string _vkOriginalText = string.Empty;
        private int _vkCaretIndex;
        private bool _vkIsNumeric;
        private bool _vkIsShift;
        private bool _vkIsSymbols;
        private int _vkRow;
        private int _vkCol;
        private readonly List<List<(VirtualKeyDef Def, Button Btn)>> _vkButtonGrid = new List<List<(VirtualKeyDef, Button)>>();
        private InputModality _lastInputModality = InputModality.MouseOrKeyboard;
        private Point? _lastMouseMovePos;
        private long _lastContinuousMouseTrackTick;
        private bool _isExecutingGamepadAction;

        public bool AllowRealClose { get; set; }
        public bool IsPermanentlyClosed { get; private set; }

        private InstalledGame? _selectedDetailGame;
        private string? _editingDetailSessionId;
        private bool _populatingDetailOptions;

        private List<PlaySessionRecord> _historySessions = new List<PlaySessionRecord>();
        private readonly List<Border> _historyRowBorders = new List<Border>();
        private int _selectedHistoryIndex;
        private string? _editingSessionId;
        private bool _populatingHistoryFilter;

        // Background tasks (capas Web & atualizações)
        private CancellationTokenSource? _webCoverCts;
        private UpdateCheckResult? _latestUpdateResult;

        // Estado do balão flutuante de ajuda (Popover)
        private FrameworkElement? _popoverAnchor;
        private bool _isPopoverPinned;

        // Diagnósticos & proteção contra eco Steam Input
        private Func<string>? _controllerDumpProvider;
        private long _overlayOpenedTick;

        public void SetControllerDumpProvider(Func<string> provider) => _controllerDumpProvider = provider;

        public void UpdateLiveControllerTrace(string trace)
        {
            if (ControllerLiveTraceText != null)
                ControllerLiveTraceText.Text = string.IsNullOrWhiteSpace(trace) ? "—" : trace;
        }

        public event Action? OverlayHidden;
        public event Action<List<InstalledGame>>? LibraryReloaded;
        public event Action<bool>? SwapButtonsChanged;
        public event Action? ElevateRequested;
        public event Action? BeforeHibernate;
        public event Func<SuspendedSlot, string>? GamePausedHook;
        public event Func<SuspendedSlot, System.Threading.Tasks.Task>? BeforeGameResumedHook;
        public event Func<string>? RestoreKeyboardRequested;

        public OverlayWindow(
            AppSettings settings,
            QuickResumeManager manager,
            StoreGameScanner scanner,
            PlaytimeTrackerService playtime,
            List<InstalledGame> initialGames,
            bool hasDebugPrivilege)
        {
            InitializeComponent();
            _settings = settings;
            _manager = manager;
            _scanner = scanner;
            _playtime = playtime;
            _allGames = initialGames;
            _hasDebugPrivilege = hasDebugPrivilege;

            VersionBadgeButton.Content = UpdateService.GetCurrentVersionDisplay();
            AboutVersionText.Text = UpdateService.GetCurrentVersionDisplay();
            AboutDataPathText.Text = AppPaths.DataDirectory;

            HideUtilitiesCheck.IsChecked = _settings.HideSteamUtilities;
            SwapButtonsCheck.IsChecked = _settings.SwapConfirmCancelButtons;
            CloseSteamCheck.IsChecked = _settings.CloseSteamWhenPaused;
            AutoRestoreKeyboardCheck.IsChecked = _settings.AutoRestoreKeyboardLayout;
            AutoPauseRdpCheck.IsChecked = _settings.AutoPauseOnRdpConnect;
            FetchCoversWebCheck.IsChecked = _settings.FetchCoversFromWeb;
            CheckUpdatesStartupCheck.IsChecked = _settings.CheckUpdatesOnStartup;
            SendCrashReportsCheck.IsChecked = _settings.SendCrashReports;
            SentryDsnBox.Text = _settings.SentryDsn ?? string.Empty;
            SteamGridDbKeyBox.Text = _settings.SteamGridDbApiKey ?? string.Empty;
            UpdateSortButtonText();
            UpdateViewModeButtonText();
            _initializingOptions = false;

            AttachDragScroll(LibraryScrollViewer, Orientation.Vertical);
            AttachDragScroll(StoreTabsScrollViewer, Orientation.Horizontal);
            AttachDragScroll(SlotsCarouselScrollViewer, Orientation.Horizontal);
            AttachDragScroll(HistoryScrollViewer, Orientation.Vertical);
            AttachDragScroll(GameDetailsScrollViewer, Orientation.Vertical);
            AttachDragScroll(SettingsScrollViewer, Orientation.Vertical);
            AttachDragScroll(AboutScrollViewer, Orientation.Vertical);

            MainRootGrid.PreviewMouseDown += (_, e) =>
            {
                if (_isPopoverPinned && !IsInsideInfoButton(e.OriginalSource as DependencyObject))
                {
                    HideHelpPopover();
                }
            };
            SettingsScrollViewer.ScrollChanged += (_, __) => HideHelpPopover();

            PreviewMouseMove += OnWindowPreviewMouseMoveForModality;
            PreviewTouchDown += (_, __) => _lastInputModality = InputModality.Touch;
            PreviewStylusDown += (_, __) => _lastInputModality = InputModality.Touch;
            PreviewKeyDown += OnWindowPreviewKeyDownForVirtualKeyboard;
            AddHandler(UIElement.PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler(OnWindowPreviewMouseDownForTextBox), handledEventsToo: true);

            _manager.SlotsChanged += () => Dispatcher.BeginInvoke(() => RefreshAll());
            _playtime.PlaytimeChanged += () => Dispatcher.BeginInvoke(() =>
            {
                _playtime.ApplyStatsToGames(_allGames);
                if (IsVisible && _isGameDetailsOpen && _selectedDetailGame != null)
                {
                    RenderGameDetailsContent();
                }
                else if (IsVisible && _isHistoryOpen)
                {
                    RenderHistoryList();
                }
                else if (IsVisible && !_isSettingsOpen && !_isAboutOpen)
                {
                    RenderSlots();
                    RenderStoreTabs();
                    ApplyLibraryFilter();
                    UpdateLiveActiveGameHeader();
                }
            });

            if (_hasDebugPrivilege)
            {
                PrivilegeBadgeText.Text = "Admin OK";
                PrivilegeBadgeText.Foreground = new SolidColorBrush(Color.FromRgb(52, 211, 153));
                PrivilegeBadgeButton.IsHitTestVisible = false;
                SettingsElevateButton.Visibility = Visibility.Collapsed;
            }
            else
            {
                PrivilegeBadgeText.Text = "Padrão • Elevar";
                PrivilegeBadgeText.Foreground = new SolidColorBrush(Color.FromRgb(251, 191, 36));
                PrivilegeBadgeButton.IsHitTestVisible = true;
                SettingsElevateButton.Visibility = Visibility.Visible;
            }

            UpdatePrompts();
            ApplyLocalization();
            StartBackgroundWebCoverFetch();
            if (_settings.CheckUpdatesOnStartup)
            {
                _ = CheckForUpdatesSilentlyAsync();
            }
        }

        private void ApplyLocalization()
        {
            Title = "RestPlay";
            SlotsTitleText.Text = Loc.Pick("SLOTS DE DESCANSO", "REST SLOTS");
            HistoryButton.Content = Loc.Pick("Histórico", "History");
            SettingsButton.Content = Loc.Pick("⚙ Opções", "⚙ Settings");
            AboutButton.Content = Loc.Pick("ⓘ Sobre", "ⓘ About");
            HibernateButton.Content = Loc.Pick("Hibernar", "Hibernate");

            SettingsHeaderTitleText.Text = Loc.Pick("OPÇÕES E SISTEMA", "SETTINGS & SYSTEM");
            SettingsHeaderSubText.Text = Loc.Pick(
                "Configure o idioma, perfil de botões, preferências, pastas e ações do sistema.",
                "Configure language, button profile, preferences, folders and system actions.");
            SettingsLanguageHeaderText.Text = Loc.Pick("IDIOMA / LANGUAGE", "LANGUAGE / IDIOMA");
            SettingsProfileHeaderText.Text = Loc.Pick("PERFIL DE CONTROLE / BOTÕES", "CONTROLLER / BUTTON PROFILE");
            SettingsSlotsLimitHeaderText.Text = Loc.Pick("QUANTIDADE DE SLOTS DE DESCANSO", "REST SLOTS LIMIT");

            HideUtilitiesCheck.Content = Loc.Pick("Ocultar utilitários VR/Tools", "Hide VR/Tools utilities");
            SwapButtonsCheck.Content = Loc.Pick("Inverter A↔B (confirmar no A direito)", "Swap A↔B (confirm on right A)");
            CloseSteamCheck.Content = Loc.Pick("Fechar Steam ao pausar (parar horas)", "Close Steam when paused (stop playtime)");
            AutoRestoreKeyboardCheck.Content = Loc.Pick("Proteger acentos e destravar mouse", "Protect keyboard layout & unlock cursor");
            AutoPauseRdpCheck.Content = Loc.Pick("Pausar jogo ao conectar via RDP", "Pause game on RDP connect");
            FetchCoversWebCheck.Content = Loc.Pick("Buscar capas na Web automaticamente", "Fetch cover art from Web automatically");
            CheckUpdatesStartupCheck.Content = Loc.Pick("Verificar atualizações ao iniciar", "Check for updates on startup");

            SettingsDiagHeaderText.Text = Loc.Pick("CONTROLE & DIAGNÓSTICOS", "CONTROLLER & DIAGNOSTICS");
            SendCrashReportsCheck.Content = Loc.Pick("Enviar relatórios de erro automaticamente (Sentry)", "Send crash reports automatically (Sentry)");
            SentryDsnLabelText.Text = Loc.Pick("Sentry DSN customizado (opcional — padrão ativo):", "Custom Sentry DSN (optional — default active):");
            DiagNoteLabelText.Text = Loc.Pick("Nota (opcional):", "Note (optional):");
            SendSentryButton.Content = Loc.Pick("Enviar ao Sentry", "Send to Sentry");
            ExportDiagZipButton.Content = Loc.Pick("Salvar diagnóstico (.zip)", "Save diagnostic (.zip)");
            OpenLogsFolderButton.Content = Loc.Pick("Abrir pasta de logs", "Open logs folder");

            AboutDescriptionText.Text = Loc.Pick(
                "Utilitário leve e gratuito para Windows inspirado no modo descanso dos consoles (PS5 / Switch), criado para pausar jogos longos offline sem save livre e liberar recursos da máquina para multitarefa — com suporte a Sunshine/Moonlight e RDP.",
                "Lightweight, free open-source Windows utility inspired by console rest mode (PS5 / Switch). Freeze long offline games without free saves and free up CPU/GPU/RAM for multitasking — with Sunshine/Moonlight and RDP support.");

            AboutSupportHeaderText.Text = Loc.Pick(
                "APOIE O PROJETO • GRATUITO & OPEN SOURCE",
                "SUPPORT THE PROJECT • FREE & OPEN SOURCE");
            AboutSupportBodyText.Text = Loc.Pick(
                "Curtiu o RestPlay? Deixar uma ⭐ estrela no GitHub ajuda outros jogadores a encontrarem o projeto — e se quiser dar uma força nos custos de desenvolvimento, você pode me pagar um café.",
                "Enjoying RestPlay? Leaving a ⭐ star on GitHub helps other gamers discover it — and if you'd like to help cover development costs, you can buy me a coffee.");
            StarGitHubButton.Content = Loc.Pick("⭐ Deixar Estrela no GitHub", "⭐ Star on GitHub");
            BuyCoffeeButton.Content = Loc.Pick("☕ Buy Me a Coffee", "☕ Buy Me a Coffee");
            SearchPlaceholderText.Text = Loc.Pick("Buscar jogo...", "Search game...");

            UpdateSortButtonText();
            UpdateViewModeButtonText();
            UpdatePrompts();

            if (_isSettingsOpen)
            {
                RenderLanguageButtons();
                RenderProfileButtons();
                RenderSlotsLimitButtons();
            }
            if (_isAboutOpen)
            {
                UpdateAboutModalState();
            }
        }

        private void RenderLanguageButtons()
        {
            LanguageButtonsPanel.Children.Clear();
            var options = new (string Value, string Label)[]
            {
                ("Auto", "Auto"),
                ("pt-BR", "Português (BR)"),
                ("en-US", "English")
            };

            foreach (var (val, label) in options)
            {
                bool active = string.Equals(_settings.Language, val, StringComparison.OrdinalIgnoreCase);
                string captured = val;
                var btn = new Button
                {
                    Content = label,
                    Style = (Style)FindResource(active ? "PrimaryButtonStyle" : "ActionButtonStyle"),
                    Margin = new Thickness(0, 0, 8, 6),
                    Padding = new Thickness(14, 7, 14, 7)
                };
                btn.Click += (_, __) =>
                {
                    _settings.Language = captured;
                    _settings.Save();
                    Loc.SetLanguage(captured);
                    ApplyLocalization();
                    RefreshAll();
                };
                LanguageButtonsPanel.Children.Add(btn);
            }
        }

        private void StartBackgroundWebCoverFetch()
        {
            if (!_settings.FetchCoversFromWeb)
                return;

            _webCoverCts?.Cancel();
            _webCoverCts = new CancellationTokenSource();
            var ct = _webCoverCts.Token;
            var snapshot = _allGames.ToList();

            _ = System.Threading.Tasks.Task.Run(async () =>
            {
                await WebCoverService.FetchMissingCoversAsync(snapshot, _settings, updatedGame =>
                {
                    Dispatcher.BeginInvoke(() =>
                    {
                        if (!IsVisible)
                            return;

                        if (_isGameDetailsOpen &&
                            _selectedDetailGame != null &&
                            string.Equals(_selectedDetailGame.Id, updatedGame.Id, StringComparison.OrdinalIgnoreCase))
                        {
                            RenderGameDetailsContent();
                        }
                        else if (!_isSettingsOpen && !_isHistoryOpen && !_isAboutOpen && !_isGameDetailsOpen)
                        {
                            RenderLibraryCards();
                        }
                    });
                }, ct);
            }, ct);
        }

        private async System.Threading.Tasks.Task CheckForUpdatesSilentlyAsync()
        {
            var result = await UpdateService.CheckForLatestReleaseAsync();
            _latestUpdateResult = result;
            await Dispatcher.BeginInvoke(() =>
            {
                if (result.IsUpdateAvailable)
                {
                    VersionBadgeButton.Content = $"⬆ {result.LatestVersion}";
                    VersionBadgeButton.Foreground = new SolidColorBrush(Color.FromRgb(52, 211, 153));
                    VersionBadgeButton.BorderBrush = new SolidColorBrush(Color.FromRgb(52, 211, 153));
                    StatusText.Text = result.Message;
                }
                if (_isAboutOpen)
                {
                    UpdateAboutModalState();
                }
            });
        }

        private void AttachDragScroll(ScrollViewer sv, Orientation orientation)
        {
            bool isDown = false;
            bool isDragging = false;
            Point startPoint = default;
            double startOffset = 0;

            sv.PreviewMouseLeftButtonDown += (s, e) =>
            {
                if (e.OriginalSource is TextBox || e.OriginalSource is ComboBox ||
                    IsInsideScrollBar(e.OriginalSource as DependencyObject))
                    return;

                isDown = true;
                isDragging = false;
                _suppressTapFromDrag = false;
                startPoint = e.GetPosition(sv);
                startOffset = orientation == Orientation.Vertical ? sv.VerticalOffset : sv.HorizontalOffset;
            };

            sv.PreviewMouseMove += (s, e) =>
            {
                if (!isDown || e.LeftButton != MouseButtonState.Pressed)
                {
                    isDown = false;
                    return;
                }

                Point current = e.GetPosition(sv);
                double delta = orientation == Orientation.Vertical
                    ? current.Y - startPoint.Y
                    : current.X - startPoint.X;

                if (!isDragging && Math.Abs(delta) > 10)
                {
                    isDragging = true;
                    _suppressTapFromDrag = true;
                    sv.CaptureMouse();
                }

                if (isDragging)
                {
                    if (orientation == Orientation.Vertical)
                        sv.ScrollToVerticalOffset(Math.Max(0, startOffset - delta));
                    else
                        sv.ScrollToHorizontalOffset(Math.Max(0, startOffset - delta));
                }
            };

            sv.PreviewMouseLeftButtonUp += (s, e) =>
            {
                if (isDragging)
                {
                    sv.ReleaseMouseCapture();
                    e.Handled = true;
                    Dispatcher.BeginInvoke(() => _suppressTapFromDrag = false);
                }
                isDown = false;
                isDragging = false;
            };

            sv.LostMouseCapture += (_, __) =>
            {
                isDown = false;
                isDragging = false;
            };
        }

        private static bool IsInsideScrollBar(DependencyObject? source)
        {
            DependencyObject? current = source;
            while (current != null)
            {
                if (current is System.Windows.Controls.Primitives.ScrollBar)
                    return true;
                current = VisualTreeHelper.GetParent(current);
            }
            return false;
        }

        private void OnWindowSizeChanged(object sender, SizeChangedEventArgs e)
        {
            ApplyResponsiveLayout();
            if (IsVisible)
            {
                UpdatePrompts();
                RenderSlots();
                RenderLibraryCards();
            }
        }

        private void ApplyResponsiveLayout()
        {
            if (ActualWidth <= 0 || ActualHeight <= 0)
                return;

            double scale = ActualHeight > 1200 ? Math.Clamp(ActualHeight / 1080.0, 1.0, 2.15) : 1.0;
            RootScaleTransform.ScaleX = scale;
            RootScaleTransform.ScaleY = scale;

            _effectiveWidth = ActualWidth / scale;
            _effectiveHeight = ActualHeight / scale;
            _isCompactLayout = _effectiveWidth < 1480 || _effectiveHeight < 840;

            MainRootGrid.Margin = _isCompactLayout
                ? new Thickness(16, 10, 16, 10)
                : new Thickness(32, 20, 32, 18);

            var modalNegMargin = _isCompactLayout
                ? new Thickness(-16, -10, -16, -10)
                : new Thickness(-32, -20, -32, -18);
            SettingsModal.Margin = modalNegMargin;
            SessionHistoryModal.Margin = modalNegMargin;
            GameDetailsModal.Margin = modalNegMargin;
            AboutModal.Margin = modalNegMargin;
            SlotConfirmModal.Margin = modalNegMargin;
            VirtualKeyboardModal.Margin = modalNegMargin;
            VirtualKeyboardCardBorder.Width = _vkIsNumeric
                ? (_isCompactLayout ? 340 : 380)
                : Math.Min(_effectiveWidth - (_isCompactLayout ? 24 : 64), 960);

            double maxModalHeight = Math.Max(480, _effectiveHeight - (_isCompactLayout ? 28 : 64));
            SettingsCardBorder.MaxHeight = maxModalHeight;
            GameDetailsCardBorder.MaxHeight = maxModalHeight;
            AboutCardBorder.MaxHeight = maxModalHeight;
            HistoryCardBorder.MaxHeight = maxModalHeight;

            AppTitleText.FontSize = _isCompactLayout ? 20 : 26;
            SearchBox.Width = _isCompactLayout ? 140 : 200;
            SlotsGrid.Margin = _isCompactLayout
                ? new Thickness(0, 0, 0, 10)
                : new Thickness(0, 0, 0, 14);
            AboutButton.Visibility = _isCompactLayout ? Visibility.Collapsed : Visibility.Visible;
        }

        private void UpdatePrompts()
        {
            bool isAuto = string.IsNullOrWhiteSpace(_settings.ControlProfile) ||
                          string.Equals(_settings.ControlProfile, "Auto", StringComparison.OrdinalIgnoreCase);

            ControlProfileKind effective = DevicePromptHelper.ResolveEffectiveProfile(
                _settings.ControlProfile,
                _activeControllerLabel,
                _effectiveWidth,
                _effectiveHeight);

            _currentPrompts = DevicePromptHelper.GetPrompts(effective, _settings.SwapConfirmCancelButtons, isAuto);

            bool isKeyboard = _currentPrompts.Kind == ControlProfileKind.Keyboard;
            ProfileCycleButton.Content = _currentPrompts.ProfileBadge;
            PauseActiveButton.Content = isKeyboard ? "Pausar (Ctrl+Shift+P)" : $"{_currentPrompts.Pause} Pausar";
            CloseOverlayButton.Content = $"{_currentPrompts.Cancel} Fechar";
            ShoulderHintText.Text = isKeyboard ? "Lojas:" : _currentPrompts.Shoulders;
            var vm = NativeMethods.GetVirtualMemoryHeadroom();
            string commitPart = vm.EffectiveAvailCommitBytes > 0
                ? $"  •  {(vm.IsAutoExpandPageFile
                    ? Loc.Format("Mem. virtual disp.: {0:0.0} GB (auto)", "Virtual mem headroom: {0:0.0} GB (auto)", vm.EffectiveAvailCommitBytes / (1024.0 * 1024.0 * 1024.0))
                    : Loc.Format("Commit livre: {0:0.0} GB", "Free commit: {0:0.0} GB", vm.EffectiveAvailCommitBytes / (1024.0 * 1024.0 * 1024.0)))}"
                : string.Empty;
            string slotsModeSuffix = _settings.IsUnlimitedSlots ? " (∞)" : string.Empty;
            SlotsTitleText.Text = $"{Loc.Pick("SLOTS DE DESCANSO", "REST SLOTS")}{slotsModeSuffix}{commitPart}";

            SlotsHintText.Text = isKeyboard
                ? (_isCompactLayout
                    ? "[Enter] Retomar  •  Encerrar"
                    : "RAM despejada no SSD  •  [Enter] Retomar  •  Clique p/ Encerrar")
                : (_isCompactLayout
                    ? $"{_currentPrompts.Confirm} Retomar  •  {_currentPrompts.Kill} Encerrar"
                    : $"RAM despejada no SSD  •  {_currentPrompts.Confirm} Retomar  •  {_currentPrompts.Kill} Encerrar");
            FooterHintsText.Text = _currentPrompts.FooterSummary;
            CloseSettingsButton.Content = $"{_currentPrompts.Cancel} Voltar";
            CloseHistoryButton.Content = $"{_currentPrompts.Cancel} Voltar";
            CloseGameDetailsButton.Content = $"{_currentPrompts.Cancel} Voltar";
            CloseAboutButton.Content = $"{_currentPrompts.Cancel} Voltar";
            HistoryFooterHintText.Text = isKeyboard
                ? "↑/↓ Selecionar   •   Excluir   •   [Esc] Voltar"
                : $"↑/↓ Selecionar   •   {_currentPrompts.Kill} Excluir   •   {_currentPrompts.Cancel} Voltar";

            SettingsShortcutGuideText.Text = isKeyboard
                ? "• Abrir / Fechar Menu Dash: Ctrl+Shift+Q ou Ctrl+F9\n" +
                  "• Fast Pause (pausar direto dentro do jogo): Ctrl+Shift+P ou Ctrl+F10\n" +
                  "• Emergência (retomar todos os slots): Ctrl+Alt+Shift+R\n" +
                  "• No Menu: Setas navegam  •  [Enter] Detalhes/Retomar  •  [Esc] Voltar/Fechar"
                : $"• Abrir / Fechar Menu Dash: {_currentPrompts.OpenDashCombo} (ou Ctrl+Shift+Q / Ctrl+F9)\n" +
                  $"• Fast Pause (pausar direto dentro do jogo): {_currentPrompts.FastPauseCombo} (ou Ctrl+Shift+P / Ctrl+F10)\n" +
                  $"• Fast Resume (retomar último slot pausado): {_currentPrompts.FastResumeCombo}\n" +
                  $"• No Menu: {_currentPrompts.Confirm} Detalhes/Retomar  •  {_currentPrompts.Cancel} Voltar  •  {_currentPrompts.Pause} Pausar  •  {_currentPrompts.Kill} Encerrar  •  {_currentPrompts.Shoulders} Lojas";

            if (_isSettingsOpen)
                RenderProfileButtons();
        }

        public void SetControllerStatus(string label)
        {
            _activeControllerLabel = string.IsNullOrWhiteSpace(label) ? "Sem controle" : label;
            if (string.Equals(_activeControllerLabel, "Sem controle", StringComparison.OrdinalIgnoreCase))
            {
                ControllerBadgeText.Text = "Sem controle";
                ControllerBadgeText.Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184));
            }
            else
            {
                ControllerBadgeText.Text = _activeControllerLabel;
                ControllerBadgeText.Foreground = new SolidColorBrush(Color.FromRgb(52, 211, 153));
            }

            UpdatePrompts();
            if (IsVisible)
                RenderSlots();
        }

        public void PrepareAndShow()
        {
            _overlayOpenedTick = Environment.TickCount64;
            RefreshSessionStatus();
            ApplyResponsiveLayout();
            UpdatePrompts();
            RefreshAll();
            if (_manager.Slots.Count == 0 && _filteredGames.Count > 0)
            {
                _focusInSlots = false;
                _selectedGameIndex = 0;
                RenderSlots();
                RenderLibraryCards();
            }
            Show();
            Activate();
            Focus();
            Keyboard.ClearFocus();
            ApplyResponsiveLayout();
            UpdatePrompts();
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
                NativeMethods.ForceForegroundWindow(hwnd, _manager.IsProcessPaused);
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            if (!AllowRealClose)
            {
                e.Cancel = true;
                ForceCloseOverlay();
                return;
            }
            base.OnClosing(e);
        }

        protected override void OnClosed(EventArgs e)
        {
            IsPermanentlyClosed = true;
            base.OnClosed(e);
        }

        public void HideOverlay()
        {
            if ((Environment.TickCount64 - _overlayOpenedTick) < 200)
                return;

            if (_isVirtualKeyboardOpen)
            {
                CloseVirtualKeyboard(restoreOriginal: false);
                return;
            }

            if (_isCustomAlertOpen)
            {
                ResolveCustomAlert(CustomAlertResult.Cancel);
                return;
            }

            if (_isSlotConfirmOpen)
            {
                CloseSlotConfirmModal();
                return;
            }
            if (_isAboutOpen)
            {
                CloseAboutModal();
                return;
            }
            if (_isGameDetailsOpen)
            {
                CloseGameDetailsModal();
                return;
            }
            if (_isSettingsOpen)
            {
                CloseSettingsModal();
                return;
            }
            if (_isHistoryOpen)
            {
                CloseHistoryModal();
                return;
            }
            ForceCloseOverlay();
        }

        public void ForceCloseOverlay()
        {
            CloseVirtualKeyboard(restoreOriginal: false);
            HideHelpPopover();
            _isSettingsOpen = false;
            _isHistoryOpen = false;
            _isGameDetailsOpen = false;
            _isAboutOpen = false;
            _isSlotConfirmOpen = false;
            _pendingConfirmSlot = null;
            _selectedDetailGame = null;
            SettingsModal.Visibility = Visibility.Collapsed;
            SessionHistoryModal.Visibility = Visibility.Collapsed;
            GameDetailsModal.Visibility = Visibility.Collapsed;
            AboutModal.Visibility = Visibility.Collapsed;
            SlotConfirmModal.Visibility = Visibility.Collapsed;
            Hide();
            OverlayHidden?.Invoke();
        }

        public void RefreshSessionStatus()
        {
            SessionBadgeText.Text = RdpSessionService.GetCurrentSessionLabel();
        }

        public void UpdateLiveActiveGameHeader()
        {
            var active = _manager.LastActiveGameWindow;
            var confidence = _manager.ClassifyWindowConfidence(active);
            if (active != null && confidence == GameConfidence.Confirmed)
            {
                var (sessionSec, totalSec) = _playtime.GetCurrentLiveSessionInfo(active.ProcessId);
                if (sessionSec > 0)
                {
                    ActiveGameText.Text =
                        $"Em execução: {active.WindowTitle}  ({active.StoreName} • Sessão: {PlaySessionRecord.FormatDuration(sessionSec)} • Total: {PlaySessionRecord.FormatDuration(totalSec)})";
                }
                else
                {
                    ActiveGameText.Text = $"Em execução: {active.WindowTitle}  ({active.StoreName} • PID {active.ProcessId})";
                }
                ActiveGameText.Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184));
                PauseActiveButton.IsEnabled = true;
                PinActiveButton.IsEnabled = !string.IsNullOrWhiteSpace(active.ExecutablePath);
            }
            else if (active != null && confidence == GameConfidence.Unconfirmed)
            {
                ActiveGameText.Text = Loc.Format(
                    "Janela fora da biblioteca: {0} ({1}.exe • pede confirmação p/ pausar)",
                    "Window outside library: {0} ({1}.exe • asks confirmation to pause)",
                    active.WindowTitle,
                    active.ProcessName);
                ActiveGameText.Foreground = new SolidColorBrush(Color.FromRgb(251, 191, 36));
                PauseActiveButton.IsEnabled = true;
                PinActiveButton.IsEnabled = !string.IsNullOrWhiteSpace(active.ExecutablePath);
            }
            else
            {
                ActiveGameText.Text = Loc.Pick("Nenhum jogo em execução detectado no momento", "No running game detected right now");
                ActiveGameText.Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184));
                PauseActiveButton.IsEnabled = false;
                PinActiveButton.IsEnabled = false;
            }
        }

        public void RefreshAll(string? statusMessage = null)
        {
            _playtime.ApplyStatsToGames(_allGames);
            UpdateLiveActiveGameHeader();
            UpdatePrompts();

            RenderSlots();
            RenderStoreTabs();
            ApplyLibraryFilter();

            if (!string.IsNullOrWhiteSpace(statusMessage))
                StatusText.Text = statusMessage;
        }

        private void RenderSlots()
        {
            SlotsGrid.Children.Clear();
            SlotsCarouselPanel.Children.Clear();
            _renderedSlotNumbers.Clear();
            _renderedSlotBorders.Clear();

            int nextFreeSlotNum = 1;
            while (_manager.Slots.Any(s => s.SlotNumber == nextFreeSlotNum))
                nextFreeSlotNum++;

            if (_settings.IsUnlimitedSlots)
            {
                foreach (var s in _manager.Slots.OrderBy(s => s.SlotNumber))
                    _renderedSlotNumbers.Add(s.SlotNumber);
                _renderedSlotNumbers.Add(nextFreeSlotNum);
            }
            else
            {
                int limit = Math.Max(1, _settings.MaxSlots);
                var set = new SortedSet<int>(Enumerable.Range(1, limit));
                foreach (var s in _manager.Slots)
                    set.Add(s.SlotNumber);
                _renderedSlotNumbers.AddRange(set);
            }

            if (_selectedSlotIndex >= _renderedSlotNumbers.Count)
                _selectedSlotIndex = Math.Max(0, _renderedSlotNumbers.Count - 1);

            bool useCarousel = _renderedSlotNumbers.Count > 3;
            bool compactUnlimitedEmpty = _settings.IsUnlimitedSlots && _manager.Slots.Count == 0;
            bool allEmpty = _manager.Slots.Count == 0;
            bool compactEmptySlots = (_isCompactLayout && allEmpty) || compactUnlimitedEmpty;
            double thumbHeight = _isCompactLayout ? 82 : 108;
            double emptyHeight = compactUnlimitedEmpty ? 46 : (compactEmptySlots ? 66 : (_isCompactLayout ? 104 : 112));

            if (useCarousel)
            {
                SlotsGrid.Visibility = Visibility.Collapsed;
                SlotsCarouselScrollViewer.Visibility = Visibility.Visible;
            }
            else
            {
                SlotsCarouselScrollViewer.Visibility = Visibility.Collapsed;
                SlotsGrid.Visibility = Visibility.Visible;
                SlotsGrid.Columns = Math.Max(1, _renderedSlotNumbers.Count);
            }

            for (int i = 0; i < _renderedSlotNumbers.Count; i++)
            {
                int slotNumber = _renderedSlotNumbers[i];
                var slot = _manager.Slots.FirstOrDefault(s => s.SlotNumber == slotNumber);
                bool isFocused = _focusInSlots && _selectedSlotIndex == i;
                bool isDynamicNewSlot = _settings.IsUnlimitedSlots && slot == null;

                var cardBorder = new Border
                {
                    Width = useCarousel ? (_isCompactLayout ? 256 : 316) : double.NaN,
                    Margin = useCarousel
                        ? new Thickness(0, 0, i == _renderedSlotNumbers.Count - 1 ? 0 : 10, 0)
                        : new Thickness(i == 0 ? 0 : 6, 0, i == _renderedSlotNumbers.Count - 1 ? 0 : 6, 0),
                    CornerRadius = new CornerRadius(10),
                    Background = new SolidColorBrush(Color.FromRgb(22, 27, 34)),
                    BorderThickness = new Thickness(isFocused ? 3 : 1.5),
                    BorderBrush = isFocused
                        ? new SolidColorBrush(Color.FromRgb(56, 189, 248))
                        : new SolidColorBrush(Color.FromRgb(48, 54, 61)),
                    Padding = compactUnlimitedEmpty ? new Thickness(12, 8, 12, 8) : (_isCompactLayout ? new Thickness(10, 8, 10, 8) : new Thickness(12)),
                    MinHeight = compactUnlimitedEmpty ? 64 : (compactEmptySlots ? 92 : (_isCompactLayout ? 148 : 188)),
                    Cursor = (slot != null || _manager.LastActiveGameWindow != null) ? Cursors.Hand : Cursors.Arrow
                };

                int capturedIndex = i;
                int capturedSlotNum = slotNumber;
                cardBorder.MouseLeftButtonUp += async (_, __) =>
                {
                    if (_suppressTapFromDrag)
                        return;
                    _focusInSlots = true;
                    _selectedSlotIndex = capturedIndex;
                    if (slot != null)
                        OpenSlotConfirmModal(slot);
                    else
                        await PauseActiveAsync(capturedSlotNum);
                };

                var content = new StackPanel();
                var headerDock = new DockPanel { Margin = new Thickness(0, 0, 0, compactEmptySlots ? 4 : 6) };
                headerDock.Children.Add(new TextBlock
                {
                    Text = isDynamicNewSlot
                        ? Loc.Pick($"+ NOVO SLOT ({slotNumber})", $"+ NEW SLOT ({slotNumber})")
                        : $"SLOT {slotNumber}",
                    FontSize = 11.5,
                    FontWeight = FontWeights.Bold,
                    Foreground = slot != null
                        ? new SolidColorBrush(Color.FromRgb(56, 189, 248))
                        : new SolidColorBrush(Color.FromRgb(100, 116, 139))
                });
                if (slot != null)
                {
                    var badge = new TextBlock
                    {
                        Text = slot.StoreName.ToUpperInvariant(),
                        FontSize = 10.5,
                        FontWeight = FontWeights.Bold,
                        Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                        HorizontalAlignment = HorizontalAlignment.Right
                    };
                    DockPanel.SetDock(badge, Dock.Right);
                    headerDock.Children.Add(badge);
                }
                content.Children.Add(headerDock);

                if (slot == null)
                {
                    string emptyLabel = compactUnlimitedEmpty
                        ? Loc.Pick("Novo slot livre", "New slot available")
                        : (_manager.GetConfirmedActiveGame() != null
                            ? Loc.Pick("Toque p/ pausar jogo atual", "Click to pause active game")
                            : Loc.Pick("Disponível", "Available"));

                    var emptyStack = new StackPanel
                    {
                        VerticalAlignment = VerticalAlignment.Center,
                        HorizontalAlignment = HorizontalAlignment.Center
                    };
                    emptyStack.Children.Add(new TextBlock
                    {
                        Text = emptyLabel,
                        TextAlignment = TextAlignment.Center,
                        Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                        FontSize = _isCompactLayout ? 11.5 : 12.5,
                        FontWeight = FontWeights.SemiBold,
                        HorizontalAlignment = HorizontalAlignment.Center
                    });
                    emptyStack.Children.Add(new Border
                    {
                        Margin = new Thickness(0, 6, 0, 0),
                        Padding = new Thickness(8, 2, 8, 2),
                        CornerRadius = new CornerRadius(5),
                        Background = new SolidColorBrush(Color.FromRgb(30, 41, 59)),
                        BorderBrush = new SolidColorBrush(Color.FromRgb(51, 65, 85)),
                        BorderThickness = new Thickness(1),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Child = new TextBlock
                        {
                            Text = _currentPrompts.FastPauseCombo,
                            FontSize = 10.5,
                            FontWeight = FontWeights.Bold,
                            Foreground = new SolidColorBrush(Color.FromRgb(56, 189, 248))
                        }
                    });

                    content.Children.Add(new Border
                    {
                        Height = emptyHeight,
                        CornerRadius = new CornerRadius(8),
                        Background = new SolidColorBrush(Color.FromRgb(15, 20, 27)),
                        BorderBrush = new SolidColorBrush(Color.FromRgb(38, 46, 58)),
                        BorderThickness = new Thickness(1),
                        Child = emptyStack
                    });
                }
                else
                {
                    var thumbBox = new Border
                    {
                        Height = thumbHeight,
                        CornerRadius = new CornerRadius(8),
                        Background = new SolidColorBrush(Color.FromRgb(15, 20, 27)),
                        ClipToBounds = true,
                        Margin = new Thickness(0, 0, 0, 6)
                    };

                    var bmp = LoadImageCached(slot.ThumbnailPath, 480);
                    if (bmp != null)
                    {
                        thumbBox.Child = new Image { Source = bmp, Stretch = Stretch.UniformToFill };
                    }
                    else
                    {
                        thumbBox.Child = new TextBlock
                        {
                            Text = slot.DisplayTitle,
                            TextWrapping = TextWrapping.Wrap,
                            TextAlignment = TextAlignment.Center,
                            Foreground = new SolidColorBrush(Color.FromRgb(203, 213, 225)),
                            VerticalAlignment = VerticalAlignment.Center,
                            HorizontalAlignment = HorizontalAlignment.Center,
                            Margin = new Thickness(10)
                        };
                    }
                    content.Children.Add(thumbBox);

                    content.Children.Add(new TextBlock
                    {
                        Text = slot.DisplayTitle,
                        FontSize = _isCompactLayout ? 13.5 : 15,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = Brushes.White,
                        TextTrimming = TextTrimming.CharacterEllipsis
                    });

                    long playedSec = !string.IsNullOrWhiteSpace(slot.GameKey)
                        ? _playtime.GetTotalSecondsByKey(slot.GameKey)
                        : 0;
                    string playedPart = playedSec > 0 ? $"{Loc.Pick("Jogado", "Played")} {PlaySessionRecord.FormatDuration(playedSec)} • " : string.Empty;
                    content.Children.Add(new TextBlock
                    {
                        Text = $"{playedPart}{slot.PausedDurationDisplay} • {slot.RamSavedDisplay}",
                        FontSize = _isCompactLayout ? 10.5 : 11.5,
                        Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                        Margin = new Thickness(0, 2, 0, 6),
                        TextTrimming = TextTrimming.CharacterEllipsis
                    });

                    var btns = new StackPanel { Orientation = Orientation.Horizontal };
                    var resumeBtn = new Button
                    {
                        Content = $"{_currentPrompts.Confirm} {Loc.Pick("Retomar", "Resume")}",
                        Style = (Style)FindResource("PrimaryButtonStyle"),
                        Padding = new Thickness(12, 5, 12, 5),
                        MinHeight = 32,
                        Margin = new Thickness(0, 0, 6, 0),
                        FontSize = 12
                    };
                    resumeBtn.Click += (s, e) =>
                    {
                        e.Handled = true;
                        OpenSlotConfirmModal(slot);
                    };

                    var killBtn = new Button
                    {
                        Content = _currentPrompts.Kind == ControlProfileKind.Keyboard
                            ? Loc.Pick("Encerrar", "Close")
                            : $"{_currentPrompts.Kill} {Loc.Pick("Encerrar", "Close")}",
                        Style = (Style)FindResource("ActionButtonStyle"),
                        Padding = new Thickness(12, 5, 12, 5),
                        MinHeight = 32,
                        Margin = new Thickness(0),
                        FontSize = 12
                    };
                    killBtn.Click += (s, e) =>
                    {
                        e.Handled = true;
                        var res = _manager.TerminateSlot(capturedSlotNum);
                        RefreshAll(res.Message);
                    };

                    btns.Children.Add(resumeBtn);
                    btns.Children.Add(killBtn);
                    content.Children.Add(btns);
                }

                cardBorder.Child = content;
                _renderedSlotBorders.Add(cardBorder);
                if (useCarousel)
                    SlotsCarouselPanel.Children.Add(cardBorder);
                else
                    SlotsGrid.Children.Add(cardBorder);
            }

            if (_focusInSlots && _selectedSlotIndex >= 0 && _selectedSlotIndex < _renderedSlotBorders.Count)
            {
                _renderedSlotBorders[_selectedSlotIndex].BringIntoView();
            }
        }

        private void RenderStoreTabs()
        {
            _storeTabs = StoreGameScanner.BuildVisibleStoreTabs(_allGames, _settings);
            if (!_storeTabs.Any(t => string.Equals(t.Key, _selectedTabKey, StringComparison.OrdinalIgnoreCase)))
            {
                _selectedTabKey = "Todos";
            }

            StoreTabsPanel.Children.Clear();
            foreach (var (key, label) in _storeTabs)
            {
                bool selected = string.Equals(key, _selectedTabKey, StringComparison.OrdinalIgnoreCase);
                string capturedKey = key;

                var btn = new Button
                {
                    Content = label,
                    Margin = new Thickness(0, 0, 6, 0),
                    Padding = _isCompactLayout ? new Thickness(10, 5, 10, 5) : new Thickness(12, 6, 12, 6),
                    MinHeight = 32,
                    FontSize = _isCompactLayout ? 11.5 : 12,
                    FontWeight = selected ? FontWeights.Bold : FontWeights.Normal,
                    Background = selected
                        ? new SolidColorBrush(Color.FromRgb(2, 132, 199))
                        : new SolidColorBrush(Color.FromRgb(22, 27, 34)),
                    Foreground = selected ? Brushes.White : new SolidColorBrush(Color.FromRgb(203, 213, 225)),
                    BorderBrush = selected
                        ? new SolidColorBrush(Color.FromRgb(56, 189, 248))
                        : new SolidColorBrush(Color.FromRgb(48, 54, 61)),
                    BorderThickness = new Thickness(1),
                    Cursor = Cursors.Hand
                };
                btn.Click += (_, __) =>
                {
                    if (_suppressTapFromDrag)
                        return;
                    _selectedTabKey = capturedKey;
                    _selectedGameIndex = 0;
                    RenderStoreTabs();
                    ApplyLibraryFilter();
                    btn.BringIntoView();
                };
                StoreTabsPanel.Children.Add(btn);
            }
        }

        private void ApplyLibraryFilter()
        {
            string query = (SearchBox?.Text ?? string.Empty).Trim();
            var hiddenSet = new HashSet<string>(_settings.HiddenGameIds ?? new List<string>(), StringComparer.OrdinalIgnoreCase);

            IEnumerable<InstalledGame> seq = _allGames;
            if (string.Equals(_selectedTabKey, "Ocultos", StringComparison.OrdinalIgnoreCase))
            {
                seq = seq.Where(g => hiddenSet.Contains(g.Id));
            }
            else
            {
                seq = seq.Where(g => !hiddenSet.Contains(g.Id));

                if (_settings.HideSteamUtilities && !string.Equals(_selectedTabKey, "Fixados", StringComparison.OrdinalIgnoreCase))
                    seq = seq.Where(g => !g.IsUtility || g.IsPinned);

                if (string.Equals(_selectedTabKey, "Fixados", StringComparison.OrdinalIgnoreCase))
                    seq = seq.Where(g => g.IsPinned);
                else if (!string.Equals(_selectedTabKey, "Todos", StringComparison.OrdinalIgnoreCase))
                    seq = seq.Where(g => string.Equals(g.Store, _selectedTabKey, StringComparison.OrdinalIgnoreCase));
            }

            if (!string.IsNullOrWhiteSpace(query))
                seq = seq.Where(g => g.Name.Contains(query, StringComparison.OrdinalIgnoreCase));

            seq = _settings.LibrarySortMode switch
            {
                "MostPlayed" => seq
                    .OrderByDescending(g => g.IsPinned)
                    .ThenByDescending(g => g.TotalPlayedSeconds)
                    .ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase),
                "Alphabetical" => seq
                    .OrderByDescending(g => g.IsPinned)
                    .ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase),
                _ => seq
                    .OrderByDescending(g => g.IsPinned)
                    .ThenByDescending(g => g.LastPlayedUtc ?? DateTime.MinValue)
                    .ThenByDescending(g => g.TotalPlayedSeconds)
                    .ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
            };

            _filteredGames = seq.ToList();
            if (_selectedGameIndex >= _filteredGames.Count)
                _selectedGameIndex = Math.Max(0, _filteredGames.Count - 1);

            RenderLibraryCards();
        }

        private void RenderLibraryCards()
        {
            LibraryWrapPanel.Children.Clear();
            LibraryListPanel.Children.Clear();
            _libraryCardBorders.Clear();

            bool isListMode = string.Equals(_settings.LibraryViewMode, "List", StringComparison.OrdinalIgnoreCase);
            bool isCompactMode = string.Equals(_settings.LibraryViewMode, "Compact", StringComparison.OrdinalIgnoreCase);

            LibraryWrapPanel.Visibility = isListMode ? Visibility.Collapsed : Visibility.Visible;
            LibraryListPanel.Visibility = isListMode ? Visibility.Visible : Visibility.Collapsed;

            if (_filteredGames.Count == 0)
            {
                var emptyText = new TextBlock
                {
                    Text = Loc.Pick(
                        "Nenhum jogo encontrado neste filtro. Use '⚙ Opções' para adicionar pastas ou detectar jogos/emuladores.",
                        "No games found for this filter. Use '⚙ Settings' to add folders or scan drives."),
                    Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
                    FontSize = 13,
                    Margin = new Thickness(4, 16, 0, 0)
                };
                if (isListMode)
                    LibraryListPanel.Children.Add(emptyText);
                else
                    LibraryWrapPanel.Children.Add(emptyText);
                return;
            }

            if (isListMode)
            {
                for (int i = 0; i < _filteredGames.Count; i++)
                {
                    var row = RenderLibraryListRow(_filteredGames[i], i);
                    LibraryListPanel.Children.Add(row);
                    _libraryCardBorders.Add(row);
                }

                if (!_focusInSlots && _selectedGameIndex >= 0 && _selectedGameIndex < _libraryCardBorders.Count)
                    _libraryCardBorders[_selectedGameIndex].BringIntoView();
                return;
            }

            double cardW = isCompactMode ? (_isCompactLayout ? 94 : 112) : (_isCompactLayout ? 136 : 164);
            double cardH = isCompactMode ? (_isCompactLayout ? 141 : 168) : (_isCompactLayout ? 204 : 246);
            double cardMargin = isCompactMode ? (_isCompactLayout ? 8 : 10) : (_isCompactLayout ? 10 : 12);
            int decodeW = isCompactMode ? 200 : 300;

            for (int i = 0; i < _filteredGames.Count; i++)
            {
                var game = _filteredGames[i];
                bool isFocused = !_focusInSlots && _selectedGameIndex == i;
                int capturedIdx = i;

                var card = new Border
                {
                    Width = cardW,
                    Height = cardH,
                    Margin = new Thickness(0, 0, cardMargin, cardMargin),
                    CornerRadius = new CornerRadius(isCompactMode ? 8 : 10),
                    Background = new SolidColorBrush(Color.FromRgb(22, 27, 34)),
                    BorderThickness = new Thickness(isFocused ? 3 : 1),
                    BorderBrush = isFocused
                        ? new SolidColorBrush(Color.FromRgb(56, 189, 248))
                        : new SolidColorBrush(Color.FromRgb(48, 54, 61)),
                    ClipToBounds = true,
                    Cursor = Cursors.Hand
                };

                card.MouseLeftButtonUp += (_, __) =>
                {
                    if (_suppressTapFromDrag)
                        return;
                    _focusInSlots = false;
                    _selectedGameIndex = capturedIdx;
                    OpenGameDetailsModal(game);
                };

                var innerGrid = new Grid();

                var coverBmp = LoadImageCached(game.CoverImagePath, decodeW);
                if (coverBmp != null)
                {
                    innerGrid.Children.Add(CreateSmartFramedCoverVisual(coverBmp));
                }
                else
                {
                    var fallbackPanel = new StackPanel
                    {
                        VerticalAlignment = VerticalAlignment.Center,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Margin = new Thickness(0, 0, 0, 32)
                    };
                    var iconBmp = LoadImageCached(game.IconImagePath, 96);
                    if (iconBmp != null)
                    {
                        fallbackPanel.Children.Add(new Image
                        {
                            Source = iconBmp,
                            Width = _isCompactLayout ? 44 : 52,
                            Height = _isCompactLayout ? 44 : 52,
                            Stretch = Stretch.Uniform
                        });
                    }
                    else
                    {
                        fallbackPanel.Children.Add(new TextBlock
                        {
                            Text = game.Name.Substring(0, 1).ToUpperInvariant(),
                            FontSize = 34,
                            FontWeight = FontWeights.Bold,
                            Foreground = new SolidColorBrush(Color.FromRgb(71, 85, 105)),
                            HorizontalAlignment = HorizontalAlignment.Center
                        });
                    }
                    innerGrid.Children.Add(fallbackPanel);
                }

                innerGrid.Children.Add(new Border
                {
                    Background = new LinearGradientBrush(
                        new GradientStopCollection
                        {
                            new GradientStop(Color.FromArgb(120, 0, 0, 0), 0.0),
                            new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.25),
                            new GradientStop(Color.FromArgb(40, 0, 0, 0), 0.55),
                            new GradientStop(Color.FromArgb(235, 9, 13, 19), 1.0)
                        },
                        new Point(0.5, 0.0),
                        new Point(0.5, 1.0))
                });

                var topRow = new DockPanel
                {
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(7, 7, 7, 0)
                };
                var storePill = new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(204, 13, 17, 23)),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(5, 1.5, 5, 1.5),
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Child = new TextBlock
                    {
                        Text = game.StoreBadge,
                        FontSize = 8.5,
                        FontWeight = FontWeights.Bold,
                        Foreground = GetStoreColor(game.Store)
                    }
                };
                DockPanel.SetDock(storePill, Dock.Right);
                topRow.Children.Add(storePill);

                var pausedSlot = FindPausedSlotForGame(game);
                string rightTag = pausedSlot != null
                    ? $"SLOT {pausedSlot.SlotNumber}"
                    : (game.IsPinned ? "FIXADO" : string.Empty);
                if (!string.IsNullOrEmpty(rightTag))
                {
                    var tagPill = new Border
                    {
                        Background = new SolidColorBrush(Color.FromArgb(225, 13, 17, 23)),
                        CornerRadius = new CornerRadius(5),
                        Padding = new Thickness(5, 2, 5, 2),
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Child = new TextBlock
                        {
                            Text = rightTag,
                            FontSize = 8,
                            FontWeight = FontWeights.Bold,
                            Foreground = pausedSlot != null
                                ? new SolidColorBrush(Color.FromRgb(52, 211, 153))
                                : new SolidColorBrush(Color.FromRgb(251, 191, 36))
                        }
                    };
                    DockPanel.SetDock(tagPill, Dock.Right);
                    topRow.Children.Add(tagPill);
                }
                innerGrid.Children.Add(topRow);

                var bottomStack = new StackPanel
                {
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Margin = new Thickness(8, 0, 8, 8)
                };
                if (!string.IsNullOrEmpty(game.PlaytimeBadge))
                {
                    bottomStack.Children.Add(new TextBlock
                    {
                        Text = $"⏱ {game.PlaytimeBadge}",
                        FontSize = 10,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = new SolidColorBrush(Color.FromRgb(56, 189, 248)),
                        Margin = new Thickness(0, 0, 0, 2)
                    });
                }
                bottomStack.Children.Add(new TextBlock
                {
                    Text = game.Name,
                    FontSize = _isCompactLayout ? 11.5 : 12.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Brushes.White,
                    TextWrapping = TextWrapping.Wrap,
                    MaxHeight = 34,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                innerGrid.Children.Add(bottomStack);

                card.Child = innerGrid;
                LibraryWrapPanel.Children.Add(card);
                _libraryCardBorders.Add(card);
            }

            if (!_focusInSlots && _selectedGameIndex >= 0 && _selectedGameIndex < _libraryCardBorders.Count)
            {
                _libraryCardBorders[_selectedGameIndex].BringIntoView();
            }
        }

        private Border RenderLibraryListRow(InstalledGame game, int index)
        {
            bool isFocused = !_focusInSlots && _selectedGameIndex == index;
            var pausedSlot = FindPausedSlotForGame(game);

            var row = new Border
            {
                Margin = new Thickness(0, 0, 0, 6),
                Padding = new Thickness(10, 7, 10, 7),
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(Color.FromRgb(22, 27, 34)),
                BorderThickness = new Thickness(isFocused ? 2 : 1),
                BorderBrush = isFocused
                    ? new SolidColorBrush(Color.FromRgb(56, 189, 248))
                    : new SolidColorBrush(Color.FromRgb(48, 54, 61)),
                Cursor = Cursors.Hand
            };

            row.MouseLeftButtonUp += (_, __) =>
            {
                if (_suppressTapFromDrag)
                    return;
                _focusInSlots = false;
                _selectedGameIndex = index;
                OpenGameDetailsModal(game);
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(_isCompactLayout ? 104 : 136) });
            if (!_isCompactLayout)
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // Miniatura / ícone (proporção 2:3)
            var thumb = new Border
            {
                Width = 36,
                Height = 54,
                CornerRadius = new CornerRadius(5),
                Background = new SolidColorBrush(Color.FromRgb(15, 20, 27)),
                ClipToBounds = true,
                HorizontalAlignment = HorizontalAlignment.Left
            };
            var coverBmp = LoadImageCached(game.CoverImagePath, 120);
            if (coverBmp != null)
            {
                thumb.Child = CreateSmartFramedCoverVisual(coverBmp);
            }
            else
            {
                var iconBmp = LoadImageCached(game.IconImagePath, 64);
                thumb.Child = iconBmp != null
                    ? new Image { Source = iconBmp, Width = 26, Height = 26, Stretch = Stretch.Uniform }
                    : new TextBlock
                    {
                        Text = game.Name.Substring(0, 1).ToUpperInvariant(),
                        FontSize = 18,
                        FontWeight = FontWeights.Bold,
                        Foreground = new SolidColorBrush(Color.FromRgb(71, 85, 105)),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    };
            }
            Grid.SetColumn(thumb, 0);
            grid.Children.Add(thumb);

            // Título + caminho
            var infoStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 12, 0) };
            var titleRow = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            titleRow.Children.Add(new TextBlock
            {
                Text = game.Name,
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White,
                Margin = new Thickness(0, 0, 8, 0)
            });
            if (pausedSlot != null)
            {
                titleRow.Children.Add(new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(225, 13, 17, 23)),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(5, 1, 5, 1),
                    Margin = new Thickness(0, 0, 6, 0),
                    Child = new TextBlock
                    {
                        Text = $"SLOT {pausedSlot.SlotNumber}",
                        FontSize = 9,
                        FontWeight = FontWeights.Bold,
                        Foreground = new SolidColorBrush(Color.FromRgb(52, 211, 153))
                    }
                });
            }
            else if (game.IsPinned)
            {
                titleRow.Children.Add(new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(225, 13, 17, 23)),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(5, 1, 5, 1),
                    Margin = new Thickness(0, 0, 6, 0),
                    Child = new TextBlock
                    {
                        Text = Loc.Pick("FIXADO", "PINNED"),
                        FontSize = 9,
                        FontWeight = FontWeights.Bold,
                        Foreground = new SolidColorBrush(Color.FromRgb(251, 191, 36))
                    }
                });
            }
            infoStack.Children.Add(titleRow);

            string pathSub = !string.IsNullOrWhiteSpace(game.InstallLocation) ? game.InstallLocation : game.LaunchTarget;
            infoStack.Children.Add(new TextBlock
            {
                Text = pathSub,
                FontSize = 10.5,
                Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 2, 0, 0)
            });
            Grid.SetColumn(infoStack, 1);
            grid.Children.Add(infoStack);

            // Badge loja
            var storePill = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(15, 23, 42)),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(8, 3, 8, 3),
                Margin = new Thickness(0, 0, 12, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = game.StoreBadge,
                    FontSize = 10,
                    FontWeight = FontWeights.Bold,
                    Foreground = GetStoreColor(game.Store)
                }
            };
            Grid.SetColumn(storePill, 2);
            grid.Children.Add(storePill);

            // Tempo + sessões
            var timeStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            timeStack.Children.Add(new TextBlock
            {
                Text = game.TotalPlayedSeconds > 0 ? PlaySessionRecord.FormatDuration(game.TotalPlayedSeconds) : "—",
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = game.TotalPlayedSeconds > 0 ? new SolidColorBrush(Color.FromRgb(56, 189, 248)) : new SolidColorBrush(Color.FromRgb(100, 116, 139))
            });
            timeStack.Children.Add(new TextBlock
            {
                Text = game.SessionCount > 0
                    ? Loc.FormatSessions(game.SessionCount)
                    : Loc.Pick("Sem sessões", "No sessions"),
                FontSize = 10,
                Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184))
            });
            Grid.SetColumn(timeStack, 3);
            grid.Children.Add(timeStack);

            int actionCol = 4;
            if (!_isCompactLayout)
            {
                var lastTxt = new TextBlock
                {
                    Text = game.LastPlayedUtc.HasValue
                        ? game.LastPlayedUtc.Value.ToLocalTime().ToString("dd/MM/yyyy HH:mm")
                        : Loc.Pick("Nunca", "Never"),
                    FontSize = 11.5,
                    Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 10, 0)
                };
                Grid.SetColumn(lastTxt, 4);
                grid.Children.Add(lastTxt);
                actionCol = 5;
            }

            var playBtn = new Button
            {
                Content = pausedSlot != null ? $"⇄ S{pausedSlot.SlotNumber}" : "▶",
                Style = (Style)FindResource("PrimaryButtonStyle"),
                MinHeight = 32,
                Padding = new Thickness(12, 4, 12, 4),
                FontSize = 12,
                Margin = new Thickness(0),
                VerticalAlignment = VerticalAlignment.Center
            };
            playBtn.Click += (_, e) =>
            {
                e.Handled = true;
                if (pausedSlot != null)
                    OpenSlotConfirmModal(pausedSlot);
                else
                    LaunchGameItem(game);
            };
            Grid.SetColumn(playBtn, actionCol);
            grid.Children.Add(playBtn);

            row.Child = grid;
            return row;
        }

        private SuspendedSlot? FindPausedSlotForGame(InstalledGame game)
        {
            string gameKey = PlaytimeTrackerService.BuildGameKey(game);
            string normName = GameArtworkResolver.NormalizeTitle(game.Name);

            foreach (var slot in _manager.Slots)
            {
                if (!string.IsNullOrWhiteSpace(slot.GameKey) &&
                    !string.IsNullOrWhiteSpace(gameKey) &&
                    string.Equals(slot.GameKey, gameKey, StringComparison.OrdinalIgnoreCase))
                {
                    return slot;
                }

                if (!string.IsNullOrWhiteSpace(game.ExecutablePath) &&
                    !string.IsNullOrWhiteSpace(slot.ExecutablePath) &&
                    string.Equals(game.ExecutablePath, slot.ExecutablePath, StringComparison.OrdinalIgnoreCase))
                {
                    return slot;
                }

                if (!string.IsNullOrWhiteSpace(normName) &&
                    string.Equals(GameArtworkResolver.NormalizeTitle(slot.DisplayTitle), normName, StringComparison.OrdinalIgnoreCase))
                {
                    return slot;
                }
            }

            return null;
        }

        private static Brush GetStoreColor(string store) => store.ToLowerInvariant() switch
        {
            "steam" => new SolidColorBrush(Color.FromRgb(96, 165, 250)),
            "epic" => new SolidColorBrush(Color.FromRgb(226, 232, 240)),
            "xbox" => new SolidColorBrush(Color.FromRgb(74, 222, 128)),
            "gog" => new SolidColorBrush(Color.FromRgb(192, 132, 252)),
            "ubisoft" => new SolidColorBrush(Color.FromRgb(56, 189, 248)),
            "ea" => new SolidColorBrush(Color.FromRgb(251, 146, 60)),
            "battle.net" => new SolidColorBrush(Color.FromRgb(59, 130, 246)),
            "amazon" => new SolidColorBrush(Color.FromRgb(251, 191, 36)),
            "emuladores" => new SolidColorBrush(Color.FromRgb(244, 114, 182)),
            _ => new SolidColorBrush(Color.FromRgb(148, 163, 184))
        };

        private static UIElement CreateSmartFramedCoverVisual(BitmapImage bmp)
        {
            double aspect = bmp.PixelHeight > 0 ? (double)bmp.PixelWidth / bmp.PixelHeight : 0.67;
            if (aspect > 0.85)
            {
                // Arte horizontal ou quadrada: fundo desfocado + capa frontal inteira sem cortar logo.
                var container = new Grid();
                container.Children.Add(new Image
                {
                    Source = bmp,
                    Stretch = Stretch.UniformToFill,
                    Opacity = 0.34,
                    Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 14 }
                });
                container.Children.Add(new Image
                {
                    Source = bmp,
                    Stretch = Stretch.Uniform,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                });
                return container;
            }

            return new Image
            {
                Source = bmp,
                Stretch = Stretch.UniformToFill,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        private static BitmapImage? LoadImageCached(string path, int decodeWidth)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return null;

            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = decodeWidth;
                bmp.UriSource = new Uri(path, UriKind.Absolute);
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }
            catch
            {
                return null;
            }
        }

        private void OpenSlotConfirmModal(SuspendedSlot slot)
        {
            HideHelpPopover();
            PushDashboardFocus();
            _pendingConfirmSlot = slot;
            _isSlotConfirmOpen = true;

            var confirmedActive = _manager.GetConfirmedActiveGame();
            if (confirmedActive != null && confirmedActive.ProcessId == slot.ProcessId)
                confirmedActive = null;

            _canSwapInSlotConfirm = confirmedActive != null;
            _pendingSwapTargetHwnd = confirmedActive?.WindowHandle ?? IntPtr.Zero;

            var bmp = LoadImageCached(slot.ThumbnailPath, 480);
            if (bmp != null)
            {
                SlotConfirmThumbImage.Source = bmp;
                SlotConfirmThumbBorder.Visibility = Visibility.Visible;
            }
            else
            {
                SlotConfirmThumbImage.Source = null;
                SlotConfirmThumbBorder.Visibility = Visibility.Collapsed;
            }

            bool isKeyboard = _currentPrompts.Kind == ControlProfileKind.Keyboard;
            SlotConfirmBadgeText.Text = Loc.Format("CONFIRMAR RETOMADA • SLOT {0}", "CONFIRM RESUME • SLOT {0}", slot.SlotNumber);
            SlotConfirmTitleText.Text = Loc.Format("Retomar '{0}'?", "Resume '{0}'?", slot.DisplayTitle);

            if (confirmedActive != null)
            {
                SlotConfirmMessageText.Text = Loc.Format(
                    "Descongelar '{0}' ({1} • {2}).\nSe quiser, você também pode fazer Swap pausando '{3}' no lugar.",
                    "Unfreeze '{0}' ({1} • {2}).\nOptionally, you can Swap by freezing '{3}' in its place.",
                    slot.DisplayTitle, slot.PausedDurationDisplay, slot.RamSavedDisplay, confirmedActive.WindowTitle);
                SlotConfirmSwapButton.Content = isKeyboard
                    ? Loc.Pick("⇄ Fazer Swap", "⇄ Swap")
                    : $"⇄ {_currentPrompts.Pause} {Loc.Pick("Fazer Swap", "Swap")}";
                SlotConfirmSwapButton.Visibility = Visibility.Visible;
            }
            else
            {
                SlotConfirmMessageText.Text = Loc.Format(
                    "Descongelar '{0}' ({1} • {2}) e voltar para o jogo agora?",
                    "Unfreeze '{0}' ({1} • {2}) and return to the game now?",
                    slot.DisplayTitle, slot.PausedDurationDisplay, slot.RamSavedDisplay);
                SlotConfirmSwapButton.Visibility = Visibility.Collapsed;
            }

            SlotConfirmPrimaryButton.Content = isKeyboard
                ? Loc.Pick("▶ Retomar jogo (Enter)", "▶ Resume game (Enter)")
                : $"▶ {_currentPrompts.Confirm} {Loc.Pick("Retomar jogo", "Resume game")}";
            SlotConfirmCancelButton.Content = $"{_currentPrompts.Cancel} {Loc.Pick("Cancelar", "Cancel")}";
            SlotConfirmModal.Visibility = Visibility.Visible;
            Dispatcher.BeginInvoke(() => SetModalFocusedControl(SlotConfirmPrimaryButton), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        private void CloseSlotConfirmModal()
        {
            _isSlotConfirmOpen = false;
            _pendingConfirmSlot = null;
            _canSwapInSlotConfirm = false;
            _pendingSwapTargetHwnd = IntPtr.Zero;
            SlotConfirmModal.Visibility = Visibility.Collapsed;
            PopDashboardFocus();
        }

        private async System.Threading.Tasks.Task ExecuteConfirmedSlotResumeAsync(
            int slotNumber,
            bool allowSwapWithActive,
            IntPtr explicitSwapHwnd = default)
        {
            IntPtr activeHwnd = allowSwapWithActive
                ? (explicitSwapHwnd != IntPtr.Zero
                    ? explicitSwapHwnd
                    : (_manager.GetConfirmedActiveGame()?.WindowHandle ?? IntPtr.Zero))
                : IntPtr.Zero;

            var slot = _manager.Slots.FirstOrDefault(s => s.SlotNumber == slotNumber);
            ForceCloseOverlay();
            if (slot != null && BeforeGameResumedHook != null)
            {
                await BeforeGameResumedHook.Invoke(slot);
            }
            var result = await _manager.ResumeOrSwapSlotAsync(slotNumber, activeHwnd);
            if (!result.Success)
            {
                PrepareAndShow();
                StatusText.Text = result.Message;
            }
        }

        private async void OnSlotConfirmAcceptClick(object sender, RoutedEventArgs e)
        {
            if (_pendingConfirmSlot == null)
                return;
            int slotNum = _pendingConfirmSlot.SlotNumber;
            await ExecuteConfirmedSlotResumeAsync(slotNum, allowSwapWithActive: false);
        }

        private async void OnSlotConfirmSwapClick(object sender, RoutedEventArgs e)
        {
            if (_pendingConfirmSlot == null || !_canSwapInSlotConfirm)
                return;
            int slotNum = _pendingConfirmSlot.SlotNumber;
            IntPtr swapHwnd = _pendingSwapTargetHwnd;
            await ExecuteConfirmedSlotResumeAsync(slotNum, allowSwapWithActive: true, explicitSwapHwnd: swapHwnd);
        }

        public System.Threading.Tasks.Task<CustomAlertResult> ShowCustomAlertAsync(
            string badge,
            string title,
            string message,
            string primaryText,
            string cancelText,
            string? secondaryText = null,
            bool isWarning = false)
        {
            HideHelpPopover();
            _customAlertTcs?.TrySetResult(CustomAlertResult.Cancel);
            var tcs = new System.Threading.Tasks.TaskCompletionSource<CustomAlertResult>();
            _customAlertTcs = tcs;
            _isCustomAlertOpen = true;

            var accent = isWarning
                ? Color.FromRgb(245, 158, 11)
                : Color.FromRgb(56, 189, 248);
            CustomAlertCardBorder.BorderBrush = new SolidColorBrush(accent);
            CustomAlertBadgeText.Foreground = new SolidColorBrush(accent);
            CustomAlertBadgeText.Text = badge;
            CustomAlertTitleText.Text = title;
            CustomAlertMessageText.Text = message;
            CustomAlertPrimaryButton.Content = primaryText;
            CustomAlertCancelButton.Content = cancelText;

            if (!string.IsNullOrWhiteSpace(secondaryText))
            {
                CustomAlertSecondaryButton.Content = secondaryText;
                CustomAlertSecondaryButton.Visibility = Visibility.Visible;
            }
            else
            {
                CustomAlertSecondaryButton.Visibility = Visibility.Collapsed;
            }

            _customAlertFocusedIndex = 2;
            UpdateCustomAlertButtonHighlight();
            CustomAlertModal.Visibility = Visibility.Visible;
            return tcs.Task;
        }

        private void UpdateCustomAlertButtonHighlight()
        {
            var focusBrush = new SolidColorBrush(Color.FromRgb(248, 250, 252));
            CustomAlertCancelButton.BorderBrush = _customAlertFocusedIndex == 0 ? focusBrush : new SolidColorBrush(Color.FromRgb(55, 65, 81));
            CustomAlertSecondaryButton.BorderBrush = _customAlertFocusedIndex == 1 ? focusBrush : new SolidColorBrush(Color.FromRgb(55, 65, 81));
            CustomAlertPrimaryButton.BorderBrush = _customAlertFocusedIndex == 2 ? focusBrush : new SolidColorBrush(Color.FromRgb(56, 189, 248));
        }

        private void ResolveCustomAlert(CustomAlertResult result)
        {
            _isCustomAlertOpen = false;
            CustomAlertModal.Visibility = Visibility.Collapsed;
            var tcs = _customAlertTcs;
            _customAlertTcs = null;
            tcs?.TrySetResult(result);
        }

        private void OnCustomAlertCancelClick(object sender, RoutedEventArgs e) => ResolveCustomAlert(CustomAlertResult.Cancel);
        private void OnCustomAlertSecondaryClick(object sender, RoutedEventArgs e) => ResolveCustomAlert(CustomAlertResult.Secondary);
        private void OnCustomAlertPrimaryClick(object sender, RoutedEventArgs e) => ResolveCustomAlert(CustomAlertResult.Primary);
        private void OnCustomAlertBackdropClick(object sender, MouseButtonEventArgs e) => ResolveCustomAlert(CustomAlertResult.Cancel);

        private void OnSlotConfirmCancelClick(object sender, RoutedEventArgs e) => CloseSlotConfirmModal();
        private void OnSlotConfirmBackdropClick(object sender, MouseButtonEventArgs e) => CloseSlotConfirmModal();

        private async System.Threading.Tasks.Task ResumeSlotAsync(int slotNumber)
        {
            await ExecuteConfirmedSlotResumeAsync(slotNumber, allowSwapWithActive: true);
        }

        private async void LaunchGameItem(InstalledGame game)
        {
            if (_manager.Slots.Count > 0)
            {
                var vm = NativeMethods.GetVirtualMemoryHeadroom();
                const ulong minLaunchReserveBytes = 2048UL * 1024 * 1024;
                if (vm.EffectiveAvailCommitBytes > 0 && vm.EffectiveAvailCommitBytes < minLaunchReserveBytes)
                {
                    double gb = vm.EffectiveAvailCommitBytes / (1024.0 * 1024.0 * 1024.0);
                    var choice = await ShowCustomAlertAsync(
                        Loc.Pick("MEMÓRIA VIRTUAL BAIXA", "LOW VIRTUAL MEMORY"),
                        Loc.Format("Abrir '{0}' mesmo assim?", "Launch '{0}' anyway?", game.Name),
                        Loc.Format(
                            "Restam apenas {0:0.0} GB de memória virtual disponível (mesmo considerando o pagefile.sys).\nAbrir outro jogo agora pode causar instabilidade.",
                            "Only {0:0.0} GB of virtual memory headroom remains (including pagefile.sys).\nLaunching another game may cause instability.",
                            gb),
                        primaryText: Loc.Pick("Abrir mesmo assim", "Launch anyway"),
                        cancelText: Loc.Pick("Cancelar", "Cancel"),
                        isWarning: true);
                    if (choice != CustomAlertResult.Primary)
                        return;
                }
            }

            if (StoreGameScanner.LaunchGame(game, out string error))
            {
                StatusText.Text = $"Abrindo '{game.Name}'...";
                ForceCloseOverlay();
            }
            else
            {
                DetailStatusText.Text = error;
                StatusText.Text = error;
            }
        }

        // ==============================
        // Modal: Detalhes do Jogo
        // ==============================
        public void OpenGameDetailsModal(InstalledGame game)
        {
            PushDashboardFocus();
            _isSettingsOpen = false;
            _isHistoryOpen = false;
            _isAboutOpen = false;
            SettingsModal.Visibility = Visibility.Collapsed;
            SessionHistoryModal.Visibility = Visibility.Collapsed;
            AboutModal.Visibility = Visibility.Collapsed;

            _selectedDetailGame = game;
            _editingDetailSessionId = null;
            _isGameDetailsOpen = true;
            DetailManualSessionPanel.Visibility = Visibility.Collapsed;
            DetailStatusText.Text = string.Empty;

            RenderGameDetailsContent();
            GameDetailsModal.Visibility = Visibility.Visible;
            Dispatcher.BeginInvoke(() => SetModalFocusedControl(DetailPlayButton), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        private void CloseGameDetailsModal()
        {
            _isGameDetailsOpen = false;
            _selectedDetailGame = null;
            _editingDetailSessionId = null;
            GameDetailsModal.Visibility = Visibility.Collapsed;
            RefreshAll();
            PopDashboardFocus();
        }

        private void RenderGameDetailsContent()
        {
            if (_selectedDetailGame == null)
                return;

            var game = _selectedDetailGame;
            string gameKey = PlaytimeTrackerService.BuildGameKey(game);
            var sessions = _playtime.GetAllSessionsSnapshot(gameKey);
            long totalSeconds = sessions.Sum(s => s.ActiveSeconds);
            DateTime? lastUtc = sessions.Select(s => (DateTime?)s.EndedAtUtc).OrderByDescending(d => d).FirstOrDefault();

            DetailTitleText.Text = game.Name;
            DetailStoreText.Text = game.StoreBadge;
            DetailStoreText.Foreground = GetStoreColor(game.Store);
            DetailArtworkSourceText.Text = string.IsNullOrWhiteSpace(game.ArtworkSource) ? "Sem arte" : $"Arte: {game.ArtworkSource}";

            string displayPath = !string.IsNullOrWhiteSpace(game.InstallLocation)
                ? game.InstallLocation
                : (!string.IsNullOrWhiteSpace(game.ExecutablePath) ? game.ExecutablePath : game.LaunchTarget);
            DetailPathText.Text = displayPath;
            DetailPathText.ToolTip = displayPath;

            DetailTotalTimeText.Text = PlaySessionRecord.FormatDuration(totalSeconds);
            DetailSessionCountText.Text = sessions.Count.ToString();
            DetailLastPlayedText.Text = lastUtc.HasValue ? lastUtc.Value.ToLocalTime().ToString("dd/MM/yyyy HH:mm") : "Nunca";

            // Capa / ícone grande
            DetailCoverContent.Children.Clear();
            var coverBmp = LoadImageCached(game.CoverImagePath, 380);
            if (coverBmp != null)
            {
                DetailCoverContent.Children.Add(new Image { Source = coverBmp, Stretch = Stretch.UniformToFill });
            }
            else
            {
                var iconBmp = LoadImageCached(game.IconImagePath, 128);
                if (iconBmp != null)
                {
                    DetailCoverContent.Children.Add(new Image
                    {
                        Source = iconBmp,
                        Width = 78,
                        Height = 78,
                        Stretch = Stretch.Uniform,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    });
                }
                else
                {
                    DetailCoverContent.Children.Add(new TextBlock
                    {
                        Text = game.Name.Substring(0, 1).ToUpperInvariant(),
                        FontSize = 54,
                        FontWeight = FontWeights.Bold,
                        Foreground = new SolidColorBrush(Color.FromRgb(71, 85, 105)),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    });
                }
            }

            // Botão primário: Retomar se já pausado num slot, senão Jogar agora
            var pausedSlot = FindPausedSlotForGame(game);
            DetailPlayButton.Content = pausedSlot != null
                ? $"▶ Retomar do Slot {pausedSlot.SlotNumber}"
                : "▶ Jogar agora";

            DetailPinButton.Content = game.IsPinned ? "Desafixar" : "Fixar";
            bool isHidden = _settings.HiddenGameIds.Contains(game.Id, StringComparer.OrdinalIgnoreCase);
            DetailHideButton.Content = isHidden ? "Reexibir" : "Ocultar";

            bool canOpenFolder = (!string.IsNullOrWhiteSpace(game.InstallLocation) && Directory.Exists(game.InstallLocation)) ||
                                 (!string.IsNullOrWhiteSpace(game.ExecutablePath) && File.Exists(game.ExecutablePath));
            DetailOpenFolderButton.IsEnabled = canOpenFolder;

            // Exceção individual para Steam
            _populatingDetailOptions = true;
            if (string.Equals(game.Store, "Steam", StringComparison.OrdinalIgnoreCase))
            {
                DetailNeverCloseSteamCheck.Visibility = Visibility.Visible;
                DetailNeverCloseSteamCheck.IsChecked = _settings.NeverCloseSteamGameKeys.Contains(gameKey, StringComparer.OrdinalIgnoreCase);
            }
            else
            {
                DetailNeverCloseSteamCheck.Visibility = Visibility.Collapsed;
            }
            _populatingDetailOptions = false;

            // Histórico filtrado deste jogo
            DetailSessionsPanel.Children.Clear();
            if (sessions.Count == 0)
            {
                DetailSessionsPanel.Children.Add(new TextBlock
                {
                    Text = "Nenhuma sessão registrada para este jogo ainda.",
                    Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
                    FontSize = 12.5,
                    Margin = new Thickness(0, 6, 0, 6)
                });
                return;
            }

            foreach (var session in sessions)
            {
                bool isEditing = string.Equals(_editingDetailSessionId, session.Id, StringComparison.OrdinalIgnoreCase);
                var row = new Border
                {
                    Margin = new Thickness(0, 0, 0, 6),
                    Padding = new Thickness(10, 8, 10, 8),
                    CornerRadius = new CornerRadius(8),
                    Background = new SolidColorBrush(Color.FromRgb(22, 27, 34)),
                    BorderBrush = new SolidColorBrush(Color.FromRgb(48, 54, 61)),
                    BorderThickness = new Thickness(1)
                };

                var stack = new StackPanel();
                var top = new DockPanel();
                string info = $"{session.TimeRangeDisplay}  •  {session.DurationDisplay}";
                if (session.IsLiveSession)
                    info += "  •  AO VIVO";
                if (!string.IsNullOrWhiteSpace(session.Note))
                    info += $"  •  {session.Note}";

                top.Children.Add(new TextBlock
                {
                    Text = info,
                    FontSize = 12,
                    Foreground = new SolidColorBrush(Color.FromRgb(226, 232, 240)),
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });

                var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
                DockPanel.SetDock(btns, Dock.Right);

                var editBtn = new Button
                {
                    Content = isEditing ? "Cancelar" : "Editar",
                    Style = (Style)FindResource("ActionButtonStyle"),
                    MinHeight = 28,
                    Padding = new Thickness(9, 3, 9, 3),
                    FontSize = 11.5
                };
                editBtn.Click += (_, __) =>
                {
                    _editingDetailSessionId = isEditing ? null : session.Id;
                    RenderGameDetailsContent();
                };
                btns.Children.Add(editBtn);

                var delBtn = new Button
                {
                    Content = "Excluir",
                    Style = (Style)FindResource("ActionButtonStyle"),
                    MinHeight = 28,
                    Padding = new Thickness(9, 3, 9, 3),
                    FontSize = 11.5
                };
                delBtn.Click += async (_, __) =>
                {
                    if (session.ActiveSeconds > 900)
                    {
                        var confirm = await ShowCustomAlertAsync(
                            Loc.Pick("CONFIRMAR EXCLUSÃO", "CONFIRM DELETE"),
                            Loc.Format("Excluir sessão de {0}?", "Delete {0} session?", session.DurationDisplay),
                            Loc.Pick("O tempo total será recalculado imediatamente.", "Total playtime will be recalculated immediately."),
                            primaryText: Loc.Pick("Excluir", "Delete"),
                            cancelText: Loc.Pick("Cancelar", "Cancel"),
                            isWarning: true);
                        if (confirm != CustomAlertResult.Primary)
                            return;
                    }
                    _playtime.DeleteSession(session.Id);
                    _editingDetailSessionId = null;
                    DetailStatusText.Text = "Sessão removida e total recalculado.";
                    RenderGameDetailsContent();
                };
                btns.Children.Add(delBtn);

                top.Children.Add(btns);
                stack.Children.Add(top);

                if (isEditing)
                {
                    var editRow = new WrapPanel { Margin = new Thickness(0, 8, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                    editRow.Children.Add(new TextBlock { Text = "Minutos:", Foreground = Brushes.LightGray, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
                    var minBox = new TextBox
                    {
                        Width = 68,
                        Text = Math.Max(0, Math.Round(session.ActiveSeconds / 60.0)).ToString(),
                        Padding = new Thickness(5, 3, 5, 3),
                        Margin = new Thickness(0, 0, 10, 0),
                        Background = new SolidColorBrush(Color.FromRgb(15, 23, 42)),
                        Foreground = Brushes.White,
                        BorderBrush = new SolidColorBrush(Color.FromRgb(71, 85, 105))
                    };
                    editRow.Children.Add(minBox);

                    editRow.Children.Add(new TextBlock { Text = "Nota:", Foreground = Brushes.LightGray, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
                    var noteBox = new TextBox
                    {
                        Width = 220,
                        Text = session.Note,
                        Padding = new Thickness(5, 3, 5, 3),
                        Margin = new Thickness(0, 0, 10, 0),
                        Background = new SolidColorBrush(Color.FromRgb(15, 23, 42)),
                        Foreground = Brushes.White,
                        BorderBrush = new SolidColorBrush(Color.FromRgb(71, 85, 105))
                    };
                    editRow.Children.Add(noteBox);

                    var saveBtn = new Button
                    {
                        Content = "Salvar",
                        Style = (Style)FindResource("PrimaryButtonStyle"),
                        MinHeight = 28,
                        Padding = new Thickness(10, 3, 10, 3),
                        FontSize = 11.5
                    };
                    saveBtn.Click += (_, __) =>
                    {
                        if (!double.TryParse(minBox.Text.Replace(',', '.'), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double mins) || mins < 0)
                        {
                            DetailStatusText.Text = "Informe minutos válidos (>= 0).";
                            return;
                        }
                        long secs = (long)Math.Round(mins * 60);
                        _playtime.UpdateSession(session.Id, secs, noteBox.Text);
                        _editingDetailSessionId = null;
                        DetailStatusText.Text = $"Sessão atualizada para {PlaySessionRecord.FormatDuration(secs)}.";
                        RenderGameDetailsContent();
                    };
                    editRow.Children.Add(saveBtn);
                    stack.Children.Add(editRow);
                }

                row.Child = stack;
                DetailSessionsPanel.Children.Add(row);
            }
        }

        private void OnDetailPlayClick(object sender, RoutedEventArgs e)
        {
            if (_selectedDetailGame == null)
                return;

            var paused = FindPausedSlotForGame(_selectedDetailGame);
            if (paused != null)
            {
                OpenSlotConfirmModal(paused);
            }
            else
            {
                LaunchGameItem(_selectedDetailGame);
            }
        }

        private void OnDetailPinClick(object sender, RoutedEventArgs e)
        {
            if (_selectedDetailGame == null)
                return;

            var game = _selectedDetailGame;
            var existingPin = _settings.PinnedGames.FirstOrDefault(p =>
                string.Equals(p.Id, game.Id, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(game.LaunchTarget) &&
                 string.Equals(p.LaunchTarget, game.LaunchTarget, StringComparison.OrdinalIgnoreCase)));

            if (existingPin != null || game.IsPinned)
            {
                if (existingPin != null)
                    _settings.PinnedGames.Remove(existingPin);
                game.IsPinned = false;
                DetailStatusText.Text = $"'{game.Name}' desafixado.";
            }
            else
            {
                _settings.PinnedGames.Add(new InstalledGame
                {
                    Id = game.Id,
                    ProductId = game.ProductId,
                    Name = game.Name,
                    Store = game.Store,
                    LaunchTarget = game.LaunchTarget,
                    Arguments = game.Arguments,
                    WorkingDirectory = game.WorkingDirectory,
                    InstallLocation = game.InstallLocation,
                    ExecutablePath = game.ExecutablePath,
                    CoverImagePath = game.CoverImagePath,
                    IconImagePath = game.IconImagePath,
                    ArtworkSource = game.ArtworkSource,
                    IsPinned = true
                });
                game.IsPinned = true;
                DetailStatusText.Text = $"'{game.Name}' fixado na biblioteca.";
            }

            _settings.Save();
            RenderGameDetailsContent();
            RenderStoreTabs();
            ApplyLibraryFilter();
        }

        private async void OnDetailFetchCoverClick(object sender, RoutedEventArgs e)
        {
            if (_selectedDetailGame == null)
                return;

            var game = _selectedDetailGame;
            DetailFetchCoverButton.IsEnabled = false;
            DetailStatusText.Text = "Buscando capa na Web...";
            try
            {
                string? path = await WebCoverService.FetchAndCacheCoverAsync(game, _settings, forceRefresh: true);
                if (!string.IsNullOrWhiteSpace(path))
                {
                    game.CoverImagePath = path;
                    game.ArtworkSource = "Web";
                    string gameKey = PlaytimeTrackerService.BuildGameKey(game);
                    _settings.CustomCoverOverrides.Remove(gameKey);
                    _settings.CustomCoverOverrides.Remove(game.Id);
                    _settings.Save();
                    DetailStatusText.Text = "Capa atualizada com sucesso via Web!";
                    RenderGameDetailsContent();
                }
                else
                {
                    DetailStatusText.Text = "Nenhuma capa encontrada automaticamente na Web. Use 'Escolher capa...' para selecionar um arquivo local.";
                }
            }
            finally
            {
                DetailFetchCoverButton.IsEnabled = true;
            }
        }

        private void OnDetailCustomCoverClick(object sender, RoutedEventArgs e)
        {
            if (_selectedDetailGame == null)
                return;

            using var dialog = new System.Windows.Forms.OpenFileDialog
            {
                Title = $"Escolher capa para {_selectedDetailGame.Name}",
                Filter = "Imagens|*.jpg;*.jpeg;*.png;*.webp"
            };

            if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK || string.IsNullOrWhiteSpace(dialog.FileName))
                return;

            try
            {
                string coversDir = AppPaths.CoversDirectory;
                Directory.CreateDirectory(coversDir);
                string ext = Path.GetExtension(dialog.FileName).ToLowerInvariant();
                string baseName = GameArtworkResolver.BuildCoverCacheBaseName(_selectedDetailGame);
                string destPath = Path.Combine(coversDir, $"{baseName}_custom{ext}");
                File.Copy(dialog.FileName, destPath, overwrite: true);

                string gameKey = PlaytimeTrackerService.BuildGameKey(_selectedDetailGame);
                _settings.CustomCoverOverrides[gameKey] = destPath;
                _settings.Save();

                _selectedDetailGame.CoverImagePath = destPath;
                _selectedDetailGame.ArtworkSource = "Personalizada";
                DetailStatusText.Text = "Capa personalizada salva em .\\data\\covers.";
                RenderGameDetailsContent();
            }
            catch (Exception ex)
            {
                DetailStatusText.Text = $"Erro ao salvar capa personalizada: {ex.Message}";
            }
        }

        private void OnDetailOpenFolderClick(object sender, RoutedEventArgs e)
        {
            if (_selectedDetailGame == null)
                return;

            string? folder = !string.IsNullOrWhiteSpace(_selectedDetailGame.InstallLocation) && Directory.Exists(_selectedDetailGame.InstallLocation)
                ? _selectedDetailGame.InstallLocation
                : Path.GetDirectoryName(_selectedDetailGame.ExecutablePath);

            if (!string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder))
            {
                Process.Start(new ProcessStartInfo { FileName = folder, UseShellExecute = true });
            }
        }

        private void OnDetailToggleHideClick(object sender, RoutedEventArgs e)
        {
            if (_selectedDetailGame == null)
                return;

            var game = _selectedDetailGame;
            bool isHidden = _settings.HiddenGameIds.Contains(game.Id, StringComparer.OrdinalIgnoreCase);
            if (isHidden)
            {
                _settings.HiddenGameIds.RemoveAll(id => string.Equals(id, game.Id, StringComparison.OrdinalIgnoreCase));
                _settings.Save();
                DetailStatusText.Text = $"'{game.Name}' voltou a aparecer na biblioteca.";
                RenderGameDetailsContent();
            }
            else
            {
                _settings.HiddenGameIds.Add(game.Id);
                _settings.Save();
                CloseGameDetailsModal();
                StatusText.Text = $"'{game.Name}' ocultado. Você pode reexibi-lo na aba 'Ocultos'.";
            }
        }

        private void OnDetailNeverCloseSteamChanged(object sender, RoutedEventArgs e)
        {
            if (_populatingDetailOptions || _selectedDetailGame == null)
                return;

            string gameKey = PlaytimeTrackerService.BuildGameKey(_selectedDetailGame);
            bool keepOpen = DetailNeverCloseSteamCheck.IsChecked == true;
            _settings.NeverCloseSteamGameKeys.RemoveAll(k => string.Equals(k, gameKey, StringComparison.OrdinalIgnoreCase));
            if (keepOpen)
                _settings.NeverCloseSteamGameKeys.Add(gameKey);
            _settings.Save();
            DetailStatusText.Text = keepOpen
                ? "Exceção salva: a Steam permanecerá aberta ao pausar este jogo."
                : "Exceção removida: este jogo seguirá a opção global de Steam.";
        }

        private void OnDetailToggleManualSessionClick(object sender, RoutedEventArgs e)
        {
            DetailManualSessionPanel.Visibility = DetailManualSessionPanel.Visibility == Visibility.Visible
                ? Visibility.Collapsed
                : Visibility.Visible;
        }

        private void OnDetailSaveManualSessionClick(object sender, RoutedEventArgs e)
        {
            if (_selectedDetailGame == null)
                return;

            if (!double.TryParse(DetailManualMinutesBox.Text.Replace(',', '.'), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double mins) || mins <= 0)
            {
                DetailStatusText.Text = "Informe minutos maiores que zero.";
                return;
            }

            long secs = (long)Math.Round(mins * 60);
            _playtime.AddManualSession(_selectedDetailGame, secs, DetailManualNoteBox.Text);
            DetailManualNoteBox.Text = string.Empty;
            DetailManualSessionPanel.Visibility = Visibility.Collapsed;
            DetailStatusText.Text = $"Sessão manual adicionada ({PlaySessionRecord.FormatDuration(secs)}).";
            RenderGameDetailsContent();
        }

        private void OnCloseGameDetailsClick(object sender, RoutedEventArgs e) => CloseGameDetailsModal();
        private void OnGameDetailsBackdropClick(object sender, MouseButtonEventArgs e) => CloseGameDetailsModal();

        // ==============================
        // Navegação pelo controle
        // ==============================
        public void HandleGamepadB()
        {
            _lastInputModality = InputModality.Gamepad;
            if (_isVirtualKeyboardOpen)
            {
                CloseVirtualKeyboard(restoreOriginal: false);
                return;
            }

            if (_focusedModalControl is ComboBox openCombo && openCombo.IsDropDownOpen)
            {
                openCombo.IsDropDownOpen = false;
                return;
            }

            if (Keyboard.FocusedElement is TextBox)
            {
                Keyboard.ClearFocus();
                Focus();
                return;
            }

            HideOverlay();
        }

        public void HandleGamepadStart()
        {
            _lastInputModality = InputModality.Gamepad;
            if (_isVirtualKeyboardOpen)
            {
                CloseVirtualKeyboard(restoreOriginal: false);
            }
        }

        private List<FrameworkElement> GetTopBarFocusableButtons()
        {
            var list = new List<FrameworkElement>();
            FrameworkElement[] candidates =
            {
                VersionBadgeButton,
                PrivilegeBadgeButton,
                ProfileCycleButton,
                PauseActiveButton,
                HistoryButton,
                SettingsButton,
                AboutButton,
                HibernateButton,
                CloseOverlayButton
            };
            foreach (var el in candidates)
            {
                if (el == PrivilegeBadgeButton && _hasDebugPrivilege)
                    continue;
                if (el.Visibility == Visibility.Visible && el.IsEnabled)
                    list.Add(el);
            }
            return list;
        }

        private List<FrameworkElement> GetLibraryToolbarFocusableElements()
        {
            var list = new List<FrameworkElement>();
            foreach (UIElement child in StoreTabsPanel.Children)
            {
                if (child is Button btn && btn.Visibility == Visibility.Visible && btn.IsEnabled)
                    list.Add(btn);
            }
            if (SearchBoxBorder.Visibility == Visibility.Visible)
                list.Add(SearchBoxBorder);
            if (ViewModeButton.Visibility == Visibility.Visible && ViewModeButton.IsEnabled)
                list.Add(ViewModeButton);
            if (SortModeButton.Visibility == Visibility.Visible && SortModeButton.IsEnabled)
                list.Add(SortModeButton);
            if (RescanLibraryButton.Visibility == Visibility.Visible && RescanLibraryButton.IsEnabled)
                list.Add(RescanLibraryButton);
            return list;
        }

        private void ApplyFocusGlow(FrameworkElement? element, bool focused)
        {
            if (element == null)
                return;

            if (focused)
            {
                if (element is Control ctrl)
                {
                    if (!_savedBorders.ContainsKey(element))
                        _savedBorders[element] = (ctrl.BorderBrush, ctrl.BorderThickness);
                    ctrl.BorderBrush = new SolidColorBrush(Color.FromRgb(56, 189, 248));
                    ctrl.BorderThickness = new Thickness(Math.Max(2, ctrl.BorderThickness.Left));
                }
                else if (element is Border bd)
                {
                    if (!_savedBorders.ContainsKey(element))
                        _savedBorders[element] = (bd.BorderBrush, bd.BorderThickness);
                    bd.BorderBrush = new SolidColorBrush(Color.FromRgb(56, 189, 248));
                    bd.BorderThickness = new Thickness(2.5);
                }

                element.Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = Color.FromRgb(56, 189, 248),
                    BlurRadius = 16,
                    ShadowDepth = 0,
                    Opacity = 0.72
                };
                element.BringIntoView();
            }
            else
            {
                if (_savedBorders.TryGetValue(element, out var orig))
                {
                    if (element is Control ctrl)
                    {
                        ctrl.BorderBrush = orig.Brush;
                        ctrl.BorderThickness = orig.Thickness;
                    }
                    else if (element is Border bd)
                    {
                        bd.BorderBrush = orig.Brush;
                        bd.BorderThickness = orig.Thickness;
                    }
                    _savedBorders.Remove(element);
                }
                element.Effect = null;
            }
        }

        private void ClearAllDashboardGlows()
        {
            foreach (var el in _savedBorders.Keys.ToList())
                ApplyFocusGlow(el, false);
        }

        private void RefreshDashboardZoneHighlights()
        {
            ClearAllDashboardGlows();
            _focusInSlots = _dashZone == DashboardZone.Slots;

            if (_dashZone == DashboardZone.TopBar)
            {
                var top = GetTopBarFocusableButtons();
                if (top.Count > 0)
                {
                    _topBarIndex = Math.Clamp(_topBarIndex, 0, top.Count - 1);
                    ApplyFocusGlow(top[_topBarIndex], true);
                }
            }
            else if (_dashZone == DashboardZone.LibraryToolbar)
            {
                var tool = GetLibraryToolbarFocusableElements();
                if (tool.Count > 0)
                {
                    _toolbarIndex = Math.Clamp(_toolbarIndex, 0, tool.Count - 1);
                    ApplyFocusGlow(tool[_toolbarIndex], true);
                }
            }
        }

        private FrameworkElement? GetActiveModalRoot()
        {
            if (_isSlotConfirmOpen) return SlotConfirmCardBorder;
            if (_isGameDetailsOpen) return GameDetailsCardBorder;
            if (_isSettingsOpen) return SettingsCardBorder;
            if (_isHistoryOpen) return HistoryCardBorder;
            if (_isAboutOpen) return AboutCardBorder;
            return null;
        }

        private static List<FrameworkElement> CollectInteractiveControls(DependencyObject root)
        {
            var result = new List<FrameworkElement>();
            (root as UIElement)?.UpdateLayout();
            WalkControls(root, result);
            return result;
        }

        private static void WalkControls(DependencyObject node, List<FrameworkElement> result)
        {
            if (node is UIElement u && u.Visibility != Visibility.Visible)
                return;

            int count = VisualTreeHelper.GetChildrenCount(node);
            for (int i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(node, i);
                if (child is UIElement el && (el.Visibility != Visibility.Visible || !el.IsEnabled))
                    continue;

                if (child is Button btn)
                {
                    if (!string.Equals(btn.Content as string, "ⓘ", StringComparison.Ordinal))
                        result.Add(btn);
                    continue;
                }
                if (child is CheckBox cb)
                {
                    result.Add(cb);
                    continue;
                }
                if (child is ComboBox combo)
                {
                    result.Add(combo);
                    continue;
                }
                if (child is TextBox tb)
                {
                    result.Add(tb);
                    continue;
                }

                WalkControls(child, result);
            }
        }

        private void SetModalFocusedControl(FrameworkElement? target)
        {
            if (_focusedModalControl != null && _focusedModalControl != target)
                ApplyFocusGlow(_focusedModalControl, false);

            _focusedModalControl = target;
            if (target == null)
                return;

            ApplyFocusGlow(target, true);

            if (_isSettingsOpen)
            {
                string? helpTag = target.Tag as string;
                if (string.IsNullOrWhiteSpace(helpTag) && target.Parent is FrameworkElement parentFe)
                    helpTag = parentFe.Tag as string;

                if (!string.IsNullOrWhiteSpace(helpTag) && helpTag.Contains('|'))
                    ShowHelpPopover(target, helpTag, pin: false);
                else
                    HideHelpPopover();
            }
        }

        private void MoveModalFocus(GamepadDirection dir)
        {
            var root = GetActiveModalRoot();
            if (root == null)
                return;

            if (_focusedModalControl is ComboBox openCombo && openCombo.IsDropDownOpen)
            {
                if (dir == GamepadDirection.Up && openCombo.SelectedIndex > 0)
                    openCombo.SelectedIndex--;
                else if (dir == GamepadDirection.Down && openCombo.SelectedIndex < openCombo.Items.Count - 1)
                    openCombo.SelectedIndex++;
                return;
            }

            var items = CollectInteractiveControls(root);
            if (items.Count == 0)
                return;

            if (_focusedModalControl == null || !items.Contains(_focusedModalControl))
            {
                SetModalFocusedControl(items[0]);
                return;
            }

            int idx = items.IndexOf(_focusedModalControl);
            Point curPos = _focusedModalControl.TranslatePoint(
                new Point(_focusedModalControl.ActualWidth / 2.0, _focusedModalControl.ActualHeight / 2.0), root);
            double curTop = _focusedModalControl.TranslatePoint(new Point(0, 0), root).Y;
            double curBottom = curTop + _focusedModalControl.ActualHeight;

            FrameworkElement? best = null;
            double bestScore = double.MaxValue;

            if (dir is GamepadDirection.Left or GamepadDirection.Right)
            {
                double band = Math.Max(26, _focusedModalControl.ActualHeight * 0.75);
                foreach (var cand in items)
                {
                    if (cand == _focusedModalControl) continue;
                    Point cp = cand.TranslatePoint(new Point(cand.ActualWidth / 2.0, cand.ActualHeight / 2.0), root);
                    if (Math.Abs(cp.Y - curPos.Y) > band) continue;
                    if (dir == GamepadDirection.Left && cp.X >= curPos.X - 4) continue;
                    if (dir == GamepadDirection.Right && cp.X <= curPos.X + 4) continue;
                    double dx = Math.Abs(cp.X - curPos.X);
                    if (dx < bestScore)
                    {
                        bestScore = dx;
                        best = cand;
                    }
                }
                if (best == null)
                {
                    int next = dir == GamepadDirection.Left ? Math.Max(0, idx - 1) : Math.Min(items.Count - 1, idx + 1);
                    best = items[next];
                }
            }
            else
            {
                foreach (var cand in items)
                {
                    if (cand == _focusedModalControl) continue;
                    Point cp = cand.TranslatePoint(new Point(cand.ActualWidth / 2.0, cand.ActualHeight / 2.0), root);
                    if (dir == GamepadDirection.Up && cp.Y >= curTop + 2) continue;
                    if (dir == GamepadDirection.Down && cp.Y <= curBottom - 2) continue;
                    double dy = Math.Abs(cp.Y - curPos.Y);
                    double dx = Math.Abs(cp.X - curPos.X);
                    double score = (dy * 2.2) + (dx * 0.45);
                    if (score < bestScore)
                    {
                        bestScore = score;
                        best = cand;
                    }
                }
                if (best == null)
                {
                    int next = dir == GamepadDirection.Up ? Math.Max(0, idx - 1) : Math.Min(items.Count - 1, idx + 1);
                    best = items[next];
                }
            }

            SetModalFocusedControl(best);
        }

        private void ActivateModalFocusedControl()
        {
            var root = GetActiveModalRoot();
            if (root == null)
                return;

            var items = CollectInteractiveControls(root);
            if (items.Count == 0)
                return;

            if (_focusedModalControl == null || !items.Contains(_focusedModalControl))
            {
                SetModalFocusedControl(items[0]);
                return;
            }

            if (_focusedModalControl is ComboBox combo)
            {
                combo.IsDropDownOpen = !combo.IsDropDownOpen;
                return;
            }

            if (_focusedModalControl is CheckBox cb)
            {
                cb.IsChecked = !(cb.IsChecked == true);
                return;
            }

            if (_focusedModalControl is TextBox tb)
            {
                if (_isExecutingGamepadAction || _lastInputModality is InputModality.Gamepad or InputModality.Touch)
                {
                    OpenVirtualKeyboard(tb, ResolveFieldLabelForTextBox(tb));
                }
                else
                {
                    tb.Focus();
                    Keyboard.Focus(tb);
                    tb.CaretIndex = tb.Text.Length;
                }
                return;
            }

            if (_focusedModalControl is Button btn)
            {
                int prevIdx = items.IndexOf(btn);
                Panel? parentPanel = btn.Parent as Panel;
                btn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

                if (GetActiveModalRoot() == root)
                {
                    Dispatcher.BeginInvoke(() =>
                    {
                        var rebuilt = CollectInteractiveControls(root);
                        if (rebuilt.Count == 0) return;
                        if (parentPanel != null && parentPanel.Children.Count > 0)
                        {
                            var samePanelBtns = rebuilt.Where(r => r.Parent == parentPanel).ToList();
                            if (samePanelBtns.Count > 0)
                            {
                                SetModalFocusedControl(samePanelBtns[0]);
                                return;
                            }
                        }
                        SetModalFocusedControl(rebuilt[Math.Clamp(prevIdx, 0, rebuilt.Count - 1)]);
                    }, System.Windows.Threading.DispatcherPriority.Loaded);
                }
            }
        }

        private void PushDashboardFocus()
        {
            _focusReturnStack.Push((_dashZone, _topBarIndex, _selectedSlotIndex, _toolbarIndex, _selectedGameIndex));
        }

        private void PopDashboardFocus()
        {
            if (_focusedModalControl != null)
            {
                ApplyFocusGlow(_focusedModalControl, false);
                _focusedModalControl = null;
            }

            if (_focusReturnStack.Count > 0)
            {
                var st = _focusReturnStack.Pop();
                _dashZone = st.Zone;
                _topBarIndex = st.TopIdx;
                _selectedSlotIndex = st.SlotIdx;
                _toolbarIndex = st.ToolIdx;
                _selectedGameIndex = st.GameIdx;
                _focusInSlots = _dashZone == DashboardZone.Slots;
            }
            RenderSlots();
            RenderLibraryCards();
            RefreshDashboardZoneHighlights();
        }

        public void HandleGamepadDirection(GamepadDirection dir)
        {
            _lastInputModality = InputModality.Gamepad;
            if (_isVirtualKeyboardOpen)
            {
                MoveVirtualKeyboardFocus(dir);
                return;
            }

            if (_isCustomAlertOpen)
            {
                bool hasSecondary = CustomAlertSecondaryButton.Visibility == Visibility.Visible;
                if (dir == GamepadDirection.Left)
                {
                    if (_customAlertFocusedIndex == 2)
                        _customAlertFocusedIndex = hasSecondary ? 1 : 0;
                    else if (_customAlertFocusedIndex == 1)
                        _customAlertFocusedIndex = 0;
                }
                else if (dir == GamepadDirection.Right)
                {
                    if (_customAlertFocusedIndex == 0)
                        _customAlertFocusedIndex = hasSecondary ? 1 : 2;
                    else if (_customAlertFocusedIndex == 1)
                        _customAlertFocusedIndex = 2;
                }
                UpdateCustomAlertButtonHighlight();
                return;
            }

            if (_isSettingsOpen || _isAboutOpen || _isGameDetailsOpen || _isSlotConfirmOpen || _isHistoryOpen)
            {
                MoveModalFocus(dir);
                return;
            }

            if (_dashZone == DashboardZone.TopBar)
            {
                var top = GetTopBarFocusableButtons();
                if (dir == GamepadDirection.Left)
                    _topBarIndex = Math.Max(0, _topBarIndex - 1);
                else if (dir == GamepadDirection.Right)
                    _topBarIndex = Math.Min(Math.Max(0, top.Count - 1), _topBarIndex + 1);
                else if (dir == GamepadDirection.Down)
                    _dashZone = DashboardZone.Slots;
                RefreshDashboardZoneHighlights();
                RenderSlots();
                return;
            }

            if (_dashZone == DashboardZone.LibraryToolbar)
            {
                var tool = GetLibraryToolbarFocusableElements();
                if (dir == GamepadDirection.Left)
                    _toolbarIndex = Math.Max(0, _toolbarIndex - 1);
                else if (dir == GamepadDirection.Right)
                    _toolbarIndex = Math.Min(Math.Max(0, tool.Count - 1), _toolbarIndex + 1);
                else if (dir == GamepadDirection.Up)
                    _dashZone = DashboardZone.Slots;
                else if (dir == GamepadDirection.Down && _filteredGames.Count > 0)
                    _dashZone = DashboardZone.LibraryItems;
                RefreshDashboardZoneHighlights();
                RenderSlots();
                RenderLibraryCards();
                return;
            }

            if (_dashZone == DashboardZone.Slots)
            {
                switch (dir)
                {
                    case GamepadDirection.Left:
                        _selectedSlotIndex = Math.Max(0, _selectedSlotIndex - 1);
                        RenderSlots();
                        break;
                    case GamepadDirection.Right:
                        _selectedSlotIndex = Math.Min(Math.Max(0, _renderedSlotNumbers.Count - 1), _selectedSlotIndex + 1);
                        RenderSlots();
                        break;
                    case GamepadDirection.Up:
                        _dashZone = DashboardZone.TopBar;
                        RefreshDashboardZoneHighlights();
                        RenderSlots();
                        break;
                    case GamepadDirection.Down:
                        _dashZone = DashboardZone.LibraryToolbar;
                        RefreshDashboardZoneHighlights();
                        RenderSlots();
                        break;
                }
            }
            else if (string.Equals(_settings.LibraryViewMode, "List", StringComparison.OrdinalIgnoreCase))
            {
                switch (dir)
                {
                    case GamepadDirection.Left:
                        _selectedGameIndex = Math.Max(0, _selectedGameIndex - 5);
                        break;
                    case GamepadDirection.Right:
                        _selectedGameIndex = Math.Min(Math.Max(0, _filteredGames.Count - 1), _selectedGameIndex + 5);
                        break;
                    case GamepadDirection.Up:
                        if (_selectedGameIndex == 0)
                        {
                            _dashZone = DashboardZone.LibraryToolbar;
                            RefreshDashboardZoneHighlights();
                        }
                        else
                        {
                            _selectedGameIndex--;
                        }
                        break;
                    case GamepadDirection.Down:
                        _selectedGameIndex = Math.Min(Math.Max(0, _filteredGames.Count - 1), _selectedGameIndex + 1);
                        break;
                }
                RenderLibraryCards();
            }
            else
            {
                bool isCompactMode = string.Equals(_settings.LibraryViewMode, "Compact", StringComparison.OrdinalIgnoreCase);
                double stride = isCompactMode
                    ? (_isCompactLayout ? 102 : 122)
                    : (_isCompactLayout ? 146 : 176);
                int cols = Math.Max(1, (int)(LibraryWrapPanel.ActualWidth / stride));
                switch (dir)
                {
                    case GamepadDirection.Left:
                        _selectedGameIndex = Math.Max(0, _selectedGameIndex - 1);
                        break;
                    case GamepadDirection.Right:
                        _selectedGameIndex = Math.Min(Math.Max(0, _filteredGames.Count - 1), _selectedGameIndex + 1);
                        break;
                    case GamepadDirection.Up:
                        if (_selectedGameIndex < cols)
                        {
                            _dashZone = DashboardZone.LibraryToolbar;
                            RefreshDashboardZoneHighlights();
                        }
                        else
                        {
                            _selectedGameIndex -= cols;
                        }
                        break;
                    case GamepadDirection.Down:
                        _selectedGameIndex = Math.Min(Math.Max(0, _filteredGames.Count - 1), _selectedGameIndex + cols);
                        break;
                }

                RenderLibraryCards();
            }
        }

        public async void HandleGamepadA()
        {
            _lastInputModality = InputModality.Gamepad;
            _isExecutingGamepadAction = true;
            try
            {
                if (_isVirtualKeyboardOpen)
                {
                    ActivateVirtualKeyboardFocusedKey();
                    return;
                }

                if (_isCustomAlertOpen)
            {
                var res = _customAlertFocusedIndex switch
                {
                    0 => CustomAlertResult.Cancel,
                    1 => CustomAlertResult.Secondary,
                    _ => CustomAlertResult.Primary
                };
                ResolveCustomAlert(res);
                return;
            }

            if (_isSettingsOpen || _isAboutOpen || _isGameDetailsOpen || _isSlotConfirmOpen || _isHistoryOpen)
            {
                ActivateModalFocusedControl();
                return;
            }

            if (_dashZone == DashboardZone.TopBar)
            {
                var top = GetTopBarFocusableButtons();
                if (_topBarIndex >= 0 && _topBarIndex < top.Count && top[_topBarIndex] is Button btn)
                {
                    btn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                return;
            }

            if (_dashZone == DashboardZone.LibraryToolbar)
            {
                var tool = GetLibraryToolbarFocusableElements();
                if (_toolbarIndex >= 0 && _toolbarIndex < tool.Count)
                {
                    var el = tool[_toolbarIndex];
                    if (el == SearchBoxBorder)
                    {
                        OpenVirtualKeyboard(SearchBox, Loc.Pick("Buscar jogo", "Search game"));
                    }
                    else if (el is Button btn)
                    {
                        btn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        RefreshDashboardZoneHighlights();
                    }
                }
                return;
            }

            if (_dashZone == DashboardZone.Slots)
            {
                int slotNum = (_selectedSlotIndex >= 0 && _selectedSlotIndex < _renderedSlotNumbers.Count)
                    ? _renderedSlotNumbers[_selectedSlotIndex]
                    : 1;
                var slot = _manager.Slots.FirstOrDefault(s => s.SlotNumber == slotNum);
                if (slot != null)
                    OpenSlotConfirmModal(slot);
                else
                    await PauseActiveAsync(slotNum);
            }
            else if (_selectedGameIndex >= 0 && _selectedGameIndex < _filteredGames.Count)
            {
                OpenGameDetailsModal(_filteredGames[_selectedGameIndex]);
            }
            }
            finally
            {
                _isExecutingGamepadAction = false;
            }
        }

        public async void HandleGamepadX()
        {
            _lastInputModality = InputModality.Gamepad;
            if (_isVirtualKeyboardOpen)
            {
                ExecuteVirtualKey(new VirtualKeyDef { Kind = VirtualKeyKind.Backspace });
                return;
            }

            if (_isCustomAlertOpen)
                return;

            if (_isSlotConfirmOpen && _pendingConfirmSlot != null && _canSwapInSlotConfirm)
            {
                int pendingSlotNum = _pendingConfirmSlot.SlotNumber;
                IntPtr swapHwnd = _pendingSwapTargetHwnd;
                await ExecuteConfirmedSlotResumeAsync(pendingSlotNum, allowSwapWithActive: true, explicitSwapHwnd: swapHwnd);
                return;
            }

            if (_isSettingsOpen || _isHistoryOpen || _isAboutOpen || _isSlotConfirmOpen)
                return;

            if (_isGameDetailsOpen)
            {
                OnDetailPinClick(this, new RoutedEventArgs());
                return;
            }

            await PauseActiveAsync();
        }

        public void HandleGamepadY()
        {
            _lastInputModality = InputModality.Gamepad;
            if (_isVirtualKeyboardOpen)
            {
                if (!_vkIsNumeric)
                    ExecuteVirtualKey(new VirtualKeyDef { Kind = VirtualKeyKind.Space });
                return;
            }

            if (_isSettingsOpen || _isAboutOpen || _isGameDetailsOpen || _isSlotConfirmOpen)
                return;

            if (_isHistoryOpen)
            {
                if (_selectedHistoryIndex >= 0 && _selectedHistoryIndex < _historySessions.Count)
                {
                    DeleteHistorySessionWithGuard(_historySessions[_selectedHistoryIndex]);
                }
                return;
            }

            if (!_focusInSlots)
                return;

            int slotNum = (_selectedSlotIndex >= 0 && _selectedSlotIndex < _renderedSlotNumbers.Count)
                ? _renderedSlotNumbers[_selectedSlotIndex]
                : 1;
            var res = _manager.TerminateSlot(slotNum);
            RefreshAll(res.Message);
        }

        public void HandleGamepadTab(int delta)
        {
            _lastInputModality = InputModality.Gamepad;
            if (_isVirtualKeyboardOpen)
            {
                if (!_vkIsNumeric)
                    ExecuteVirtualKey(new VirtualKeyDef { Kind = VirtualKeyKind.Shift });
                return;
            }

            if (_isSettingsOpen || _isHistoryOpen || _isAboutOpen || _isGameDetailsOpen || _isSlotConfirmOpen || _storeTabs.Count == 0)
                return;

            int idx = _storeTabs.FindIndex(t => string.Equals(t.Key, _selectedTabKey, StringComparison.OrdinalIgnoreCase));
            if (idx < 0)
                idx = 0;

            idx = (idx + delta + _storeTabs.Count) % _storeTabs.Count;
            _selectedTabKey = _storeTabs[idx].Key;
            _selectedGameIndex = 0;
            RenderStoreTabs();
            ApplyLibraryFilter();
            if (idx >= 0 && idx < StoreTabsPanel.Children.Count &&
                StoreTabsPanel.Children[idx] is FrameworkElement fe)
            {
                fe.BringIntoView();
            }
        }

        public async System.Threading.Tasks.Task RequestPauseWithValidationAsync(
            TrackedWindowInfo? target,
            int? preferredSlotNumber = null)
        {
            if (_manager.IsBusy)
            {
                StatusText.Text = "Aguarde a operação anterior terminar...";
                return;
            }

            var active = target ?? _manager.GetPausableActiveGame();
            if (active == null)
            {
                StatusText.Text = preferredSlotNumber.HasValue
                    ? $"Slot {preferredSlotNumber.Value} está vazio — nenhum jogo em execução no momento para salvar nele."
                    : "Nenhum jogo em execução atrás do menu para pausar.";
                return;
            }

            var confidence = _manager.ClassifyWindowConfidence(active);
            if (confidence == GameConfidence.Blocked)
            {
                StatusText.Text = Loc.Format("'{0}' está na lista de apps de desktop ignorados.", "'{0}' is in the ignored desktop apps list.", active.ProcessName);
                return;
            }

            if (confidence == GameConfidence.Unconfirmed)
            {
                if (!IsVisible)
                    PrepareAndShow();

                var choice = await ShowCustomAlertAsync(
                    Loc.Pick("JANELA NÃO RECONHECIDA COMO JOGO", "UNRECOGNIZED APPLICATION"),
                    Loc.Format("Pausar '{0}'?", "Pause '{0}'?", active.WindowTitle),
                    Loc.Format(
                        "O processo '{0}.exe' não foi identificado na sua biblioteca de jogos ou emuladores.\nDeseja congelá-lo mesmo assim?",
                        "Process '{0}.exe' was not recognized in your games or emulators library.\nDo you want to freeze it anyway?",
                        active.ProcessName),
                    primaryText: Loc.Pick("Pausar e Fixar como Jogo", "Pause & Pin as Game"),
                    cancelText: Loc.Pick("Cancelar", "Cancel"),
                    secondaryText: Loc.Pick("Pausar esta vez", "Pause once"),
                    isWarning: true);

                if (choice == CustomAlertResult.Cancel)
                    return;

                if (choice == CustomAlertResult.Primary && !string.IsNullOrWhiteSpace(active.ExecutablePath))
                {
                    if (!_settings.PinnedGames.Any(g => string.Equals(g.ExecutablePath, active.ExecutablePath, StringComparison.OrdinalIgnoreCase)))
                    {
                        _settings.PinnedGames.Add(new InstalledGame
                        {
                            Id = $"pin:{active.ProcessName}",
                            Name = active.WindowTitle,
                            Store = active.StoreName == "PC" ? "Fixado" : active.StoreName,
                            LaunchTarget = active.ExecutablePath,
                            ExecutablePath = active.ExecutablePath,
                            WorkingDirectory = Path.GetDirectoryName(active.ExecutablePath) ?? string.Empty,
                            InstallLocation = Path.GetDirectoryName(active.ExecutablePath) ?? string.Empty,
                            IsPinned = true
                        });
                        _settings.Save();
                        ReloadLibrary();
                    }
                }
            }

            StatusText.Text = preferredSlotNumber.HasValue
                ? $"Salvando '{active.WindowTitle}' no Slot {preferredSlotNumber.Value}..."
                : $"Pausando '{active.WindowTitle}' e movendo RAM para SSD...";
            var result = await _manager.PauseWindowAsync(active.WindowHandle, preferredSlotNumber: preferredSlotNumber);
            string extra = string.Empty;
            if (result.Success && result.Slot != null && GamePausedHook != null)
            {
                extra = GamePausedHook.Invoke(result.Slot);
            }
            string fullMsg = string.IsNullOrWhiteSpace(extra) ? result.Message : $"{result.Message} {extra}";
            RefreshAll(fullMsg);
        }

        private async System.Threading.Tasks.Task PauseActiveAsync(int? preferredSlotNumber = null)
        {
            await RequestPauseWithValidationAsync(null, preferredSlotNumber);
        }

        private async void OnPauseActiveClick(object sender, RoutedEventArgs e) => await PauseActiveAsync();

        private void OnPinActiveClick(object sender, RoutedEventArgs e)
        {
            var active = _manager.LastActiveGameWindow;
            if (active == null || string.IsNullOrWhiteSpace(active.ExecutablePath))
            {
                StatusText.Text = "Não foi possível obter o executável do jogo ativo para fixar.";
                return;
            }

            if (_settings.PinnedGames.Any(g => string.Equals(g.ExecutablePath, active.ExecutablePath, StringComparison.OrdinalIgnoreCase)))
            {
                StatusText.Text = $"'{active.WindowTitle}' já está fixado na biblioteca.";
                return;
            }

            _settings.PinnedGames.Add(new InstalledGame
            {
                Id = $"pin:{active.ProcessName}",
                Name = active.WindowTitle,
                Store = active.StoreName == "PC" ? "Fixado" : active.StoreName,
                LaunchTarget = active.ExecutablePath,
                ExecutablePath = active.ExecutablePath,
                WorkingDirectory = Path.GetDirectoryName(active.ExecutablePath) ?? string.Empty,
                InstallLocation = Path.GetDirectoryName(active.ExecutablePath) ?? string.Empty,
                IsPinned = true
            });
            _settings.Save();
            ReloadLibrary();
            StatusText.Text = $"'{active.WindowTitle}' fixado na biblioteca!";
        }

        private void OnCycleProfileClick(object sender, RoutedEventArgs e)
        {
            _settings.ControlProfile = DevicePromptHelper.CycleProfileSetting(_settings.ControlProfile);
            _settings.Save();
            UpdatePrompts();
            RenderSlots();
            StatusText.Text = $"Perfil alterado para: {_currentPrompts.ProfileBadge}";
        }

        private void OnOptionsChanged(object sender, RoutedEventArgs e)
        {
            if (_initializingOptions)
                return;

            _settings.HideSteamUtilities = HideUtilitiesCheck.IsChecked == true;
            _settings.SwapConfirmCancelButtons = SwapButtonsCheck.IsChecked == true;
            _settings.CloseSteamWhenPaused = CloseSteamCheck.IsChecked == true;
            _settings.AutoRestoreKeyboardLayout = AutoRestoreKeyboardCheck.IsChecked == true;
            _settings.AutoPauseOnRdpConnect = AutoPauseRdpCheck.IsChecked == true;
            _settings.FetchCoversFromWeb = FetchCoversWebCheck.IsChecked == true;
            _settings.CheckUpdatesOnStartup = CheckUpdatesStartupCheck.IsChecked == true;
            _settings.SendCrashReports = SendCrashReportsCheck.IsChecked == true;
            _settings.Save();
            SwapButtonsChanged?.Invoke(_settings.SwapConfirmCancelButtons);
            UpdatePrompts();
            RenderSlots();
            RenderStoreTabs();
            ApplyLibraryFilter();
        }

        private static bool IsInsideInfoButton(DependencyObject? source)
        {
            DependencyObject? current = source;
            while (current != null)
            {
                if (current is Button btn && string.Equals(btn.Content as string, "ⓘ", StringComparison.Ordinal))
                    return true;
                current = VisualTreeHelper.GetParent(current);
            }
            return false;
        }

        private void ShowHelpPopover(FrameworkElement anchor, string rawTag, bool pin)
        {
            if (string.IsNullOrWhiteSpace(rawTag))
                return;

            int sep = rawTag.IndexOf('|');
            string title = sep >= 0 ? rawTag.Substring(0, sep).Trim() : "Informação";
            string body = sep >= 0 ? rawTag.Substring(sep + 1).Trim() : rawTag.Trim();

            HelpPopoverTitleText.Text = title;
            HelpPopoverBodyText.Text = body;

            HelpPopoverBorder.Measure(new Size(350, double.PositiveInfinity));
            Size desired = HelpPopoverBorder.DesiredSize;

            Point rel;
            try
            {
                rel = anchor.TranslatePoint(new Point(0, 0), MainRootGrid);
            }
            catch
            {
                return;
            }

            double maxW = Math.Max(360, MainRootGrid.ActualWidth);
            double left = anchor.ActualWidth > 260
                ? rel.X
                : rel.X + (anchor.ActualWidth / 2.0) - (desired.Width / 2.0);
            left = Math.Clamp(left, 8, Math.Max(8, maxW - desired.Width - 8));

            double top = rel.Y - desired.Height - 8;
            if (top < 8)
                top = rel.Y + anchor.ActualHeight + 8;

            Canvas.SetLeft(HelpPopoverBorder, left);
            Canvas.SetTop(HelpPopoverBorder, top);
            HelpPopoverCanvas.Visibility = Visibility.Visible;

            _popoverAnchor = anchor;
            _isPopoverPinned = pin;
        }

        private void HideHelpPopover()
        {
            HelpPopoverCanvas.Visibility = Visibility.Collapsed;
            _popoverAnchor = null;
            _isPopoverPinned = false;
        }

        private void OnHelpTargetMouseEnter(object sender, MouseEventArgs e)
        {
            if (_isPopoverPinned)
                return;

            if (sender is FrameworkElement fe && fe.Tag is string tag && !string.IsNullOrWhiteSpace(tag))
            {
                ShowHelpPopover(fe, tag, pin: false);
            }
        }

        private void OnHelpTargetMouseLeave(object sender, MouseEventArgs e)
        {
            if (!_isPopoverPinned)
            {
                HideHelpPopover();
            }
        }

        private void OnInfoButtonClick(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if (sender is not FrameworkElement fe || fe.Tag is not string tag || string.IsNullOrWhiteSpace(tag))
                return;

            if (_isPopoverPinned && ReferenceEquals(_popoverAnchor, fe))
            {
                HideHelpPopover();
                return;
            }

            ShowHelpPopover(fe, tag, pin: true);
        }

        private void OnSaveSteamGridDbKeyClick(object sender, RoutedEventArgs e)
        {
            _settings.SteamGridDbApiKey = (SteamGridDbKeyBox.Text ?? string.Empty).Trim();
            _settings.Save();
            string msg = string.IsNullOrWhiteSpace(_settings.SteamGridDbApiKey)
                ? "Chave do SteamGridDB removida. O app continuará usando Steam pública e GOG."
                : "Chave do SteamGridDB salva localmente em .\\data\\settings.json.";
            StatusText.Text = msg;
            if (sender is FrameworkElement fe)
                ShowHelpPopover(fe, $"Concluído|{msg}", pin: true);
            StartBackgroundWebCoverFetch();
        }

        // ==============================
        // Modal: Opções & Sistema
        // ==============================
        public void OpenSettingsModal()
        {
            PushDashboardFocus();
            _isAboutOpen = false;
            _isGameDetailsOpen = false;
            _isHistoryOpen = false;
            AboutModal.Visibility = Visibility.Collapsed;
            GameDetailsModal.Visibility = Visibility.Collapsed;
            SessionHistoryModal.Visibility = Visibility.Collapsed;

            _isSettingsOpen = true;
            RenderLanguageButtons();
            RenderProfileButtons();
            RenderSlotsLimitButtons();
            RenderCustomFoldersList();
            UpdatePrompts();
            SettingsModal.Visibility = Visibility.Visible;
        }

        private void RenderSlotsLimitButtons()
        {
            SlotsLimitButtonsPanel.Children.Clear();
            var options = new (int Value, string Label, string Tip)[]
            {
                (1, "1", Loc.Pick("Limite de slots|Mantém 1 único slot largo de descanso.", "Slot limit|Keep 1 wide rest slot.")),
                (2, "2", Loc.Pick("Limite de slots|Mantém 2 slots lado a lado.", "Slot limit|Keep 2 side-by-side slots.")),
                (3, Loc.Pick("3 (Padrão)", "3 (Default)"), Loc.Pick("Limite de slots|Mantém 3 slots lado a lado no topo.", "Slot limit|Keep 3 side-by-side slots at the top.")),
                (4, "4", Loc.Pick("Limite de slots|Usa carrossel horizontal para 4 slots.", "Slot limit|Uses horizontal carousel for 4 slots.")),
                (5, "5", Loc.Pick("Limite de slots|Usa carrossel horizontal para 5 slots.", "Slot limit|Uses horizontal carousel for 5 slots.")),
                (6, "6", Loc.Pick("Limite de slots|Usa carrossel horizontal para 6 slots.", "Slot limit|Uses horizontal carousel for 6 slots.")),
                (0, Loc.Pick("∞ Sem limite", "∞ Unlimited"), Loc.Pick("Modo sem limite (∞)|Exibe apenas jogos pausados + 1 card '+ Novo slot', protegido pelo limite de memória virtual do Windows.", "Unlimited mode (∞)|Shows only paused games + 1 '+ New slot' card, guarded by Windows commit memory limit."))
            };

            foreach (var (val, label, tip) in options)
            {
                bool active = _settings.MaxSlots == val;
                int captured = val;
                var btn = new Button
                {
                    Content = label,
                    Style = (Style)FindResource(active ? "PrimaryButtonStyle" : "ActionButtonStyle"),
                    Margin = new Thickness(0, 0, 8, 6),
                    Padding = new Thickness(12, 6, 12, 6),
                    Tag = tip
                };
                btn.MouseEnter += OnHelpTargetMouseEnter;
                btn.MouseLeave += OnHelpTargetMouseLeave;
                btn.Click += (_, __) =>
                {
                    _settings.MaxSlots = captured;
                    _settings.Save();
                    RenderSlotsLimitButtons();
                    RenderSlots();
                    UpdatePrompts();
                };
                SlotsLimitButtonsPanel.Children.Add(btn);
            }
        }

        private void OnCycleViewModeClick(object sender, RoutedEventArgs e)
        {
            _settings.LibraryViewMode = _settings.LibraryViewMode switch
            {
                "Grid" => "Compact",
                "Compact" => "List",
                _ => "Grid"
            };
            _settings.Save();
            UpdateViewModeButtonText();
            RenderLibraryCards();
        }

        private void UpdateViewModeButtonText()
        {
            ViewModeButton.Content = _settings.LibraryViewMode switch
            {
                "Compact" => Loc.Pick("Vista: Compacto", "View: Compact"),
                "List" => Loc.Pick("Vista: Lista", "View: List"),
                _ => Loc.Pick("Vista: Capas", "View: Covers")
            };
        }

        private void CloseSettingsModal()
        {
            HideHelpPopover();
            _isSettingsOpen = false;
            SettingsModal.Visibility = Visibility.Collapsed;
            RefreshAll();
            PopDashboardFocus();
        }

        private void RenderProfileButtons()
        {
            ProfileButtonsPanel.Children.Clear();
            var options = new (string Value, string Label)[]
            {
                ("Auto", "Auto"),
                ("Switch", "Nintendo Switch"),
                ("Xbox", "Xbox"),
                ("PlayStation", "PlayStation"),
                ("Keyboard", "Teclado")
            };

            foreach (var (val, label) in options)
            {
                bool active = string.Equals(_settings.ControlProfile, val, StringComparison.OrdinalIgnoreCase);
                string captured = val;
                var btn = new Button
                {
                    Content = label,
                    Style = (Style)FindResource(active ? "PrimaryButtonStyle" : "ActionButtonStyle"),
                    Margin = new Thickness(0, 0, 8, 6),
                    Padding = new Thickness(14, 7, 14, 7)
                };
                btn.Click += (_, __) =>
                {
                    _settings.ControlProfile = captured;
                    _settings.Save();
                    UpdatePrompts();
                    RenderSlots();
                    RenderProfileButtons();
                };
                ProfileButtonsPanel.Children.Add(btn);
            }
        }

        private void RenderCustomFoldersList()
        {
            CustomFoldersListPanel.Children.Clear();
            if (_settings.CustomGameFolders == null || _settings.CustomGameFolders.Count == 0)
            {
                CustomFoldersListPanel.Children.Add(new TextBlock
                {
                    Text = "Nenhuma pasta extra configurada. Use '+ Adicionar pasta' ou 'Detectar nos discos' para incluir jogos portáteis, recompilados e emuladores.",
                    Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(4)
                });
                return;
            }

            foreach (string folder in _settings.CustomGameFolders.ToList())
            {
                string captured = folder;
                var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
                var removeBtn = new Button
                {
                    Content = "Remover",
                    Style = (Style)FindResource("ActionButtonStyle"),
                    MinHeight = 26,
                    Padding = new Thickness(8, 2, 8, 2),
                    FontSize = 11
                };
                removeBtn.Click += (_, __) =>
                {
                    _settings.CustomGameFolders.RemoveAll(f => string.Equals(f, captured, StringComparison.OrdinalIgnoreCase));
                    _settings.Save();
                    RenderCustomFoldersList();
                    ReloadLibrary();
                };
                DockPanel.SetDock(removeBtn, Dock.Right);
                row.Children.Add(removeBtn);

                row.Children.Add(new TextBlock
                {
                    Text = folder,
                    Foreground = new SolidColorBrush(Color.FromRgb(226, 232, 240)),
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });

                CustomFoldersListPanel.Children.Add(row);
            }
        }

        private void OnOpenSettingsClick(object sender, RoutedEventArgs e) => OpenSettingsModal();
        private void OnCloseSettingsClick(object sender, RoutedEventArgs e) => CloseSettingsModal();
        private void OnSettingsBackdropClick(object sender, MouseButtonEventArgs e) => CloseSettingsModal();
        private void OnModalCardClick(object sender, MouseButtonEventArgs e) => e.Handled = true;

        private void OnDiscoverFoldersClick(object sender, RoutedEventArgs e)
        {
            var found = StoreGameScanner.DiscoverCommonFoldersOnDrives();
            int added = 0;
            foreach (string dir in found)
            {
                if (!_settings.CustomGameFolders.Contains(dir, StringComparer.OrdinalIgnoreCase))
                {
                    _settings.CustomGameFolders.Add(dir);
                    added++;
                }
            }

            if (added > 0)
            {
                _settings.Save();
                RenderCustomFoldersList();
                ReloadLibrary();
                string msg = $"{added} pasta(s) detectada(s) e adicionada(s)! Biblioteca atualizada.";
                StatusText.Text = msg;
                if (sender is FrameworkElement fe)
                    ShowHelpPopover(fe, $"Pastas detectadas|{msg}", pin: true);
            }
            else
            {
                string msg = "Nenhuma nova pasta comum de jogos/emuladores encontrada na raiz dos discos.";
                StatusText.Text = msg;
                if (sender is FrameworkElement fe)
                    ShowHelpPopover(fe, $"Busca concluída|{msg}", pin: true);
            }
        }

        // ==============================
        // Modal: Sobre & Atualizações
        // ==============================
        public void OpenAboutModal()
        {
            PushDashboardFocus();
            _isSettingsOpen = false;
            _isGameDetailsOpen = false;
            _isHistoryOpen = false;
            SettingsModal.Visibility = Visibility.Collapsed;
            GameDetailsModal.Visibility = Visibility.Collapsed;
            SessionHistoryModal.Visibility = Visibility.Collapsed;

            _isAboutOpen = true;
            AboutDataPathText.Text = AppPaths.DataDirectory;
            UpdateAboutModalState();
            AboutModal.Visibility = Visibility.Visible;
            Dispatcher.BeginInvoke(() => SetModalFocusedControl(StarGitHubButton), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        private void CloseAboutModal()
        {
            _isAboutOpen = false;
            AboutModal.Visibility = Visibility.Collapsed;
            PopDashboardFocus();
        }

        private void UpdateAboutModalState()
        {
            if (_latestUpdateResult != null)
            {
                AboutUpdateStatusText.Text = _latestUpdateResult.Message;
                InstallUpdateButton.Visibility =
                    _latestUpdateResult.IsUpdateAvailable && !string.IsNullOrWhiteSpace(_latestUpdateResult.DownloadUrl)
                        ? Visibility.Visible
                        : Visibility.Collapsed;
            }
        }

        private async void OnCheckUpdateClick(object sender, RoutedEventArgs e)
        {
            CheckUpdateButton.IsEnabled = false;
            AboutUpdateStatusText.Text = Loc.Pick("Consultando GitHub Releases...", "Checking GitHub Releases...");
            try
            {
                _latestUpdateResult = await UpdateService.CheckForLatestReleaseAsync();
                UpdateAboutModalState();
                if (_latestUpdateResult.IsUpdateAvailable)
                {
                    VersionBadgeButton.Content = $"⬆ {_latestUpdateResult.LatestVersion}";
                    VersionBadgeButton.Foreground = new SolidColorBrush(Color.FromRgb(52, 211, 153));
                }
            }
            finally
            {
                CheckUpdateButton.IsEnabled = true;
            }
        }

        private async void OnInstallUpdateClick(object sender, RoutedEventArgs e)
        {
            if (_latestUpdateResult == null)
                return;

            InstallUpdateButton.IsEnabled = false;
            CheckUpdateButton.IsEnabled = false;

            var (ok, msg) = await UpdateService.DownloadAndLaunchUpdaterAsync(
                _latestUpdateResult,
                _manager.Slots.Count,
                progress => Dispatcher.BeginInvoke(() => AboutUpdateStatusText.Text = progress));

            AboutUpdateStatusText.Text = msg;
            if (ok)
            {
                Application.Current.Shutdown();
            }
            else
            {
                InstallUpdateButton.IsEnabled = true;
                CheckUpdateButton.IsEnabled = true;
            }
        }

        private void OnOpenAboutClick(object sender, RoutedEventArgs e) => OpenAboutModal();
        private void OnCloseAboutClick(object sender, RoutedEventArgs e) => CloseAboutModal();
        private void OnAboutBackdropClick(object sender, MouseButtonEventArgs e) => CloseAboutModal();

        private void OnOpenAuthorGitHubClick(object sender, RoutedEventArgs e) => OpenUrl(UpdateService.AuthorProfileUrl);
        private void OnOpenRepoGitHubClick(object sender, RoutedEventArgs e) => OpenUrl(UpdateService.RepoPageUrl);
        private void OnOpenReleasesGitHubClick(object sender, RoutedEventArgs e) => OpenUrl(UpdateService.ReleasesPageUrl);
        private void OnStarGitHubClick(object sender, RoutedEventArgs e) => OpenUrl(UpdateService.RepoPageUrl);
        private void OnBuyCoffeeClick(object sender, RoutedEventArgs e) => OpenUrl(UpdateService.BuyMeACoffeeUrl);

        private void OnOpenDataFolderClick(object sender, RoutedEventArgs e)
        {
            try
            {
                Directory.CreateDirectory(AppPaths.DataDirectory);
                Process.Start(new ProcessStartInfo { FileName = AppPaths.DataDirectory, UseShellExecute = true });
            }
            catch
            {
            }
        }

        private static void OpenUrl(string url)
        {
            try
            {
                Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
            }
            catch
            {
            }
        }

        private void OnRestoreKeyboardClick(object sender, RoutedEventArgs e)
        {
            string msg = RestoreKeyboardRequested?.Invoke() ?? "Layout de teclado restaurado.";
            StatusText.Text = msg;
        }

        private void OnCycleSortModeClick(object sender, RoutedEventArgs e)
        {
            _settings.LibrarySortMode = _settings.LibrarySortMode switch
            {
                "Recent" => "MostPlayed",
                "MostPlayed" => "Alphabetical",
                _ => "Recent"
            };
            _settings.Save();
            UpdateSortButtonText();
            ApplyLibraryFilter();
        }

        private void UpdateSortButtonText()
        {
            SortModeButton.Content = _settings.LibrarySortMode switch
            {
                "MostPlayed" => Loc.Pick("Mais jogados", "Most played"),
                "Alphabetical" => "A-Z",
                _ => Loc.Pick("Recentes", "Recent")
            };
        }

        // ==============================
        // Modal: Histórico de Sessões
        // ==============================
        public void OpenHistoryModal()
        {
            PushDashboardFocus();
            _isSettingsOpen = false;
            _isAboutOpen = false;
            _isGameDetailsOpen = false;
            SettingsModal.Visibility = Visibility.Collapsed;
            AboutModal.Visibility = Visibility.Collapsed;
            GameDetailsModal.Visibility = Visibility.Collapsed;
            _isHistoryOpen = true;
            _editingSessionId = null;
            _selectedHistoryIndex = 0;
            ManualSessionPanel.Visibility = Visibility.Collapsed;
            PopulateHistoryCombos();
            RenderHistoryList();
            SessionHistoryModal.Visibility = Visibility.Visible;
        }

        private void CloseHistoryModal()
        {
            _isHistoryOpen = false;
            _editingSessionId = null;
            SessionHistoryModal.Visibility = Visibility.Collapsed;
            RefreshAll();
            PopDashboardFocus();
        }

        private void PopulateHistoryCombos()
        {
            _populatingHistoryFilter = true;
            try
            {
                HistoryGameFilterCombo.Items.Clear();
                HistoryGameFilterCombo.Items.Add(new ComboBoxItem { Content = "Todos os jogos", Tag = string.Empty });

                var allSessions = _playtime.GetAllSessionsSnapshot();
                var distinctGames = allSessions
                    .GroupBy(s => s.GameKey, StringComparer.OrdinalIgnoreCase)
                    .Select(g => (Key: g.Key, Title: g.First().GameTitle))
                    .OrderBy(g => g.Title, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                foreach (var g in distinctGames)
                {
                    HistoryGameFilterCombo.Items.Add(new ComboBoxItem { Content = g.Title, Tag = g.Key });
                }
                HistoryGameFilterCombo.SelectedIndex = 0;

                ManualGameCombo.Items.Clear();
                foreach (var game in _allGames.Where(g => !g.IsUtility).OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase))
                {
                    ManualGameCombo.Items.Add(new ComboBoxItem { Content = $"{game.Name} ({game.Store})", Tag = game });
                }
                if (ManualGameCombo.Items.Count > 0)
                    ManualGameCombo.SelectedIndex = 0;
            }
            finally
            {
                _populatingHistoryFilter = false;
            }
        }

        private string? GetSelectedHistoryFilterKey()
        {
            if (HistoryGameFilterCombo.SelectedItem is ComboBoxItem item &&
                item.Tag is string key &&
                !string.IsNullOrWhiteSpace(key))
            {
                return key;
            }
            return null;
        }

        private void RenderHistoryList()
        {
            string? filterKey = GetSelectedHistoryFilterKey();
            _historySessions = _playtime.GetAllSessionsSnapshot(filterKey);
            if (_selectedHistoryIndex >= _historySessions.Count)
                _selectedHistoryIndex = Math.Max(0, _historySessions.Count - 1);

            long totalSeconds = _historySessions.Sum(s => s.ActiveSeconds);
            HistorySummaryText.Text = $"{Loc.FormatSessions(_historySessions.Count)} • Total: {PlaySessionRecord.FormatDuration(totalSeconds)}";

            HistoryListPanel.Children.Clear();
            _historyRowBorders.Clear();

            if (_historySessions.Count == 0)
            {
                HistoryListPanel.Children.Add(new TextBlock
                {
                    Text = "Nenhuma sessão registrada ainda. Jogue qualquer jogo pelo PC ou adicione uma sessão manual acima.",
                    Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
                    FontSize = 13,
                    Margin = new Thickness(6, 20, 0, 0)
                });
                return;
            }

            for (int i = 0; i < _historySessions.Count; i++)
            {
                var session = _historySessions[i];
                bool isFocused = i == _selectedHistoryIndex;
                bool isEditing = string.Equals(_editingSessionId, session.Id, StringComparison.OrdinalIgnoreCase);
                int capturedIdx = i;

                var rowBorder = new Border
                {
                    Margin = new Thickness(0, 0, 0, 8),
                    Padding = new Thickness(12, 10, 12, 10),
                    CornerRadius = new CornerRadius(8),
                    Background = new SolidColorBrush(Color.FromRgb(22, 27, 34)),
                    BorderThickness = new Thickness(isFocused ? 2 : 1),
                    BorderBrush = isFocused
                        ? new SolidColorBrush(Color.FromRgb(56, 189, 248))
                        : new SolidColorBrush(Color.FromRgb(48, 54, 61))
                };

                rowBorder.MouseLeftButtonDown += (_, __) => _selectedHistoryIndex = capturedIdx;

                var stack = new StackPanel();
                var topDock = new DockPanel();

                var leftInfo = new StackPanel { Orientation = Orientation.Vertical };
                var titleLine = new StackPanel { Orientation = Orientation.Horizontal };
                titleLine.Children.Add(new TextBlock
                {
                    Text = session.GameTitle,
                    FontSize = 14,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Brushes.White
                });
                titleLine.Children.Add(new TextBlock
                {
                    Text = $"  •  {session.StoreName.ToUpperInvariant()}",
                    FontSize = 11,
                    FontWeight = FontWeights.Bold,
                    Foreground = GetStoreColor(session.StoreName),
                    VerticalAlignment = VerticalAlignment.Center
                });
                if (session.IsLiveSession)
                {
                    titleLine.Children.Add(new TextBlock
                    {
                        Text = "  •  AO VIVO",
                        FontSize = 11,
                        FontWeight = FontWeights.Bold,
                        Foreground = new SolidColorBrush(Color.FromRgb(52, 211, 153)),
                        VerticalAlignment = VerticalAlignment.Center
                    });
                }
                leftInfo.Children.Add(titleLine);

                string meta = $"{session.TimeRangeDisplay}  •  Duração: {session.DurationDisplay}";
                if (!string.IsNullOrWhiteSpace(session.Note))
                    meta += $"  •  Nota: {session.Note}";
                leftInfo.Children.Add(new TextBlock
                {
                    Text = meta,
                    FontSize = 12,
                    Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                    Margin = new Thickness(0, 2, 0, 0)
                });
                topDock.Children.Add(leftInfo);

                var actionsPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(actionsPanel, Dock.Right);

                var editBtn = new Button
                {
                    Content = isEditing ? "Cancelar" : "Editar",
                    Style = (Style)FindResource("ActionButtonStyle"),
                    Padding = new Thickness(10, 4, 10, 4),
                    MinHeight = 30,
                    FontSize = 12
                };
                editBtn.Click += (_, __) =>
                {
                    _editingSessionId = isEditing ? null : session.Id;
                    RenderHistoryList();
                };
                actionsPanel.Children.Add(editBtn);

                var deleteBtn = new Button
                {
                    Content = "Excluir",
                    Style = (Style)FindResource("ActionButtonStyle"),
                    Padding = new Thickness(10, 4, 10, 4),
                    MinHeight = 30,
                    FontSize = 12
                };
                deleteBtn.Click += (_, __) => DeleteHistorySessionWithGuard(session);
                actionsPanel.Children.Add(deleteBtn);

                topDock.Children.Add(actionsPanel);
                stack.Children.Add(topDock);

                if (isEditing)
                {
                    var editRow = new WrapPanel { Margin = new Thickness(0, 10, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                    editRow.Children.Add(new TextBlock { Text = "Minutos:", Foreground = Brushes.LightGray, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
                    var minBox = new TextBox
                    {
                        Width = 72,
                        Text = Math.Max(0, Math.Round(session.ActiveSeconds / 60.0)).ToString(),
                        Padding = new Thickness(5, 3, 5, 3),
                        Margin = new Thickness(0, 0, 12, 0),
                        Background = new SolidColorBrush(Color.FromRgb(15, 23, 42)),
                        Foreground = Brushes.White,
                        BorderBrush = new SolidColorBrush(Color.FromRgb(71, 85, 105))
                    };
                    editRow.Children.Add(minBox);

                    editRow.Children.Add(new TextBlock { Text = "Nota:", Foreground = Brushes.LightGray, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
                    var noteBox = new TextBox
                    {
                        Width = 260,
                        Text = session.Note,
                        Padding = new Thickness(5, 3, 5, 3),
                        Margin = new Thickness(0, 0, 12, 0),
                        Background = new SolidColorBrush(Color.FromRgb(15, 23, 42)),
                        Foreground = Brushes.White,
                        BorderBrush = new SolidColorBrush(Color.FromRgb(71, 85, 105))
                    };
                    editRow.Children.Add(noteBox);

                    var saveBtn = new Button
                    {
                        Content = "Salvar",
                        Style = (Style)FindResource("PrimaryButtonStyle"),
                        Padding = new Thickness(12, 4, 12, 4),
                        MinHeight = 30,
                        FontSize = 12
                    };
                    saveBtn.Click += (_, __) =>
                    {
                        if (!double.TryParse(minBox.Text.Replace(',', '.'), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double mins) || mins < 0)
                        {
                            HistoryStatusText.Text = "Informe um número válido de minutos (>= 0).";
                            return;
                        }
                        long secs = (long)Math.Round(mins * 60);
                        _playtime.UpdateSession(session.Id, secs, noteBox.Text);
                        _editingSessionId = null;
                        HistoryStatusText.Text = $"Sessão de '{session.GameTitle}' atualizada para {PlaySessionRecord.FormatDuration(secs)}.";
                        RenderHistoryList();
                    };
                    editRow.Children.Add(saveBtn);
                    stack.Children.Add(editRow);
                }

                rowBorder.Child = stack;
                HistoryListPanel.Children.Add(rowBorder);
                _historyRowBorders.Add(rowBorder);
            }

            if (_selectedHistoryIndex >= 0 && _selectedHistoryIndex < _historyRowBorders.Count)
            {
                _historyRowBorders[_selectedHistoryIndex].BringIntoView();
            }
        }

        private async void DeleteHistorySessionWithGuard(PlaySessionRecord session)
        {
            if (session.ActiveSeconds > 900)
            {
                var confirm = await ShowCustomAlertAsync(
                    Loc.Pick("CONFIRMAR EXCLUSÃO", "CONFIRM DELETE"),
                    Loc.Format("Excluir sessão de '{0}'?", "Delete session for '{0}'?", session.GameTitle),
                    Loc.Format("Duração: {0}\nO tempo total será recalculado imediatamente.", "Duration: {0}\nTotal playtime will be recalculated immediately.", session.DurationDisplay),
                    primaryText: Loc.Pick("Excluir", "Delete"),
                    cancelText: Loc.Pick("Cancelar", "Cancel"),
                    isWarning: true);
                if (confirm != CustomAlertResult.Primary)
                    return;
            }

            if (_playtime.DeleteSession(session.Id))
            {
                _editingSessionId = null;
                HistoryStatusText.Text = $"Sessão de '{session.GameTitle}' excluída.";
                RenderHistoryList();
            }
        }

        private void OnOpenHistoryClick(object sender, RoutedEventArgs e) => OpenHistoryModal();
        private void OnCloseHistoryClick(object sender, RoutedEventArgs e) => CloseHistoryModal();

        private void OnHistoryFilterChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_populatingHistoryFilter || !_isHistoryOpen)
                return;
            _selectedHistoryIndex = 0;
            RenderHistoryList();
        }

        private void OnToggleManualSessionClick(object sender, RoutedEventArgs e)
        {
            ManualSessionPanel.Visibility = ManualSessionPanel.Visibility == Visibility.Visible
                ? Visibility.Collapsed
                : Visibility.Visible;
        }

        private void OnSaveManualSessionClick(object sender, RoutedEventArgs e)
        {
            if (ManualGameCombo.SelectedItem is not ComboBoxItem item || item.Tag is not InstalledGame game)
            {
                HistoryStatusText.Text = "Selecione um jogo válido.";
                return;
            }

            if (!double.TryParse(ManualMinutesBox.Text.Replace(',', '.'), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double mins) || mins <= 0)
            {
                HistoryStatusText.Text = "Informe minutos maiores que zero.";
                return;
            }

            long secs = (long)Math.Round(mins * 60);
            _playtime.AddManualSession(game, secs, ManualNoteBox.Text);
            ManualNoteBox.Text = string.Empty;
            ManualSessionPanel.Visibility = Visibility.Collapsed;
            HistoryStatusText.Text = $"Sessão manual adicionada: {game.Name} ({PlaySessionRecord.FormatDuration(secs)}).";
            PopulateHistoryCombos();
            RenderHistoryList();
        }

        private void OnDeleteShortSessionsClick(object sender, RoutedEventArgs e)
        {
            int removed = _playtime.DeleteShortTestSessions(300);
            HistoryStatusText.Text = removed > 0
                ? Loc.FormatShortSessionsRemoved(removed)
                : Loc.Pick("Nenhuma sessão de teste (< 5 min) encontrada.", "No short test sessions (< 5 min) found.");
            PopulateHistoryCombos();
            RenderHistoryList();
        }

        private void OnAddFolderClick(object sender, RoutedEventArgs e)
        {
            using var dialog = new System.Windows.Forms.FolderBrowserDialog
            {
                Description = "Selecione uma pasta contendo jogos avulsos, recompilados ou emuladores",
                UseDescriptionForTitle = true
            };

            if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(dialog.SelectedPath))
            {
                if (!_settings.CustomGameFolders.Contains(dialog.SelectedPath, StringComparer.OrdinalIgnoreCase))
                {
                    _settings.CustomGameFolders.Add(dialog.SelectedPath);
                    _settings.Save();
                }
                RenderCustomFoldersList();
                ReloadLibrary();
                StatusText.Text = $"Pasta adicionada! Biblioteca: {_allGames.Count} item(ns).";
            }
        }

        private void OnPrivilegeBadgeClick(object sender, RoutedEventArgs e)
        {
            if (!_hasDebugPrivilege)
                ElevateRequested?.Invoke();
        }

        private void OnElevateClick(object sender, RoutedEventArgs e) => ElevateRequested?.Invoke();

        private void OnDisconnectRdpClick(object sender, RoutedEventArgs e)
        {
            RdpSessionService.DisconnectRdpToConsole(out string msg);
            StatusText.Text = msg;
        }

        private async void OnHibernateClick(object sender, RoutedEventArgs e)
        {
            var answer = await ShowCustomAlertAsync(
                Loc.Pick("HIBERNAR PC (0W)", "HIBERNATE PC (0W)"),
                Loc.Pick("Hibernar o computador agora?", "Hibernate the PC now?"),
                Loc.Pick(
                    "O consumo cai para 0W e seus jogos pausados nos slots serão preservados no hiberfil.sys para retomar ao religar (inclusive via Wake-on-LAN).",
                    "Power draw drops to 0W and your paused games remain saved in hiberfil.sys to resume on wake (including Wake-on-LAN)."),
                primaryText: Loc.Pick("Hibernar agora", "Hibernate now"),
                cancelText: Loc.Pick("Cancelar", "Cancel"));
            if (answer != CustomAlertResult.Primary)
                return;

            BeforeHibernate?.Invoke();
            ForceCloseOverlay();
            if (!RdpSessionService.HibernatePc(out string msg))
            {
                PrepareAndShow();
                StatusText.Text = msg;
            }
        }

        private void OnResumeAllClick(object sender, RoutedEventArgs e)
        {
            int count = _manager.EmergencyResumeAll();
            RefreshAll(count > 0 ? $"{count} jogo(s) retomado(s)." : "Nenhum jogo estava pausado.");
        }

        private void OnCloseClick(object sender, RoutedEventArgs e)
        {
            if (GamepadInputService.HasRecentPhysicalInput(450))
                return;
            HideOverlay();
        }

        private void OnSaveSentryDsnClick(object sender, RoutedEventArgs e)
        {
            _settings.SentryDsn = (SentryDsnBox.Text ?? string.Empty).Trim();
            _settings.Save();
            DiagnosticStatusText.Text = string.IsNullOrWhiteSpace(_settings.SentryDsn)
                ? Loc.Pick("Sentry DSN removido.", "Sentry DSN cleared.")
                : Loc.Pick("Sentry DSN salvo.", "Sentry DSN saved.");
        }

        private async void OnSendSentryReportClick(object sender, RoutedEventArgs e)
        {
            SendSentryButton.IsEnabled = false;
            DiagnosticStatusText.Text = Loc.Pick("Enviando diagnóstico ao Sentry...", "Sending diagnostic report to Sentry...");
            try
            {
                string dump = _controllerDumpProvider?.Invoke() ?? "{}";
                var result = await SentryReporter.CaptureAndSendAsync(
                    _settings,
                    "Manual diagnostic report from RestPlay Settings",
                    "info",
                    exception: null,
                    extraNote: DiagnosticNoteBox.Text,
                    controllersJson: dump,
                    bypassEnabledCheck: true);

                DiagnosticStatusText.Text = result.Sent
                    ? Loc.Format("Enviado ao Sentry! ID: {0}", "Sent to Sentry! ID: {0}", result.Message)
                    : Loc.Format("Não enviado: {0}", "Not sent: {0}", result.Message);
            }
            finally
            {
                SendSentryButton.IsEnabled = true;
            }
        }

        private void OnExportDiagnosticZipClick(object sender, RoutedEventArgs e)
        {
            try
            {
                string dump = _controllerDumpProvider?.Invoke() ?? "{}";
                string zip = DiagnosticLogger.CreateDiagnosticZip(_settings, dump);
                DiagnosticStatusText.Text = Loc.Format("Diagnóstico salvo: {0}", "Diagnostic saved: {0}", Path.GetFileName(zip));
                Process.Start("explorer.exe", $"/select,\"{zip}\"");
            }
            catch (Exception ex)
            {
                DiagnosticLogger.Error("Diagnostics", "Export zip failed.", ex);
                DiagnosticStatusText.Text = ex.Message;
            }
        }

        private void OnOpenLogsFolderClick(object sender, RoutedEventArgs e)
        {
            try
            {
                Directory.CreateDirectory(DiagnosticLogger.LogsDirectory);
                Process.Start("explorer.exe", DiagnosticLogger.LogsDirectory);
            }
            catch (Exception ex)
            {
                DiagnosticStatusText.Text = ex.Message;
            }
        }

        private void OnSearchTextChanged(object sender, TextChangedEventArgs e)
        {
            if (SearchPlaceholderText != null)
                SearchPlaceholderText.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
            ApplyLibraryFilter();
        }

        private void OnRescanLibraryClick(object sender, RoutedEventArgs e)
        {
            ReloadLibrary();
            StatusText.Text = $"Biblioteca atualizada: {_allGames.Count} item(ns) encontrado(s).";
        }

        private void ReloadLibrary()
        {
            _allGames = _scanner.ScanAll(_settings);
            LibraryReloaded?.Invoke(_allGames);
            RenderStoreTabs();
            ApplyLibraryFilter();
            StartBackgroundWebCoverFetch();
        }

        private void OnWindowKeyDown(object sender, KeyEventArgs e)
        {
            // Escudo anti-eco Steam Input Desktop Config: ignora teclas fantasmas logo após input físico no controle.
            if (GamepadInputService.HasRecentPhysicalInput(450) &&
                e.Key is Key.Escape or Key.Enter or Key.Space or Key.Left or Key.Right or Key.Up or Key.Down)
            {
                e.Handled = true;
                return;
            }

            if (Keyboard.FocusedElement is TextBox)
            {
                if (e.Key == Key.Escape)
                {
                    HandleGamepadB();
                    e.Handled = true;
                }
                return;
            }

            if (e.Key == Key.Escape)
            {
                HandleGamepadB();
                e.Handled = true;
            }
            else if (e.Key == Key.Left)
            {
                HandleGamepadDirection(GamepadDirection.Left);
                e.Handled = true;
            }
            else if (e.Key == Key.Right)
            {
                HandleGamepadDirection(GamepadDirection.Right);
                e.Handled = true;
            }
            else if (e.Key == Key.Up)
            {
                HandleGamepadDirection(GamepadDirection.Up);
                e.Handled = true;
            }
            else if (e.Key == Key.Down)
            {
                HandleGamepadDirection(GamepadDirection.Down);
                e.Handled = true;
            }
            else if (e.Key == Key.Enter)
            {
                _lastInputModality = InputModality.MouseOrKeyboard;
                _isExecutingGamepadAction = false;
                if (_isVirtualKeyboardOpen)
                {
                    ActivateVirtualKeyboardFocusedKey();
                }
                else
                {
                    HandleGamepadA();
                }
                e.Handled = true;
            }
        }

        // ==============================
        // Teclado Virtual Estilo Console (Controle / Toque / Moonlight)
        // ==============================
        private void OnWindowPreviewMouseMoveForModality(object sender, MouseEventArgs e)
        {
            Point pos = e.GetPosition(this);
            if (_lastMouseMovePos.HasValue)
            {
                double dx = pos.X - _lastMouseMovePos.Value.X;
                double dy = pos.Y - _lastMouseMovePos.Value.Y;
                double dist = Math.Sqrt(dx * dx + dy * dy);
                if (dist > 0.5 && dist < 45.0)
                {
                    _lastContinuousMouseTrackTick = Environment.TickCount64;
                    if (!_isVirtualKeyboardOpen)
                        _lastInputModality = InputModality.MouseOrKeyboard;
                }
            }
            _lastMouseMovePos = pos;
        }

        private void OnWindowPreviewKeyDownForVirtualKeyboard(object sender, KeyEventArgs e)
        {
            if (GamepadInputService.HasRecentPhysicalInput(450))
                return;

            _lastInputModality = InputModality.MouseOrKeyboard;

            if (_isVirtualKeyboardOpen)
            {
                if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down or Key.Enter or Key.Escape)
                    return;

                var target = _vkTargetTextBox;
                CloseVirtualKeyboard(restoreOriginal: false);
                if (target != null)
                {
                    target.Focus();
                    Keyboard.Focus(target);
                    target.CaretIndex = Math.Clamp(_vkCaretIndex, 0, target.Text.Length);
                }
            }
        }

        private void OnWindowPreviewMouseDownForTextBox(object sender, MouseButtonEventArgs e)
        {
            if (IsDescendantOf(e.OriginalSource as DependencyObject, VirtualKeyboardCardBorder))
                return;

            var tb = FindAncestorTextBox(e.OriginalSource as DependencyObject);
            if (tb == null || tb == VirtualKeyboardPreviewBox || tb.IsReadOnly)
                return;

            bool isGenuineTouch = e.StylusDevice != null || NativeMethods.IsCurrentMessageFromTouchOrPen();
            long msSinceTrail = _lastContinuousMouseTrackTick == 0
                ? long.MaxValue
                : Math.Max(0, Environment.TickCount64 - _lastContinuousMouseTrackTick);

            Point pos = e.GetPosition(this);
            bool jumpedWithoutTrail = true;
            if (_lastMouseMovePos.HasValue)
            {
                double dx = pos.X - _lastMouseMovePos.Value.X;
                double dy = pos.Y - _lastMouseMovePos.Value.Y;
                jumpedWithoutTrail = Math.Sqrt(dx * dx + dy * dy) > 45.0 || msSinceTrail > 350;
            }

            bool hasConsoleOrPad =
                _currentPrompts.Kind != ControlProfileKind.Keyboard ||
                !string.Equals(_activeControllerLabel, "Sem controle", StringComparison.OrdinalIgnoreCase);

            bool shouldOpen = VirtualKeyboardModel.ShouldAutoOpenOnPointerTap(
                isGenuineTouch,
                jumpedWithoutTrail,
                hasConsoleOrPad,
                msSinceTrail);

            if (shouldOpen)
            {
                _lastInputModality = InputModality.Touch;
                Dispatcher.BeginInvoke(() => OpenVirtualKeyboard(tb, ResolveFieldLabelForTextBox(tb)));
            }
            else if (_isVirtualKeyboardOpen)
            {
                CloseVirtualKeyboard(restoreOriginal: false);
            }
        }

        private static TextBox? FindAncestorTextBox(DependencyObject? source)
        {
            DependencyObject? cur = source;
            while (cur != null)
            {
                if (cur is TextBox tb)
                    return tb;
                cur = VisualTreeHelper.GetParent(cur);
            }
            return null;
        }

        private static bool IsDescendantOf(DependencyObject? source, DependencyObject ancestor)
        {
            DependencyObject? cur = source;
            while (cur != null)
            {
                if (ReferenceEquals(cur, ancestor))
                    return true;
                cur = VisualTreeHelper.GetParent(cur);
            }
            return false;
        }

        private string ResolveFieldLabelForTextBox(TextBox tb)
        {
            if (tb == SearchBox) return Loc.Pick("BUSCAR JOGO", "SEARCH GAME");
            if (tb == SteamGridDbKeyBox) return "STEAMGRIDDB API KEY";
            if (tb == SentryDsnBox) return "SENTRY DSN";
            if (tb == DiagnosticNoteBox) return Loc.Pick("NOTA DO DIAGNÓSTICO", "DIAGNOSTIC NOTE");
            if (tb == DetailManualMinutesBox || tb == ManualMinutesBox) return Loc.Pick("MINUTOS", "MINUTES");
            if (tb == DetailManualNoteBox || tb == ManualNoteBox) return Loc.Pick("NOTA DA SESSÃO", "SESSION NOTE");
            return tb.Width <= 90 ? Loc.Pick("MINUTOS", "MINUTES") : Loc.Pick("CAMPO DE TEXTO", "TEXT FIELD");
        }

        private void OpenVirtualKeyboard(TextBox target, string label)
        {
            _vkTargetTextBox = target;
            _vkOriginalText = target.Text ?? string.Empty;
            _vkCaretIndex = _vkOriginalText.Length;
            _vkIsNumeric = target == DetailManualMinutesBox || target == ManualMinutesBox || (target.Width > 0 && target.Width <= 90);
            _vkIsShift = false;
            _vkIsSymbols = false;
            _vkRow = _vkIsNumeric ? 0 : 1;
            _vkCol = 0;

            VirtualKeyboardFieldLabel.Text = label.ToUpperInvariant();
            VirtualKeyboardHintsText.Text = _vkIsNumeric
                ? $"{_currentPrompts.Confirm} OK • {_currentPrompts.Pause} ⌫ • [+] {Loc.Pick("Concluir", "Done")} • {_currentPrompts.Cancel} {Loc.Pick("Fechar", "Close")}"
                : $"{_currentPrompts.Confirm} {Loc.Pick("Digitar", "Type")} • {_currentPrompts.Pause} ⌫ • {_currentPrompts.Kill} ␣ • {_currentPrompts.Shoulders} ⇧ • {_currentPrompts.Cancel} {Loc.Pick("Fechar", "Close")}";

            VirtualKeyboardPreviewBox.Text = _vkOriginalText;
            VirtualKeyboardCardBorder.Width = _vkIsNumeric
                ? (_isCompactLayout ? 340 : 380)
                : Math.Min(Math.Max(520, _effectiveWidth - (_isCompactLayout ? 24 : 64)), 960);

            _isVirtualKeyboardOpen = true;
            VirtualKeyboardModal.Visibility = Visibility.Visible;
            RenderVirtualKeyboardKeys();
        }

        private void CloseVirtualKeyboard(bool restoreOriginal)
        {
            if (!_isVirtualKeyboardOpen)
                return;

            if (restoreOriginal && _vkTargetTextBox != null)
            {
                _vkTargetTextBox.Text = _vkOriginalText;
            }

            _isVirtualKeyboardOpen = false;
            VirtualKeyboardModal.Visibility = Visibility.Collapsed;
            _vkTargetTextBox = null;
            _vkButtonGrid.Clear();
            Keyboard.ClearFocus();
            Focus();
        }

        private void OnVirtualKeyboardBackdropClick(object sender, MouseButtonEventArgs e)
        {
            CloseVirtualKeyboard(restoreOriginal: false);
        }

        private void RenderVirtualKeyboardKeys()
        {
            VirtualKeyboardRowsPanel.Children.Clear();
            _vkButtonGrid.Clear();

            bool isPt = Loc.Pick("pt", "en") == "pt";
            var rows = VirtualKeyboardModel.BuildRows(_vkIsNumeric, _vkIsShift, _vkIsSymbols, isPt);

            double keyHeight = _isCompactLayout ? 40 : 48;
            double fontSize = _isCompactLayout ? 14 : 16;

            for (int r = 0; r < rows.Count; r++)
            {
                var rowDef = rows[r];
                var rowGrid = new Grid { Margin = new Thickness(0, 0, 0, r == rows.Count - 1 ? 0 : 6) };
                var rowButtons = new List<(VirtualKeyDef Def, Button Btn)>(rowDef.Count);

                for (int c = 0; c < rowDef.Count; c++)
                {
                    var key = rowDef[c];
                    rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(key.Weight, GridUnitType.Star) });

                    var btn = new Button
                    {
                        Content = key.Label,
                        MinHeight = keyHeight,
                        FontSize = key.Kind == VirtualKeyKind.Char ? fontSize : Math.Max(12, fontSize - 2),
                        FontWeight = key.Kind == VirtualKeyKind.Char ? FontWeights.SemiBold : FontWeights.Bold,
                        Margin = new Thickness(c == 0 ? 0 : 3, 0, c == rowDef.Count - 1 ? 0 : 3, 0),
                        Padding = new Thickness(4, 2, 4, 2),
                        Style = (Style)FindResource(key.IsAccent || key.IsActiveToggle ? "PrimaryButtonStyle" : "ActionButtonStyle")
                    };

                    int capR = r;
                    int capC = c;
                    var capKey = key;
                    btn.Click += (_, __) =>
                    {
                        _vkRow = capR;
                        _vkCol = capC;
                        ExecuteVirtualKey(capKey);
                    };

                    Grid.SetColumn(btn, c);
                    rowGrid.Children.Add(btn);
                    rowButtons.Add((key, btn));
                }

                VirtualKeyboardRowsPanel.Children.Add(rowGrid);
                _vkButtonGrid.Add(rowButtons);
            }

            if (_vkButtonGrid.Count > 0)
            {
                _vkRow = Math.Clamp(_vkRow, 0, _vkButtonGrid.Count - 1);
                _vkCol = Math.Clamp(_vkCol, 0, _vkButtonGrid[_vkRow].Count - 1);
            }
            UpdateVirtualKeyboardFocusHighlight();
        }

        private void UpdateVirtualKeyboardFocusHighlight()
        {
            for (int r = 0; r < _vkButtonGrid.Count; r++)
            {
                for (int c = 0; c < _vkButtonGrid[r].Count; c++)
                {
                    bool focused = (r == _vkRow && c == _vkCol);
                    var btn = _vkButtonGrid[r][c].Btn;
                    ApplyFocusGlow(btn, focused);
                }
            }
        }

        private void MoveVirtualKeyboardFocus(GamepadDirection dir)
        {
            if (_vkButtonGrid.Count == 0)
                return;

            _vkRow = Math.Clamp(_vkRow, 0, _vkButtonGrid.Count - 1);
            _vkCol = Math.Clamp(_vkCol, 0, _vkButtonGrid[_vkRow].Count - 1);

            if (dir == GamepadDirection.Left)
            {
                _vkCol = (_vkCol - 1 + _vkButtonGrid[_vkRow].Count) % _vkButtonGrid[_vkRow].Count;
            }
            else if (dir == GamepadDirection.Right)
            {
                _vkCol = (_vkCol + 1) % _vkButtonGrid[_vkRow].Count;
            }
            else
            {
                var curBtn = _vkButtonGrid[_vkRow][_vkCol].Btn;
                double targetCenterX = curBtn.TranslatePoint(new Point(curBtn.ActualWidth / 2.0, 0), VirtualKeyboardRowsPanel).X;

                int nextRow = dir == GamepadDirection.Up
                    ? (_vkRow - 1 + _vkButtonGrid.Count) % _vkButtonGrid.Count
                    : (_vkRow + 1) % _vkButtonGrid.Count;

                int bestCol = 0;
                double bestDist = double.MaxValue;
                for (int c = 0; c < _vkButtonGrid[nextRow].Count; c++)
                {
                    var cand = _vkButtonGrid[nextRow][c].Btn;
                    double cx = cand.TranslatePoint(new Point(cand.ActualWidth / 2.0, 0), VirtualKeyboardRowsPanel).X;
                    double d = Math.Abs(cx - targetCenterX);
                    if (d < bestDist)
                    {
                        bestDist = d;
                        bestCol = c;
                    }
                }
                _vkRow = nextRow;
                _vkCol = bestCol;
            }

            UpdateVirtualKeyboardFocusHighlight();
        }

        private void ActivateVirtualKeyboardFocusedKey()
        {
            if (_vkButtonGrid.Count == 0)
                return;
            _vkRow = Math.Clamp(_vkRow, 0, _vkButtonGrid.Count - 1);
            _vkCol = Math.Clamp(_vkCol, 0, _vkButtonGrid[_vkRow].Count - 1);
            ExecuteVirtualKey(_vkButtonGrid[_vkRow][_vkCol].Def);
        }

        private void ExecuteVirtualKey(VirtualKeyDef key)
        {
            if (_vkTargetTextBox == null)
            {
                CloseVirtualKeyboard(restoreOriginal: false);
                return;
            }

            switch (key.Kind)
            {
                case VirtualKeyKind.Char:
                    {
                        var (text, caret) = VirtualKeyboardModel.ApplyChar(_vkTargetTextBox.Text, _vkCaretIndex, key.Value);
                        _vkTargetTextBox.Text = text;
                        _vkCaretIndex = caret;
                        VirtualKeyboardPreviewBox.Text = text;
                        break;
                    }
                case VirtualKeyKind.Space:
                    {
                        var (text, caret) = VirtualKeyboardModel.ApplyChar(_vkTargetTextBox.Text, _vkCaretIndex, " ");
                        _vkTargetTextBox.Text = text;
                        _vkCaretIndex = caret;
                        VirtualKeyboardPreviewBox.Text = text;
                        break;
                    }
                case VirtualKeyKind.Backspace:
                    {
                        var (text, caret) = VirtualKeyboardModel.ApplyBackspace(_vkTargetTextBox.Text, _vkCaretIndex);
                        _vkTargetTextBox.Text = text;
                        _vkCaretIndex = caret;
                        VirtualKeyboardPreviewBox.Text = text;
                        break;
                    }
                case VirtualKeyKind.Clear:
                    _vkTargetTextBox.Text = string.Empty;
                    _vkCaretIndex = 0;
                    VirtualKeyboardPreviewBox.Text = string.Empty;
                    break;
                case VirtualKeyKind.Paste:
                    try
                    {
                        if (Clipboard.ContainsText())
                        {
                            string pasted = Clipboard.GetText();
                            if (!string.IsNullOrEmpty(pasted))
                            {
                                var (text, caret) = VirtualKeyboardModel.ApplyChar(_vkTargetTextBox.Text, _vkCaretIndex, pasted);
                                _vkTargetTextBox.Text = text;
                                _vkCaretIndex = caret;
                                VirtualKeyboardPreviewBox.Text = text;
                            }
                        }
                    }
                    catch
                    {
                    }
                    break;
                case VirtualKeyKind.Shift:
                    _vkIsShift = !_vkIsShift;
                    RenderVirtualKeyboardKeys();
                    break;
                case VirtualKeyKind.Symbols:
                    _vkIsSymbols = !_vkIsSymbols;
                    _vkIsShift = false;
                    RenderVirtualKeyboardKeys();
                    break;
                case VirtualKeyKind.Cancel:
                    CloseVirtualKeyboard(restoreOriginal: true);
                    break;
                case VirtualKeyKind.Done:
                    CloseVirtualKeyboard(restoreOriginal: false);
                    break;
            }
        }
    }
}
