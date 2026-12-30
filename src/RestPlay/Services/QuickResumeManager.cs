using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using RestPlay.Interop;
using RestPlay.Models;

namespace RestPlay.Services
{
    public enum GameConfidence
    {
        Blocked,
        Unconfirmed,
        Confirmed
    }

    public sealed class TrackedWindowInfo
    {
        public IntPtr WindowHandle { get; set; }
        public int ProcessId { get; set; }
        public string ProcessName { get; set; } = string.Empty;
        public string WindowTitle { get; set; } = string.Empty;
        public string ExecutablePath { get; set; } = string.Empty;
        public string StoreName { get; set; } = "PC";
    }

    public sealed class QuickResumeManager
    {
        private readonly AppSettings _settings;
        private readonly string _dataDirectory;
        private readonly string _slotsFilePath;
        private readonly string _thumbnailsDirectory;
        private readonly List<SuspendedSlot> _slots = new List<SuspendedSlot>();
        private readonly HashSet<string> _ignoredProcessNames;
        private readonly List<string> _knownGameDirectories = new List<string>();
        private readonly HashSet<string> _knownGameExecutables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _knownXboxDirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly System.Threading.SemaphoreSlim _operationGate = new System.Threading.SemaphoreSlim(1, 1);
        private IntPtr _overlayWindowHandle = IntPtr.Zero;
        private IntPtr _shutdownBlockHandle = IntPtr.Zero;

        public TrackedWindowInfo? LastActiveGameWindow { get; private set; }
        public IReadOnlyList<SuspendedSlot> Slots => _slots;
        public int MaxSlots => _settings.MaxSlots;
        public bool IsUnlimitedSlots => _settings.MaxSlots <= 0;
        public bool IsBusy => _operationGate.CurrentCount == 0;
        public event Action? SlotsChanged;

        public bool IsProcessPaused(int pid) => pid > 0 && _slots.Any(s => s.ProcessId == pid);

        public QuickResumeManager(AppSettings settings, string? dataDirectory = null)
        {
            _settings = settings;
            _dataDirectory = dataDirectory ?? AppSettings.GetDefaultDataDirectory();
            _slotsFilePath = Path.Combine(_dataDirectory, "active-slots.json");
            _thumbnailsDirectory = Path.Combine(_dataDirectory, "thumbnails");
            Directory.CreateDirectory(_dataDirectory);
            Directory.CreateDirectory(_thumbnailsDirectory);

            _ignoredProcessNames = new HashSet<string>(
                _settings.IgnoredProcessNames.Where(s => !string.IsNullOrWhiteSpace(s)),
                StringComparer.OrdinalIgnoreCase);

            RecoverPersistedSlots();
        }

        public void SetOverlayWindowHandle(IntPtr hwnd)
        {
            _overlayWindowHandle = hwnd;
        }

        public void SetShutdownBlockWindowHandle(IntPtr hwnd)
        {
            _shutdownBlockHandle = hwnd;
            UpdateShutdownBlockReason();
        }

        public void UpdateKnownGames(IEnumerable<InstalledGame> games)
        {
            lock (_knownGameDirectories)
            {
                _knownGameDirectories.Clear();
                _knownGameExecutables.Clear();
                _knownXboxDirectories.Clear();
                foreach (var game in games)
                {
                    // Utilitários (ex.: Wallpaper Engine, Lossless Scaling, DSX) só são tratados como jogo se fixados manualmente.
                    if (game.IsUtility && !game.IsPinned)
                        continue;

                    if (!string.IsNullOrWhiteSpace(game.ExecutablePath))
                        _knownGameExecutables.Add(game.ExecutablePath);

                    string dir = string.Empty;
                    if (!string.IsNullOrWhiteSpace(game.InstallLocation))
                        dir = game.InstallLocation.TrimEnd('\\');
                    else if (!string.IsNullOrWhiteSpace(game.ExecutablePath))
                        dir = (Path.GetDirectoryName(game.ExecutablePath) ?? string.Empty).TrimEnd('\\');

                    if (!string.IsNullOrWhiteSpace(dir) &&
                        !dir.EndsWith(@"\WindowsApps", StringComparison.OrdinalIgnoreCase) &&
                        dir.Length > 3)
                    {
                        _knownGameDirectories.Add(dir);
                        if (string.Equals(game.Store, "Xbox", StringComparison.OrdinalIgnoreCase))
                            _knownXboxDirectories.Add(dir);
                    }
                }
            }
        }

        private static readonly string[] BlockedProcessPrefixes =
        {
            "WhatsApp.", "Microsoft.Notes", "MicrosoftEdge", "msedgewebview",
            "SystemSettings", "ApplicationFrameHost", "WinStore", "TextInputHost",
            "ShellExperienceHost", "StartMenuExperienceHost", "SearchHost",
            "LockApp", "Widget", "GameBar", "PhoneExperienceHost", "SecurityHealth"
        };

        private static readonly string[] BlockedWindowsAppsPackageTerms =
        {
            "5319275A.WhatsApp", "Microsoft.Windows", "Microsoft.Todos",
            "Microsoft.Outlook", "Microsoft.Teams", "Microsoft.Paint",
            "Microsoft.ScreenSketch", "Microsoft.Zune", "SpotifyAB",
            "OpenAI.", "Netflix.", "AppleInc.", "Disney.", "AmazonVideo."
        };

        public bool IsBlockedDesktopProcess(string? processName, string? exePath)
        {
            if (string.IsNullOrWhiteSpace(processName))
                return true;

            if (_ignoredProcessNames.Contains(processName))
                return true;

            if (BlockedProcessPrefixes.Any(p => processName.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
                return true;

            if (!string.IsNullOrWhiteSpace(exePath) &&
                exePath.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase))
            {
                bool isKnownGame = false;
                lock (_knownGameDirectories)
                {
                    if (_knownGameExecutables.Contains(exePath) ||
                        _knownGameDirectories.Any(d => exePath.StartsWith(d + "\\", StringComparison.OrdinalIgnoreCase)))
                    {
                        isKnownGame = true;
                    }
                }

                if (!isKnownGame && BlockedWindowsAppsPackageTerms.Any(t => exePath.Contains(t, StringComparison.OrdinalIgnoreCase)))
                    return true;
            }

            return false;
        }

        public TrackedWindowInfo? TrackForegroundWindow()
        {
            IntPtr fg = NativeMethods.GetForegroundWindow();
            if (fg == IntPtr.Zero || fg == _overlayWindowHandle || !NativeMethods.IsWindow(fg))
                return LastActiveGameWindow;

            var info = InspectWindow(fg);
            if (info != null)
            {
                LastActiveGameWindow = info;
            }
            else if (LastActiveGameWindow != null &&
                     (LastActiveGameWindow.WindowHandle == IntPtr.Zero ||
                      !NativeMethods.IsWindow(LastActiveGameWindow.WindowHandle) ||
                      !IsProcessAlive(LastActiveGameWindow.ProcessId, LastActiveGameWindow.ProcessName)))
            {
                LastActiveGameWindow = null;
            }

            return LastActiveGameWindow;
        }

        public TrackedWindowInfo? GetPausableActiveGame()
        {
            TrackForegroundWindow();

            if (LastActiveGameWindow != null)
            {
                bool stillValid =
                    LastActiveGameWindow.WindowHandle != IntPtr.Zero &&
                    LastActiveGameWindow.WindowHandle != _overlayWindowHandle &&
                    LastActiveGameWindow.ProcessId > 0 &&
                    LastActiveGameWindow.ProcessId != Environment.ProcessId &&
                    !IsProcessPaused(LastActiveGameWindow.ProcessId) &&
                    !IsBlockedDesktopProcess(LastActiveGameWindow.ProcessName, LastActiveGameWindow.ExecutablePath) &&
                    NativeMethods.IsWindow(LastActiveGameWindow.WindowHandle) &&
                    IsProcessAlive(LastActiveGameWindow.ProcessId, LastActiveGameWindow.ProcessName);

                if (!stillValid)
                {
                    LastActiveGameWindow = null;
                }
            }

            if (LastActiveGameWindow != null)
                return LastActiveGameWindow;

            // Fallback: procura uma janela de jogo visível e não minimizada atrás do Overlay.
            TrackedWindowInfo? fallback = null;
            NativeMethods.EnumWindows((hWnd, _) =>
            {
                if (hWnd == _overlayWindowHandle || !NativeMethods.IsWindowVisible(hWnd) || NativeMethods.IsIconic(hWnd))
                    return true;

                var info = InspectWindow(hWnd);
                if (info != null && IsLikelyGameProcess(info))
                {
                    fallback = info;
                    return false;
                }
                return true;
            }, IntPtr.Zero);

            if (fallback != null)
                LastActiveGameWindow = fallback;

            return LastActiveGameWindow;
        }

        public TrackedWindowInfo? GetConfirmedActiveGame()
        {
            var active = GetPausableActiveGame();
            if (active != null && ClassifyWindowConfidence(active) == GameConfidence.Confirmed)
                return active;

            TrackedWindowInfo? confirmed = null;
            NativeMethods.EnumWindows((hWnd, _) =>
            {
                if (hWnd == _overlayWindowHandle || !NativeMethods.IsWindowVisible(hWnd) || NativeMethods.IsIconic(hWnd))
                    return true;

                var info = InspectWindow(hWnd);
                if (info != null && ClassifyWindowConfidence(info) == GameConfidence.Confirmed)
                {
                    confirmed = info;
                    return false;
                }
                return true;
            }, IntPtr.Zero);

            return confirmed;
        }

        public GameConfidence ClassifyWindowConfidence(TrackedWindowInfo? info)
        {
            if (info == null || IsBlockedDesktopProcess(info.ProcessName, info.ExecutablePath))
                return GameConfidence.Blocked;

            if (IsLikelyGameProcess(info))
                return GameConfidence.Confirmed;

            return GameConfidence.Unconfirmed;
        }

        private static bool IsFullscreenWithGraphicsEngine(TrackedWindowInfo info)
        {
            if (info.WindowHandle == IntPtr.Zero || info.ProcessId <= 0 || !NativeMethods.IsWindow(info.WindowHandle))
                return false;

            try
            {
                if (!NativeMethods.GetWindowRect(info.WindowHandle, out var rect))
                    return false;

                var screen = System.Windows.Forms.Screen.FromHandle(info.WindowHandle).Bounds;
                bool isFullscreen = rect.Width >= (int)(screen.Width * 0.95) &&
                                    rect.Height >= (int)(screen.Height * 0.95);
                if (!isFullscreen)
                    return false;

                string[] engineDlls =
                {
                    "d3d11.dll", "d3d12.dll", "d3d9.dll", "vulkan-1.dll",
                    "opengl32.dll", "SDL2.dll", "SDL3.dll", "UnityPlayer.dll", "XInput1_4.dll"
                };

                using var proc = Process.GetProcessById(info.ProcessId);
                foreach (ProcessModule mod in proc.Modules)
                {
                    string modName = mod.ModuleName ?? string.Empty;
                    if (engineDlls.Any(d => string.Equals(d, modName, StringComparison.OrdinalIgnoreCase)))
                        return true;
                }
            }
            catch
            {
                // Access denied or exited — treat as unconfirmed.
            }

            return false;
        }

        private List<IntPtr> EnumerateProcessVisibleWindows(int pid)
        {
            var list = new List<IntPtr>();
            NativeMethods.EnumWindows((h, _) =>
            {
                if (h == _overlayWindowHandle || !NativeMethods.IsWindowVisible(h))
                    return true;

                NativeMethods.GetWindowThreadProcessId(h, out uint wPid);
                if (unchecked((int)wPid) != pid)
                    return true;

                string title = NativeMethods.GetWindowTitle(h);
                if (title is "Default IME" or "MSCTFIME UI")
                    return true;

                if (NativeMethods.GetWindowRect(h, out var rect))
                {
                    if ((rect.Width >= 48 && rect.Height >= 32) || !string.IsNullOrWhiteSpace(title))
                        list.Add(h);
                }
                else if (!string.IsNullOrWhiteSpace(title))
                {
                    list.Add(h);
                }
                return true;
            }, IntPtr.Zero);
            return list;
        }

        public TrackedWindowInfo? InspectWindow(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero || hwnd == _overlayWindowHandle || !NativeMethods.IsWindow(hwnd))
                return null;

            string className = NativeMethods.GetWindowClassName(hwnd);
            if (className is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Windows.UI.Core.CoreWindow")
                return null;

            NativeMethods.GetWindowThreadProcessId(hwnd, out uint pidValue);
            int pid = unchecked((int)pidValue);
            if (pid <= 0 || pid == Environment.ProcessId)
                return null;

            if (_slots.Any(s => s.ProcessId == pid))
                return null;

            string processName;
            string exePath = string.Empty;
            try
            {
                using var proc = Process.GetProcessById(pid);
                processName = proc.ProcessName;
                exePath = TryGetExecutablePath(proc);
            }
            catch
            {
                return null;
            }

            if (IsBlockedDesktopProcess(processName, exePath))
                return null;

            string title = NativeMethods.GetWindowTitle(hwnd);
            if (string.IsNullOrWhiteSpace(title))
                title = processName;

            return new TrackedWindowInfo
            {
                WindowHandle = hwnd,
                ProcessId = pid,
                ProcessName = processName,
                WindowTitle = title,
                ExecutablePath = exePath,
                StoreName = InferStoreName(exePath)
            };
        }

        public async Task<(bool Success, string Message, SuspendedSlot? Slot)> PauseWindowAsync(
            IntPtr hwnd,
            bool forceIgnoreList = false,
            bool captureScreenshot = true,
            int? preferredSlotNumber = null)
        {
            if (!await _operationGate.WaitAsync(0).ConfigureAwait(false))
                return (false, "Operação de Quick Resume já em andamento. Aguarde um instante.", null);

            try
            {
                return await PauseWindowCoreAsync(hwnd, forceIgnoreList, captureScreenshot, preferredSlotNumber).ConfigureAwait(false);
            }
            finally
            {
                _operationGate.Release();
            }
        }

        private async Task<(bool Success, string Message, SuspendedSlot? Slot)> PauseWindowCoreAsync(
            IntPtr hwnd,
            bool forceIgnoreList = false,
            bool captureScreenshot = true,
            int? preferredSlotNumber = null)
        {
            if (hwnd == IntPtr.Zero || hwnd == _overlayWindowHandle || !NativeMethods.IsWindow(hwnd))
                return (false, "Nenhuma janela ativa válida selecionada.", null);

            if (!IsUnlimitedSlots && _slots.Count >= _settings.MaxSlots)
                return (false, Loc.Format("Os {0} slots de descanso já estão ocupados. Retome ou encerre um slot primeiro.", "All {0} rest slots are full. Resume or close a slot first.", _settings.MaxSlots), null);

            if (preferredSlotNumber.HasValue && _slots.Any(s => s.SlotNumber == preferredSlotNumber.Value))
                return (false, $"O Slot {preferredSlotNumber.Value} já está ocupado.", null);

            NativeMethods.GetWindowThreadProcessId(hwnd, out uint pidValue);
            int pid = unchecked((int)pidValue);
            if (pid <= 0 || pid == Environment.ProcessId)
                return (false, "Janela pertence ao próprio aplicativo ou é inválida.", null);

            if (_slots.Any(s => s.ProcessId == pid))
            {
                if (LastActiveGameWindow != null && LastActiveGameWindow.ProcessId == pid)
                    LastActiveGameWindow = null;
                return (false, "Este jogo já está pausado em um dos slots.", null);
            }

            string processName;
            string exePath;
            long ramBefore;
            try
            {
                using var proc = Process.GetProcessById(pid);
                processName = proc.ProcessName;
                if (!forceIgnoreList && _ignoredProcessNames.Contains(processName))
                    return (false, $"O processo '{processName}' está na lista de ignorados.", null);

                exePath = TryGetExecutablePath(proc);
                ramBefore = proc.WorkingSet64;
            }
            catch (Exception ex)
            {
                return (false, $"Falha ao acessar processo ({pid}): {ex.Message}", null);
            }

            if (LastActiveGameWindow != null && LastActiveGameWindow.ProcessId == pid)
                LastActiveGameWindow = null;

            // Enumera todas as janelas visíveis do mesmo PID (ex.: emuladores com sub-tela como Fritchii v6.5).
            var processWindows = EnumerateProcessVisibleWindows(pid);
            if (!processWindows.Contains(hwnd))
                processWindows.Add(hwnd);

            IntPtr bestMainHwnd = hwnd;
            long bestScore = -1;
            foreach (var w in processWindows)
            {
                long area = 0;
                if (NativeMethods.GetWindowRect(w, out var r))
                    area = Math.Max(0, r.Width) * (long)Math.Max(0, r.Height);

                string wTitle = NativeMethods.GetWindowTitle(w);
                long titleBonus = (!string.IsNullOrWhiteSpace(wTitle) && wTitle.Contains(" | ", StringComparison.Ordinal))
                    ? 500_000L
                    : 0L;
                long score = area + titleBonus;
                if (score > bestScore)
                {
                    bestScore = score;
                    bestMainHwnd = w;
                }
            }

            string title = NativeMethods.GetWindowTitle(bestMainHwnd);
            if (string.IsNullOrWhiteSpace(title))
                title = processName;

            string thumbPath = string.Empty;
            if (captureScreenshot)
            {
                thumbPath = await CaptureWindowThumbnailSafeAsync(bestMainHwnd, pid).ConfigureAwait(false);
            }

            bool wasTopMost = NativeMethods.IsTopMost(bestMainHwnd);
            if (wasTopMost)
                NativeMethods.SetTopMost(bestMainHwnd, false);

            var companionStates = new List<CompanionWindowState>();
            foreach (var w in processWindows)
            {
                if (w == bestMainHwnd)
                    continue;

                bool compTop = NativeMethods.IsTopMost(w);
                if (compTop)
                    NativeMethods.SetTopMost(w, false);
                companionStates.Add(new CompanionWindowState
                {
                    WindowHandle = w.ToInt64(),
                    WasTopMost = compTop
                });
            }

            // Sequência segura e assíncrona: minimiza e oculta todas as janelas do processo.
            NativeMethods.ClipCursor(IntPtr.Zero);
            NativeMethods.ShowWindowAsync(bestMainHwnd, NativeMethods.SW_MINIMIZE);
            foreach (var c in companionStates)
            {
                var ch = new IntPtr(c.WindowHandle);
                if (NativeMethods.IsWindow(ch))
                    NativeMethods.ShowWindowAsync(ch, NativeMethods.SW_MINIMIZE);
            }
            await Task.Delay(220).ConfigureAwait(false);

            bool wasHidden = false;
            if (_settings.HideFromTaskbarWhenPaused)
            {
                NativeMethods.ShowWindowAsync(bestMainHwnd, NativeMethods.SW_HIDE);
                foreach (var c in companionStates)
                {
                    var ch = new IntPtr(c.WindowHandle);
                    if (NativeMethods.IsWindow(ch))
                        NativeMethods.ShowWindowAsync(ch, NativeMethods.SW_HIDE);
                }
                wasHidden = true;
                await Task.Delay(40).ConfigureAwait(false);
            }

            // Congelar threads e mover RAM para o pagefile.sys (SSD).
            long ramAfter = ramBefore;
            IntPtr hProcess = OpenTargetProcess(pid, out int openError);
            if (hProcess == IntPtr.Zero)
            {
                RestoreWindowSet(bestMainHwnd, wasTopMost, wasHidden, companionStates);
                return (false, $"Sem permissão para pausar '{processName}' (erro Win32 {openError}). Execute o app como Administrador.", null);
            }

            try
            {
                int ntStatus = NativeMethods.NtSuspendProcess(hProcess);
                if (ntStatus != 0)
                {
                    RestoreWindowSet(bestMainHwnd, wasTopMost, wasHidden, companionStates);
                    return (false, $"NtSuspendProcess falhou para '{processName}' (NTSTATUS 0x{ntStatus:X8}).", null);
                }

                if (_settings.TrimRamToSsdOnPause)
                {
                    NativeMethods.K32EmptyWorkingSet(hProcess);
                    await Task.Delay(60).ConfigureAwait(false);
                }
            }
            finally
            {
                NativeMethods.CloseHandle(hProcess);
            }

            try
            {
                using var procAfter = Process.GetProcessById(pid);
                procAfter.Refresh();
                ramAfter = procAfter.WorkingSet64;
            }
            catch
            {
                ramAfter = 0;
            }

            string storeName = InferStoreName(exePath);
            var slot = new SuspendedSlot
            {
                SlotNumber = FindNextSlotNumber(preferredSlotNumber),
                ProcessId = pid,
                ProcessName = processName,
                ExecutablePath = exePath,
                WindowHandle = bestMainHwnd.ToInt64(),
                WindowTitle = title,
                WasTopMost = wasTopMost,
                WasHidden = wasHidden,
                CompanionWindows = companionStates,
                ThumbnailPath = thumbPath,
                PausedAtUtc = DateTime.UtcNow,
                RamBeforeBytes = ramBefore,
                RamAfterBytes = ramAfter,
                StoreName = storeName,
                GameKey = PlaytimeTrackerService.BuildGameKey(storeName, title, exePath)
            };

            _slots.Add(slot);
            _slots.Sort((a, b) => a.SlotNumber.CompareTo(b.SlotNumber));

            if (LastActiveGameWindow != null && LastActiveGameWindow.ProcessId == pid)
                LastActiveGameWindow = null;

            PersistSlots();
            UpdateShutdownBlockReason();
            SlotsChanged?.Invoke();

            return (true, $"'{slot.DisplayTitle}' pausado no Slot {slot.SlotNumber} ({slot.RamSavedDisplay}).", slot);
        }

        public async Task<(bool Success, string Message)> ResumeOrSwapSlotAsync(
            int slotNumber,
            IntPtr optionalActiveGameToPause = default)
        {
            if (!await _operationGate.WaitAsync(0).ConfigureAwait(false))
                return (false, "Operação de Quick Resume já em andamento. Aguarde um instante.");

            try
            {
                return await ResumeOrSwapSlotCoreAsync(slotNumber, optionalActiveGameToPause).ConfigureAwait(false);
            }
            finally
            {
                _operationGate.Release();
            }
        }

        private async Task<(bool Success, string Message)> ResumeOrSwapSlotCoreAsync(
            int slotNumber,
            IntPtr optionalActiveGameToPause = default)
        {
            var slot = _slots.FirstOrDefault(s => s.SlotNumber == slotNumber);
            if (slot == null)
                return (false, $"Slot {slotNumber} está vazio.");

            if (!IsProcessAlive(slot.ProcessId, slot.ProcessName))
            {
                _slots.Remove(slot);
                TryDeleteFile(slot.ThumbnailPath);
                PersistSlots();
                UpdateShutdownBlockReason();
                SlotsChanged?.Invoke();
                return (false, $"O processo '{slot.DisplayTitle}' (PID {slot.ProcessId}) não está mais em execução.");
            }

            bool swapped = false;
            SuspendedSlot? newSlotFromActive = null;

            if (optionalActiveGameToPause != IntPtr.Zero &&
                optionalActiveGameToPause != _overlayWindowHandle &&
                NativeMethods.IsWindow(optionalActiveGameToPause))
            {
                NativeMethods.GetWindowThreadProcessId(optionalActiveGameToPause, out uint fgPidVal);
                int fgPid = unchecked((int)fgPidVal);
                if (fgPid > 0 && fgPid != Environment.ProcessId && fgPid != slot.ProcessId && !IsProcessPaused(fgPid))
                {
                    int targetSlotForActive = slot.SlotNumber;
                    _slots.Remove(slot);
                    var pauseResult = await PauseWindowCoreAsync(
                        optionalActiveGameToPause,
                        forceIgnoreList: false,
                        captureScreenshot: true,
                        preferredSlotNumber: targetSlotForActive).ConfigureAwait(false);
                    if (pauseResult.Success)
                    {
                        swapped = true;
                        newSlotFromActive = pauseResult.Slot;
                    }
                    else
                    {
                        _slots.Add(slot);
                        _slots.Sort((a, b) => a.SlotNumber.CompareTo(b.SlotNumber));
                    }
                }
            }

            bool resumed = ResumeSlotInternal(slot, out string errorMsg);
            if (!resumed)
            {
                return (false, errorMsg);
            }

            await Task.Delay(120).ConfigureAwait(false);

            IntPtr hwnd = new IntPtr(slot.WindowHandle);
            RestoreWindowSet(hwnd, slot.WasTopMost, slot.WasHidden, slot.CompanionWindows);
            if (hwnd != IntPtr.Zero && NativeMethods.IsWindow(hwnd))
            {
                NativeMethods.ForceForegroundWindow(hwnd, IsProcessPaused);
            }

            _slots.Remove(slot);
            TryDeleteFile(slot.ThumbnailPath);
            PersistSlots();
            UpdateShutdownBlockReason();
            SlotsChanged?.Invoke();

            string msg = swapped && newSlotFromActive != null
                ? $"Retomado '{slot.DisplayTitle}' e pausado '{newSlotFromActive.DisplayTitle}' no Slot {newSlotFromActive.SlotNumber}."
                : $"Retomado '{slot.DisplayTitle}'.";
            return (true, msg);
        }

        public (bool Success, string Message) TerminateSlot(int slotNumber)
        {
            var slot = _slots.FirstOrDefault(s => s.SlotNumber == slotNumber);
            if (slot == null)
                return (false, $"Slot {slotNumber} já está vazio.");

            try
            {
                using var proc = Process.GetProcessById(slot.ProcessId);
                if (string.Equals(proc.ProcessName, slot.ProcessName, StringComparison.OrdinalIgnoreCase))
                {
                    IntPtr hProcess = NativeMethods.OpenProcess(
                        NativeMethods.PROCESS_SUSPEND_RESUME | NativeMethods.PROCESS_TERMINATE,
                        false,
                        slot.ProcessId);
                    if (hProcess != IntPtr.Zero)
                    {
                        try
                        {
                            NativeMethods.NtResumeProcess(hProcess);
                        }
                        finally
                        {
                            NativeMethods.CloseHandle(hProcess);
                        }
                    }

                    proc.Kill(entireProcessTree: false);
                }
            }
            catch
            {
                // Processo já pode ter sido encerrado externamente.
            }

            _slots.Remove(slot);
            TryDeleteFile(slot.ThumbnailPath);
            PersistSlots();
            UpdateShutdownBlockReason();
            SlotsChanged?.Invoke();
            return (true, $"'{slot.DisplayTitle}' encerrado e slot liberado.");
        }

        public int EmergencyResumeAll()
        {
            int count = 0;
            foreach (var slot in _slots.ToList())
            {
                if (ResumeSlotInternal(slot, out _))
                {
                    IntPtr hwnd = new IntPtr(slot.WindowHandle);
                    RestoreWindowSet(hwnd, slot.WasTopMost, slot.WasHidden, slot.CompanionWindows);
                    count++;
                }

                TryDeleteFile(slot.ThumbnailPath);
                _slots.Remove(slot);
            }

            PersistSlots();
            UpdateShutdownBlockReason();
            SlotsChanged?.Invoke();
            return count;
        }

        public void RecoverPersistedSlots()
        {
            _slots.Clear();
            if (!File.Exists(_slotsFilePath))
                return;

            try
            {
                string json = File.ReadAllText(_slotsFilePath);
                var persisted = JsonSerializer.Deserialize<List<SuspendedSlot>>(json);
                if (persisted == null)
                    return;

                foreach (var slot in persisted)
                {
                    if (IsProcessAlive(slot.ProcessId, slot.ProcessName))
                    {
                        _slots.Add(slot);
                    }
                    else
                    {
                        TryDeleteFile(slot.ThumbnailPath);
                    }
                }

                _slots.Sort((a, b) => a.SlotNumber.CompareTo(b.SlotNumber));
                PersistSlots();
            }
            catch
            {
                // Ignore corrupted recovery state.
            }
        }

        public bool IsLikelyGameProcess(TrackedWindowInfo info)
        {
            if (info == null)
                return false;

            if (!string.IsNullOrWhiteSpace(info.ExecutablePath))
            {
                lock (_knownGameDirectories)
                {
                    if (_knownGameExecutables.Contains(info.ExecutablePath))
                        return true;

                    if (_knownGameDirectories.Any(dir =>
                        info.ExecutablePath.StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase)))
                    {
                        return true;
                    }
                }

                if (StoreGameScanner.TryClassifyEmulatorExecutable(info.ExecutablePath, out _))
                    return true;
            }

            if (!string.IsNullOrWhiteSpace(info.ProcessName) &&
                StoreGameScanner.TryClassifyEmulatorExecutable(info.ProcessName + ".exe", out _))
            {
                return true;
            }

            return false;
        }

        private bool ResumeSlotInternal(SuspendedSlot slot, out string errorMsg)
        {
            errorMsg = string.Empty;
            if (!IsProcessAlive(slot.ProcessId, slot.ProcessName))
            {
                _slots.Remove(slot);
                TryDeleteFile(slot.ThumbnailPath);
                PersistSlots();
                UpdateShutdownBlockReason();
                SlotsChanged?.Invoke();
                errorMsg = $"O processo '{slot.DisplayTitle}' (PID {slot.ProcessId}) não está mais em execução.";
                return false;
            }

            IntPtr hProcess = OpenTargetProcess(slot.ProcessId, out int openError);
            if (hProcess == IntPtr.Zero)
            {
                errorMsg = $"Sem permissão para retomar '{slot.DisplayTitle}' (erro Win32 {openError}).";
                return false;
            }

            try
            {
                int ntStatus = NativeMethods.NtResumeProcess(hProcess);
                if (ntStatus != 0)
                {
                    errorMsg = $"NtResumeProcess falhou para '{slot.DisplayTitle}' (NTSTATUS 0x{ntStatus:X8}).";
                    return false;
                }
                return true;
            }
            finally
            {
                NativeMethods.CloseHandle(hProcess);
            }
        }

        private void PersistSlots()
        {
            try
            {
                var options = new JsonSerializerOptions { WriteIndented = true };
                string json = JsonSerializer.Serialize(_slots, options);
                File.WriteAllText(_slotsFilePath, json);
            }
            catch
            {
                // Best effort persistence.
            }
        }

        private void UpdateShutdownBlockReason()
        {
            if (_shutdownBlockHandle == IntPtr.Zero || !NativeMethods.IsWindow(_shutdownBlockHandle))
                return;

            try
            {
                if (_slots.Count > 0)
                {
                    NativeMethods.ShutdownBlockReasonCreate(
                        _shutdownBlockHandle,
                        $"Há {_slots.Count} jogo(s) pausado(s) no Quick Resume. Use Hibernar (0W) para não perder o progresso.");
                }
                else
                {
                    NativeMethods.ShutdownBlockReasonDestroy(_shutdownBlockHandle);
                }
            }
            catch
            {
                // Best effort.
            }
        }

        private int FindNextSlotNumber(int? preferredSlotNumber = null)
        {
            if (preferredSlotNumber.HasValue &&
                preferredSlotNumber.Value >= 1 &&
                (IsUnlimitedSlots || preferredSlotNumber.Value <= _settings.MaxSlots) &&
                _slots.All(s => s.SlotNumber != preferredSlotNumber.Value))
            {
                return preferredSlotNumber.Value;
            }

            for (int i = 1; ; i++)
            {
                if (_slots.All(s => s.SlotNumber != i))
                    return i;
            }
        }

        private string InferStoreName(string exePath)
        {
            if (string.IsNullOrWhiteSpace(exePath))
                return "PC";

            string lower = exePath.ToLowerInvariant();
            if (lower.Contains("\\steamapps\\")) return "Steam";
            if (lower.Contains("\\epic games\\")) return "Epic";
            if (lower.Contains("\\xboxgames\\")) return "Xbox";
            lock (_knownGameDirectories)
            {
                if (_knownXboxDirectories.Any(d => exePath.StartsWith(d + "\\", StringComparison.OrdinalIgnoreCase)))
                    return "Xbox";
            }
            if (lower.Contains("\\gog galaxy\\") || lower.Contains("\\gog games\\")) return "GOG";
            if (lower.Contains("\\ubisoft\\")) return "Ubisoft";
            if (lower.Contains("\\ea games\\") || lower.Contains("\\origin games\\")) return "EA";
            if (lower.Contains("\\battle.net\\") || lower.Contains("\\blizzard\\")) return "Battle.net";
            return "PC";
        }

        private async Task<string> CaptureWindowThumbnailSafeAsync(IntPtr hwnd, int pid)
        {
            try
            {
                var captureTask = Task.Run(() => CaptureWindowThumbnail(hwnd, pid));
                var completed = await Task.WhenAny(captureTask, Task.Delay(650)).ConfigureAwait(false);
                if (completed == captureTask)
                    return await captureTask.ConfigureAwait(false);
                return string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }

        private string CaptureWindowThumbnail(IntPtr hwnd, int pid)
        {
            try
            {
                if (!NativeMethods.GetWindowRect(hwnd, out var rect))
                    return string.Empty;

                int width = Math.Max(1, rect.Width);
                int height = Math.Max(1, rect.Height);
                if (width < 64 || height < 64)
                    return string.Empty;

                using var fullBmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
                bool captured = false;

                using (var g = Graphics.FromImage(fullBmp))
                {
                    if (!NativeMethods.IsHungAppWindow(hwnd))
                    {
                        IntPtr hdc = g.GetHdc();
                        try
                        {
                            captured = NativeMethods.PrintWindow(hwnd, hdc, NativeMethods.PW_RENDERFULLCONTENT);
                        }
                        finally
                        {
                            g.ReleaseHdc(hdc);
                        }
                    }

                    if (!captured)
                    {
                        g.CopyFromScreen(rect.Left, rect.Top, 0, 0, new Size(width, height), CopyPixelOperation.SourceCopy);
                    }
                }

                // Redimensiona para thumbnail 16:9 leve (480x270)
                const int thumbW = 480;
                const int thumbH = 270;
                using var thumbBmp = new Bitmap(thumbW, thumbH);
                using (var tg = Graphics.FromImage(thumbBmp))
                {
                    tg.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    tg.DrawImage(fullBmp, 0, 0, thumbW, thumbH);
                }

                string filePath = Path.Combine(_thumbnailsDirectory, $"slot-{pid}-{DateTime.UtcNow:yyyyMMddHHmmss}.png");
                thumbBmp.Save(filePath, ImageFormat.Png);
                return filePath;
            }
            catch
            {
                return string.Empty;
            }
        }

        private static IntPtr OpenTargetProcess(int pid, out int errorCode)
        {
            const uint rights =
                NativeMethods.PROCESS_SUSPEND_RESUME |
                NativeMethods.PROCESS_SET_QUOTA |
                NativeMethods.PROCESS_QUERY_INFORMATION;

            IntPtr handle = NativeMethods.OpenProcess(rights, false, pid);
            if (handle == IntPtr.Zero)
            {
                errorCode = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
                return IntPtr.Zero;
            }

            errorCode = 0;
            return handle;
        }

        private static string TryGetExecutablePath(Process proc)
        {
            try
            {
                return proc.MainModule?.FileName ?? string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }

        private static bool IsProcessAlive(int pid, string expectedProcessName)
        {
            if (pid <= 0)
                return false;

            try
            {
                using var proc = Process.GetProcessById(pid);
                if (proc.HasExited)
                    return false;

                return string.IsNullOrWhiteSpace(expectedProcessName) ||
                       string.Equals(proc.ProcessName, expectedProcessName, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        private static void RestoreWindowSet(
            IntPtr mainHwnd,
            bool mainWasTopMost,
            bool wasHidden,
            IReadOnlyList<CompanionWindowState>? companions)
        {
            if (companions != null)
            {
                foreach (var c in companions)
                {
                    var ch = new IntPtr(c.WindowHandle);
                    if (ch != IntPtr.Zero && NativeMethods.IsWindow(ch))
                    {
                        if (wasHidden)
                            NativeMethods.ShowWindowAsync(ch, NativeMethods.SW_SHOW);
                        NativeMethods.ShowWindowAsync(ch, NativeMethods.SW_RESTORE);
                        if (c.WasTopMost)
                            NativeMethods.SetTopMost(ch, true);
                    }
                }
            }

            if (mainHwnd != IntPtr.Zero && NativeMethods.IsWindow(mainHwnd))
            {
                if (wasHidden)
                    NativeMethods.ShowWindowAsync(mainHwnd, NativeMethods.SW_SHOW);
                NativeMethods.ShowWindowAsync(mainHwnd, NativeMethods.SW_RESTORE);
                if (mainWasTopMost)
                    NativeMethods.SetTopMost(mainHwnd, true);
            }
        }

        private static void TryDeleteFile(string path)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                    File.Delete(path);
            }
            catch
            {
                // Ignore cleanup error.
            }
        }
    }
}
