using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PcQuickResume.Interop;
using PcQuickResume.Models;
using PcQuickResume.Services;

namespace PcQuickResume.UI
{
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

        private readonly string[] _storeTabs = { "Todos", "Fixados", "Steam", "Epic", "Xbox", "GOG", "Ubisoft", "EA", "Battle.net", "Amazon", "Local" };
        private int _selectedTabIndex;
        private bool _focusInSlots = true;
        private int _selectedSlotIndex;
        private int _selectedGameIndex;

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
        private List<PlaySessionRecord> _historySessions = new List<PlaySessionRecord>();
        private readonly List<Border> _historyRowBorders = new List<Border>();
        private int _selectedHistoryIndex;
        private string? _editingSessionId;
        private bool _populatingHistoryFilter;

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

            HideUtilitiesCheck.IsChecked = _settings.HideSteamUtilities;
            SwapButtonsCheck.IsChecked = _settings.SwapConfirmCancelButtons;
            CloseSteamCheck.IsChecked = _settings.CloseSteamWhenPaused;
            AutoRestoreKeyboardCheck.IsChecked = _settings.AutoRestoreKeyboardLayout;
            UpdateSortButtonText();
            _initializingOptions = false;

            // Rolagem por toque / arraste do dedo no Moonlight Touch Mode
            AttachDragScroll(LibraryScrollViewer, Orientation.Vertical);
            AttachDragScroll(StoreTabsScrollViewer, Orientation.Horizontal);
            AttachDragScroll(HistoryScrollViewer, Orientation.Vertical);

            _manager.SlotsChanged += () => Dispatcher.BeginInvoke(() => RefreshAll());
            _playtime.PlaytimeChanged += () => Dispatcher.BeginInvoke(() =>
            {
                _playtime.ApplyStatsToGames(_allGames);
                if (IsVisible && !_isHistoryOpen && !_isSettingsOpen)
                {
                    RenderSlots();
                    ApplyLibraryFilter();
                    UpdateLiveActiveGameHeader();
                }
                else if (IsVisible && _isHistoryOpen)
                {
                    RenderHistoryList();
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
        }

        private void AttachDragScroll(ScrollViewer sv, Orientation orientation)
        {
            bool isDown = false;
            bool isDragging = false;
            Point startPoint = default;
            double startOffset = 0;

            sv.PreviewMouseLeftButtonDown += (s, e) =>
            {
                // Ignora cliques em controles de edição de texto
                if (e.OriginalSource is TextBox)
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
                    // Limpa o supressor no próximo tick do Dispatcher para evitar disparar MouseLeftButtonUp em cards filhos.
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

            // Escala proporcional para TVs 4K (mantém tamanho de fonte confortável de console).
            double scale = ActualHeight > 1200 ? Math.Clamp(ActualHeight / 1080.0, 1.0, 2.15) : 1.0;
            RootScaleTransform.ScaleX = scale;
            RootScaleTransform.ScaleY = scale;

            _effectiveWidth = ActualWidth / scale;
            _effectiveHeight = ActualHeight / scale;
            _isCompactLayout = _effectiveWidth < 1480 || _effectiveHeight < 840;

            MainRootGrid.Margin = _isCompactLayout
                ? new Thickness(16, 10, 16, 10)
                : new Thickness(32, 20, 32, 18);

            // Ajusta margens negativas dos modais para cobrir toda a área visível.
            var modalNegMargin = _isCompactLayout
                ? new Thickness(-16, -10, -16, -10)
                : new Thickness(-32, -20, -32, -18);
            SettingsModal.Margin = modalNegMargin;
            SessionHistoryModal.Margin = modalNegMargin;

            AppTitleText.FontSize = _isCompactLayout ? 20 : 26;
            SearchBox.Width = _isCompactLayout ? 140 : 200;
            SlotsGrid.Margin = _isCompactLayout
                ? new Thickness(0, 0, 0, 10)
                : new Thickness(0, 0, 0, 14);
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

            ProfileCycleButton.Content = _currentPrompts.ProfileBadge;
            PauseActiveButton.Content = $"{_currentPrompts.Pause} Pausar";
            CloseOverlayButton.Content = $"{_currentPrompts.Cancel} Fechar";
            ShoulderHintText.Text = _currentPrompts.Shoulders;
            SlotsHintText.Text = _isCompactLayout
                ? $"{_currentPrompts.Confirm} Retomar  •  {_currentPrompts.Kill} Encerrar"
                : $"RAM despejada no SSD  •  {_currentPrompts.Confirm} Retomar  •  {_currentPrompts.Kill} Encerrar";
            FooterHintsText.Text = _currentPrompts.FooterSummary;
            CloseSettingsButton.Content = $"{_currentPrompts.Cancel} Voltar";
            CloseHistoryButton.Content = $"{_currentPrompts.Cancel} Voltar";
            HistoryFooterHintText.Text = $"↑/↓ Selecionar   •   {_currentPrompts.Kill} Excluir   •   {_currentPrompts.Cancel} Voltar";

            SettingsShortcutGuideText.Text =
                $"• Abrir / Fechar Menu Dash: {_currentPrompts.OpenDashCombo} (ou Ctrl+Shift+Q / Ctrl+F9)\n" +
                $"• Fast Pause (pausar direto dentro do jogo): {_currentPrompts.FastPauseCombo} (ou Ctrl+Shift+P / Ctrl+F10)\n" +
                $"• Fast Resume (retomar último slot pausado): {_currentPrompts.FastResumeCombo}\n" +
                $"• No Menu: {_currentPrompts.Confirm} Confirmar/Retomar  •  {_currentPrompts.Cancel} Voltar  •  {_currentPrompts.Pause} Pausar  •  {_currentPrompts.Kill} Encerrar  •  {_currentPrompts.Shoulders} Lojas";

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
            RefreshSessionStatus();
            ApplyResponsiveLayout();
            UpdatePrompts();
            RefreshAll();
            Show();
            Activate();
            Focus();
            ApplyResponsiveLayout();
            UpdatePrompts();
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
                NativeMethods.ForceForegroundWindow(hwnd);
        }

        public void HideOverlay()
        {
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
            _isSettingsOpen = false;
            _isHistoryOpen = false;
            SettingsModal.Visibility = Visibility.Collapsed;
            SessionHistoryModal.Visibility = Visibility.Collapsed;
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
            if (active != null)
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
                PauseActiveButton.IsEnabled = true;
                PinActiveButton.IsEnabled = !string.IsNullOrWhiteSpace(active.ExecutablePath);
            }
            else
            {
                ActiveGameText.Text = "Nenhum jogo em execução detectado no momento";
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
            bool allEmpty = _manager.Slots.Count == 0;
            bool compactEmptySlots = _isCompactLayout && allEmpty;
            double thumbHeight = _isCompactLayout ? 82 : 108;
            double emptyHeight = compactEmptySlots ? 66 : (_isCompactLayout ? 104 : 112);

            for (int i = 0; i < _settings.MaxSlots; i++)
            {
                int slotNumber = i + 1;
                var slot = _manager.Slots.FirstOrDefault(s => s.SlotNumber == slotNumber);
                bool isFocused = _focusInSlots && _selectedSlotIndex == i;

                var cardBorder = new Border
                {
                    Margin = new Thickness(i == 0 ? 0 : 6, 0, i == _settings.MaxSlots - 1 ? 0 : 6, 0),
                    CornerRadius = new CornerRadius(10),
                    Background = new SolidColorBrush(Color.FromRgb(22, 27, 34)),
                    BorderThickness = new Thickness(isFocused ? 3 : 1.5),
                    BorderBrush = isFocused
                        ? new SolidColorBrush(Color.FromRgb(56, 189, 248))
                        : new SolidColorBrush(Color.FromRgb(48, 54, 61)),
                    Padding = _isCompactLayout ? new Thickness(10, 8, 10, 8) : new Thickness(12),
                    MinHeight = compactEmptySlots ? 92 : (_isCompactLayout ? 148 : 188),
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
                        await ResumeSlotAsync(capturedSlotNum);
                    else if (_manager.LastActiveGameWindow != null)
                        await PauseActiveAsync();
                    else
                        RenderSlots();
                };

                var content = new StackPanel();
                var headerDock = new DockPanel { Margin = new Thickness(0, 0, 0, compactEmptySlots ? 4 : 6) };
                headerDock.Children.Add(new TextBlock
                {
                    Text = $"SLOT {slotNumber}",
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
                    string emptyText = _manager.LastActiveGameWindow != null
                        ? $"Toque aqui ou {_currentPrompts.Pause} p/ pausar\nNo jogo: segure {_currentPrompts.FastPauseCombo}"
                        : $"Slot disponível\nNo jogo: segure {_currentPrompts.FastPauseCombo}";

                    content.Children.Add(new Border
                    {
                        Height = emptyHeight,
                        CornerRadius = new CornerRadius(8),
                        Background = new SolidColorBrush(Color.FromRgb(15, 20, 27)),
                        BorderBrush = new SolidColorBrush(Color.FromRgb(38, 46, 58)),
                        BorderThickness = new Thickness(1),
                        Child = new TextBlock
                        {
                            Text = emptyText,
                            TextAlignment = TextAlignment.Center,
                            Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                            FontSize = _isCompactLayout ? 11.5 : 12,
                            VerticalAlignment = VerticalAlignment.Center,
                            HorizontalAlignment = HorizontalAlignment.Center
                        }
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
                    string playedPart = playedSec > 0 ? $"Jogado {PlaySessionRecord.FormatDuration(playedSec)} • " : string.Empty;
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
                        Content = $"{_currentPrompts.Confirm} Retomar",
                        Style = (Style)FindResource("PrimaryButtonStyle"),
                        Padding = new Thickness(12, 5, 12, 5),
                        MinHeight = 32,
                        Margin = new Thickness(0, 0, 6, 0),
                        FontSize = 12
                    };
                    resumeBtn.Click += async (s, e) =>
                    {
                        e.Handled = true;
                        await ResumeSlotAsync(capturedSlotNum);
                    };

                    var killBtn = new Button
                    {
                        Content = $"{_currentPrompts.Kill} Encerrar",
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
                SlotsGrid.Children.Add(cardBorder);
            }
        }

        private void RenderStoreTabs()
        {
            StoreTabsPanel.Children.Clear();
            for (int i = 0; i < _storeTabs.Length; i++)
            {
                string tab = _storeTabs[i];
                bool selected = i == _selectedTabIndex;
                int capturedIdx = i;

                var btn = new Button
                {
                    Content = tab,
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
                    _selectedTabIndex = capturedIdx;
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
            string tab = _storeTabs[_selectedTabIndex];
            string query = (SearchBox?.Text ?? string.Empty).Trim();

            IEnumerable<InstalledGame> seq = _allGames;
            if (_settings.HideSteamUtilities && tab != "Fixados")
                seq = seq.Where(g => !g.IsUtility || g.IsPinned);

            if (tab == "Fixados")
                seq = seq.Where(g => g.IsPinned);
            else if (tab != "Todos")
                seq = seq.Where(g => string.Equals(g.Store, tab, StringComparison.OrdinalIgnoreCase));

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
            _libraryCardBorders.Clear();

            if (_filteredGames.Count == 0)
            {
                LibraryWrapPanel.Children.Add(new TextBlock
                {
                    Text = "Nenhum jogo encontrado neste filtro. Use '⚙ Opções' para adicionar pastas ou fixar jogos abertos.",
                    Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
                    FontSize = 13,
                    Margin = new Thickness(4, 16, 0, 0)
                });
                return;
            }

            double cardW = _isCompactLayout ? 144 : 174;
            double cardH = _isCompactLayout ? 194 : 234;
            double cardMargin = _isCompactLayout ? 10 : 12;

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
                    CornerRadius = new CornerRadius(10),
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
                    LaunchGameItem(game);
                };

                var innerGrid = new Grid();

                var coverBmp = LoadImageCached(game.CoverImagePath, 260);
                if (coverBmp != null)
                {
                    innerGrid.Children.Add(new Image
                    {
                        Source = coverBmp,
                        Stretch = Stretch.UniformToFill,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    });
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
                    Background = new SolidColorBrush(Color.FromArgb(215, 13, 17, 23)),
                    CornerRadius = new CornerRadius(5),
                    Padding = new Thickness(5, 2, 5, 2),
                    Child = new TextBlock
                    {
                        Text = game.StoreBadge,
                        FontSize = 8.5,
                        FontWeight = FontWeights.Bold,
                        Foreground = GetStoreColor(game.Store)
                    }
                };
                topRow.Children.Add(storePill);

                string rightTag = game.IsPinned ? "FIXADO" : (game.ArtworkSource == "Ludoteca" ? "LUDOTECA" : string.Empty);
                if (!string.IsNullOrEmpty(rightTag))
                {
                    var tagPill = new Border
                    {
                        Background = new SolidColorBrush(Color.FromArgb(215, 13, 17, 23)),
                        CornerRadius = new CornerRadius(5),
                        Padding = new Thickness(5, 2, 5, 2),
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Child = new TextBlock
                        {
                            Text = rightTag,
                            FontSize = 8,
                            FontWeight = FontWeights.Bold,
                            Foreground = game.IsPinned
                                ? new SolidColorBrush(Color.FromRgb(251, 191, 36))
                                : new SolidColorBrush(Color.FromRgb(56, 189, 248))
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
            _ => new SolidColorBrush(Color.FromRgb(148, 163, 184))
        };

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

        private async System.Threading.Tasks.Task ResumeSlotAsync(int slotNumber)
        {
            IntPtr activeHwnd = _manager.LastActiveGameWindow?.WindowHandle ?? IntPtr.Zero;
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

        private void LaunchGameItem(InstalledGame game)
        {
            if (StoreGameScanner.LaunchGame(game, out string error))
            {
                StatusText.Text = $"Abrindo '{game.Name}'...";
                ForceCloseOverlay();
            }
            else
            {
                StatusText.Text = error;
            }
        }

        // Navegação pelo controle (XInput + DS4/Switch WinMM)
        public void HandleGamepadDirection(GamepadDirection dir)
        {
            if (_isSettingsOpen)
                return;

            if (_isHistoryOpen)
            {
                if (_historySessions.Count == 0)
                    return;
                if (dir == GamepadDirection.Up)
                    _selectedHistoryIndex = Math.Max(0, _selectedHistoryIndex - 1);
                else if (dir == GamepadDirection.Down)
                    _selectedHistoryIndex = Math.Min(_historySessions.Count - 1, _selectedHistoryIndex + 1);
                RenderHistoryList();
                return;
            }

            if (_focusInSlots)
            {
                switch (dir)
                {
                    case GamepadDirection.Left:
                        _selectedSlotIndex = Math.Max(0, _selectedSlotIndex - 1);
                        RenderSlots();
                        break;
                    case GamepadDirection.Right:
                        _selectedSlotIndex = Math.Min(_settings.MaxSlots - 1, _selectedSlotIndex + 1);
                        RenderSlots();
                        break;
                    case GamepadDirection.Down:
                        if (_filteredGames.Count > 0)
                        {
                            _focusInSlots = false;
                            RenderSlots();
                            RenderLibraryCards();
                        }
                        break;
                }
            }
            else
            {
                double stride = _isCompactLayout ? 154 : 186;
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
                            _focusInSlots = true;
                            RenderSlots();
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
            if (_isSettingsOpen || _isHistoryOpen)
                return;

            if (_focusInSlots)
            {
                int slotNum = _selectedSlotIndex + 1;
                if (_manager.Slots.Any(s => s.SlotNumber == slotNum))
                    await ResumeSlotAsync(slotNum);
            }
            else if (_selectedGameIndex >= 0 && _selectedGameIndex < _filteredGames.Count)
            {
                LaunchGameItem(_filteredGames[_selectedGameIndex]);
            }
        }

        public async void HandleGamepadX()
        {
            if (_isSettingsOpen || _isHistoryOpen)
                return;

            await PauseActiveAsync();
        }

        public void HandleGamepadY()
        {
            if (_isSettingsOpen)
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

            int slotNum = _selectedSlotIndex + 1;
            var res = _manager.TerminateSlot(slotNum);
            RefreshAll(res.Message);
        }

        public void HandleGamepadTab(int delta)
        {
            if (_isSettingsOpen || _isHistoryOpen)
                return;

            _selectedTabIndex = (_selectedTabIndex + delta + _storeTabs.Length) % _storeTabs.Length;
            _selectedGameIndex = 0;
            RenderStoreTabs();
            ApplyLibraryFilter();
            if (_selectedTabIndex >= 0 && _selectedTabIndex < StoreTabsPanel.Children.Count &&
                StoreTabsPanel.Children[_selectedTabIndex] is FrameworkElement fe)
            {
                fe.BringIntoView();
            }
        }

        private async System.Threading.Tasks.Task PauseActiveAsync()
        {
            var active = _manager.LastActiveGameWindow;
            if (active == null)
            {
                StatusText.Text = "Nenhum jogo em execução detectado para pausar.";
                return;
            }

            StatusText.Text = $"Pausando '{active.WindowTitle}' e movendo RAM para SSD...";
            var result = await _manager.PauseWindowAsync(active.WindowHandle);
            string extra = string.Empty;
            if (result.Success && result.Slot != null && GamePausedHook != null)
            {
                extra = GamePausedHook.Invoke(result.Slot);
            }
            string fullMsg = string.IsNullOrWhiteSpace(extra) ? result.Message : $"{result.Message} {extra}";
            RefreshAll(fullMsg);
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
            _settings.Save();
            SwapButtonsChanged?.Invoke(_settings.SwapConfirmCancelButtons);
            UpdatePrompts();
            RenderSlots();
            ApplyLibraryFilter();
        }

        // Modal Opções & Sistema
        public void OpenSettingsModal()
        {
            _isSettingsOpen = true;
            RenderProfileButtons();
            UpdatePrompts();
            SettingsModal.Visibility = Visibility.Visible;
        }

        private void CloseSettingsModal()
        {
            _isSettingsOpen = false;
            SettingsModal.Visibility = Visibility.Collapsed;
            RefreshAll();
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

        private void OnOpenSettingsClick(object sender, RoutedEventArgs e) => OpenSettingsModal();
        private void OnCloseSettingsClick(object sender, RoutedEventArgs e) => CloseSettingsModal();
        private void OnSettingsBackdropClick(object sender, MouseButtonEventArgs e) => CloseSettingsModal();
        private void OnModalCardClick(object sender, MouseButtonEventArgs e) => e.Handled = true;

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
                "MostPlayed" => "Mais jogados",
                "Alphabetical" => "A-Z",
                _ => "Recentes"
            };
        }

        // Modal Histórico de Sessões
        public void OpenHistoryModal()
        {
            _isSettingsOpen = false;
            SettingsModal.Visibility = Visibility.Collapsed;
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
            HistorySummaryText.Text = $"{_historySessions.Count} sessão(ões) • Total: {PlaySessionRecord.FormatDuration(totalSeconds)}";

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

        private void DeleteHistorySessionWithGuard(PlaySessionRecord session)
        {
            if (session.ActiveSeconds > 900)
            {
                var confirm = MessageBox.Show(
                    $"Excluir a sessão de '{session.GameTitle}' ({session.DurationDisplay})?\nO tempo total será recalculado imediatamente.",
                    "Confirmar exclusão",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);
                if (confirm != MessageBoxResult.Yes)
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
                ? $"{removed} sessão(ões) curta(s) (< 5 min) removida(s)."
                : "Nenhuma sessão de teste (< 5 min) encontrada.";
            PopulateHistoryCombos();
            RenderHistoryList();
        }

        private void OnAddFolderClick(object sender, RoutedEventArgs e)
        {
            using var dialog = new System.Windows.Forms.FolderBrowserDialog
            {
                Description = "Selecione uma pasta contendo jogos avulsos, recompilados ou abandonware",
                UseDescriptionForTitle = true
            };

            if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(dialog.SelectedPath))
            {
                if (!_settings.CustomGameFolders.Contains(dialog.SelectedPath, StringComparer.OrdinalIgnoreCase))
                {
                    _settings.CustomGameFolders.Add(dialog.SelectedPath);
                    _settings.Save();
                }
                ReloadLibrary();
                StatusText.Text = $"Pasta adicionada! Biblioteca: {_allGames.Count} jogo(s).";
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

        private void OnHibernateClick(object sender, RoutedEventArgs e)
        {
            var answer = MessageBox.Show(
                "Hibernar o PC agora (0W de consumo)?\nSeus jogos nos slots serão restaurados ao religar via Wake-on-LAN.",
                "PC Quick Resume",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes)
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

        private void OnCloseClick(object sender, RoutedEventArgs e) => HideOverlay();

        private void OnSearchTextChanged(object sender, TextChangedEventArgs e) => ApplyLibraryFilter();

        private void OnRescanLibraryClick(object sender, RoutedEventArgs e)
        {
            ReloadLibrary();
            StatusText.Text = $"Biblioteca atualizada: {_allGames.Count} jogo(s) encontrado(s).";
        }

        private void ReloadLibrary()
        {
            _allGames = _scanner.ScanAll(_settings);
            LibraryReloaded?.Invoke(_allGames);
            ApplyLibraryFilter();
        }

        private void OnWindowKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                HideOverlay();
                e.Handled = true;
            }
            else if (_isSettingsOpen)
            {
                return;
            }
            else if (e.Key == Key.Left && !SearchBox.IsFocused)
            {
                HandleGamepadDirection(GamepadDirection.Left);
                e.Handled = true;
            }
            else if (e.Key == Key.Right && !SearchBox.IsFocused)
            {
                HandleGamepadDirection(GamepadDirection.Right);
                e.Handled = true;
            }
            else if (e.Key == Key.Up && !SearchBox.IsFocused)
            {
                HandleGamepadDirection(GamepadDirection.Up);
                e.Handled = true;
            }
            else if (e.Key == Key.Down && !SearchBox.IsFocused)
            {
                HandleGamepadDirection(GamepadDirection.Down);
                e.Handled = true;
            }
            else if (e.Key == Key.Enter && !SearchBox.IsFocused)
            {
                HandleGamepadA();
                e.Handled = true;
            }
        }
    }
}
