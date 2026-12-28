using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PcQuickResume.Models;
using PcQuickResume.Services;

namespace PcQuickResume.UI
{
    public partial class OverlayWindow : Window
    {
        private readonly AppSettings _settings;
        private readonly QuickResumeManager _manager;
        private readonly StoreGameScanner _scanner;
        private readonly bool _hasDebugPrivilege;
        private List<InstalledGame> _allGames;
        private List<InstalledGame> _filteredGames = new List<InstalledGame>();

        private readonly string[] _storeTabs = { "Todos", "Fixados", "Steam", "Epic", "Xbox", "GOG", "Ubisoft", "EA", "Battle.net", "Local" };
        private int _selectedTabIndex;
        private bool _focusInSlots = true;
        private int _selectedSlotIndex;
        private int _selectedGameIndex;

        public event Action? OverlayHidden;
        public event Action<List<InstalledGame>>? LibraryReloaded;

        public OverlayWindow(
            AppSettings settings,
            QuickResumeManager manager,
            StoreGameScanner scanner,
            List<InstalledGame> initialGames,
            bool hasDebugPrivilege)
        {
            InitializeComponent();
            _settings = settings;
            _manager = manager;
            _scanner = scanner;
            _allGames = initialGames;
            _hasDebugPrivilege = hasDebugPrivilege;

            _manager.SlotsChanged += () => Dispatcher.BeginInvoke(() => RefreshAll());
            PrivilegeBadgeText.Text = _hasDebugPrivilege ? "Admin / SeDebug OK" : "Usuário padrão (Game Pass pode exigir Admin)";
            PrivilegeBadgeText.Foreground = _hasDebugPrivilege
                ? new SolidColorBrush(Color.FromRgb(52, 211, 153))
                : new SolidColorBrush(Color.FromRgb(251, 191, 36));
        }

        public void PrepareAndShow()
        {
            RefreshSessionStatus();
            RefreshAll();
            Show();
            Activate();
            Focus();
        }

        public void HideOverlay()
        {
            Hide();
            OverlayHidden?.Invoke();
        }

        public void RefreshSessionStatus()
        {
            SessionBadgeText.Text = RdpSessionService.GetCurrentSessionLabel();
        }

        public void RefreshAll(string? statusMessage = null)
        {
            var active = _manager.LastActiveGameWindow;
            if (active != null)
            {
                ActiveGameText.Text = $"Em execução: {active.WindowTitle}  ({active.StoreName} • PID {active.ProcessId})";
                PauseActiveButton.IsEnabled = true;
                PinActiveButton.IsEnabled = !string.IsNullOrWhiteSpace(active.ExecutablePath);
            }
            else
            {
                ActiveGameText.Text = "Nenhum jogo em execução detectado no momento";
                PauseActiveButton.IsEnabled = false;
                PinActiveButton.IsEnabled = false;
            }

            RenderSlots();
            RenderStoreTabs();
            ApplyLibraryFilter();

            if (!string.IsNullOrWhiteSpace(statusMessage))
                StatusText.Text = statusMessage;
        }

        private void RenderSlots()
        {
            SlotsGrid.Children.Clear();

            for (int i = 0; i < _settings.MaxSlots; i++)
            {
                int slotNumber = i + 1;
                var slot = _manager.Slots.FirstOrDefault(s => s.SlotNumber == slotNumber);
                bool isFocused = _focusInSlots && _selectedSlotIndex == i;

                var cardBorder = new Border
                {
                    Margin = new Thickness(i == 0 ? 0 : 8, 0, i == _settings.MaxSlots - 1 ? 0 : 8, 0),
                    CornerRadius = new CornerRadius(12),
                    Background = new SolidColorBrush(Color.FromRgb(22, 27, 34)),
                    BorderThickness = new Thickness(isFocused ? 3 : 1.5),
                    BorderBrush = isFocused
                        ? new SolidColorBrush(Color.FromRgb(56, 189, 248))
                        : new SolidColorBrush(Color.FromRgb(48, 54, 61)),
                    Padding = new Thickness(12),
                    MinHeight = 205,
                    Cursor = slot != null ? Cursors.Hand : Cursors.Arrow
                };

                int capturedIndex = i;
                int capturedSlotNum = slotNumber;
                cardBorder.MouseLeftButtonUp += async (_, __) =>
                {
                    _focusInSlots = true;
                    _selectedSlotIndex = capturedIndex;
                    if (slot != null)
                        await ResumeSlotAsync(capturedSlotNum);
                    else
                        RenderSlots();
                };

                var content = new StackPanel();
                var headerDock = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
                headerDock.Children.Add(new TextBlock
                {
                    Text = $"SLOT {slotNumber}",
                    FontSize = 12,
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
                        FontSize = 11,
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
                    content.Children.Add(new Border
                    {
                        Height = 116,
                        CornerRadius = new CornerRadius(8),
                        Background = new SolidColorBrush(Color.FromRgb(15, 20, 27)),
                        BorderBrush = new SolidColorBrush(Color.FromRgb(38, 46, 58)),
                        BorderThickness = new Thickness(1),
                        Child = new TextBlock
                        {
                            Text = "Slot vazio\nPause um jogo com [X] ou Ctrl+Alt+P",
                            TextAlignment = TextAlignment.Center,
                            Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
                            FontSize = 12,
                            VerticalAlignment = VerticalAlignment.Center,
                            HorizontalAlignment = HorizontalAlignment.Center
                        }
                    });
                }
                else
                {
                    var thumbBox = new Border
                    {
                        Height = 116,
                        CornerRadius = new CornerRadius(8),
                        Background = new SolidColorBrush(Color.FromRgb(15, 20, 27)),
                        ClipToBounds = true,
                        Margin = new Thickness(0, 0, 0, 8)
                    };

                    var bmp = LoadThumbnail(slot.ThumbnailPath);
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
                            Margin = new Thickness(12)
                        };
                    }
                    content.Children.Add(thumbBox);

                    content.Children.Add(new TextBlock
                    {
                        Text = slot.DisplayTitle,
                        FontSize = 15,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = Brushes.White,
                        TextTrimming = TextTrimming.CharacterEllipsis
                    });
                    content.Children.Add(new TextBlock
                    {
                        Text = $"{slot.PausedDurationDisplay}  •  RAM: {slot.RamSavedDisplay}",
                        FontSize = 12,
                        Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                        Margin = new Thickness(0, 2, 0, 8)
                    });

                    var btns = new StackPanel { Orientation = Orientation.Horizontal };
                    var resumeBtn = new Button
                    {
                        Content = "[A] Retomar",
                        Style = (Style)FindResource("PrimaryButtonStyle"),
                        Padding = new Thickness(10, 4, 10, 4),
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
                        Content = "[Y] Encerrar",
                        Style = (Style)FindResource("ActionButtonStyle"),
                        Padding = new Thickness(10, 4, 10, 4),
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
                    Padding = new Thickness(12, 6, 12, 6),
                    FontSize = 12,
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
                    _selectedTabIndex = capturedIdx;
                    _selectedGameIndex = 0;
                    RenderStoreTabs();
                    ApplyLibraryFilter();
                };
                StoreTabsPanel.Children.Add(btn);
            }
        }

        private void ApplyLibraryFilter()
        {
            string tab = _storeTabs[_selectedTabIndex];
            string query = (SearchBox?.Text ?? string.Empty).Trim();

            IEnumerable<InstalledGame> seq = _allGames;
            if (tab == "Fixados")
                seq = seq.Where(g => g.IsPinned);
            else if (tab != "Todos")
                seq = seq.Where(g => string.Equals(g.Store, tab, StringComparison.OrdinalIgnoreCase));

            if (!string.IsNullOrWhiteSpace(query))
                seq = seq.Where(g => g.Name.Contains(query, StringComparison.OrdinalIgnoreCase));

            _filteredGames = seq.ToList();
            if (_selectedGameIndex >= _filteredGames.Count)
                _selectedGameIndex = Math.Max(0, _filteredGames.Count - 1);

            RenderLibraryCards();
        }

        private void RenderLibraryCards()
        {
            LibraryWrapPanel.Children.Clear();
            if (_filteredGames.Count == 0)
            {
                LibraryWrapPanel.Children.Add(new TextBlock
                {
                    Text = "Nenhum jogo encontrado neste filtro. Você pode fixar jogos abertos ou colocar atalhos em %LOCALAPPDATA%\\PcQuickResume\\Shortcuts.",
                    Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
                    FontSize = 13,
                    Margin = new Thickness(4, 16, 0, 0)
                });
                return;
            }

            for (int i = 0; i < _filteredGames.Count; i++)
            {
                var game = _filteredGames[i];
                bool isFocused = !_focusInSlots && _selectedGameIndex == i;
                int capturedIdx = i;

                var card = new Border
                {
                    Width = 228,
                    Height = 82,
                    Margin = new Thickness(0, 0, 12, 12),
                    Padding = new Thickness(12, 10, 12, 10),
                    CornerRadius = new CornerRadius(10),
                    Background = new SolidColorBrush(Color.FromRgb(22, 27, 34)),
                    BorderThickness = new Thickness(isFocused ? 2.5 : 1),
                    BorderBrush = isFocused
                        ? new SolidColorBrush(Color.FromRgb(56, 189, 248))
                        : new SolidColorBrush(Color.FromRgb(48, 54, 61)),
                    Cursor = Cursors.Hand
                };

                card.MouseLeftButtonUp += (_, __) =>
                {
                    _focusInSlots = false;
                    _selectedGameIndex = capturedIdx;
                    LaunchGameItem(game);
                };

                var sp = new StackPanel();
                var topRow = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
                topRow.Children.Add(new TextBlock
                {
                    Text = game.StoreBadge,
                    FontSize = 10,
                    FontWeight = FontWeights.Bold,
                    Foreground = GetStoreColor(game.Store)
                });
                if (game.IsPinned)
                {
                    var pin = new TextBlock
                    {
                        Text = "FIXADO",
                        FontSize = 10,
                        FontWeight = FontWeights.Bold,
                        Foreground = new SolidColorBrush(Color.FromRgb(251, 191, 36)),
                        HorizontalAlignment = HorizontalAlignment.Right
                    };
                    DockPanel.SetDock(pin, Dock.Right);
                    topRow.Children.Add(pin);
                }
                sp.Children.Add(topRow);

                sp.Children.Add(new TextBlock
                {
                    Text = game.Name,
                    FontSize = 13,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(Color.FromRgb(241, 245, 249)),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    TextWrapping = TextWrapping.NoWrap
                });

                card.Child = sp;
                LibraryWrapPanel.Children.Add(card);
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
            _ => new SolidColorBrush(Color.FromRgb(148, 163, 184))
        };

        private static BitmapImage? LoadThumbnail(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return null;

            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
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
            HideOverlay();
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
                HideOverlay();
            }
            else
            {
                StatusText.Text = error;
            }
        }

        // Navegação pelo controle (XInput)
        public void HandleGamepadDirection(GamepadDirection dir)
        {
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
                int cols = Math.Max(1, (int)(LibraryWrapPanel.ActualWidth / 240));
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
            await PauseActiveAsync();
        }

        public void HandleGamepadY()
        {
            if (!_focusInSlots)
                return;

            int slotNum = _selectedSlotIndex + 1;
            var res = _manager.TerminateSlot(slotNum);
            RefreshAll(res.Message);
        }

        public void HandleGamepadTab(int delta)
        {
            _selectedTabIndex = (_selectedTabIndex + delta + _storeTabs.Length) % _storeTabs.Length;
            _selectedGameIndex = 0;
            RenderStoreTabs();
            ApplyLibraryFilter();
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
            RefreshAll(result.Message);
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

            HideOverlay();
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
