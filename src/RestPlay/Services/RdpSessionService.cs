using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Interop;
using RestPlay.Interop;

namespace RestPlay.Services
{
    public sealed class RdpSessionService : IDisposable
    {
        public const int HotkeyIdToggleOverlay = 0x1001;
        public const int HotkeyIdQuickPause = 0x1002;
        public const int HotkeyIdEmergencyResumeAll = 0x1003;
        public const int HotkeyIdToggleOverlayShift = 0x1004;
        public const int HotkeyIdToggleOverlayF9 = 0x1005;
        public const int HotkeyIdQuickPauseShift = 0x1006;
        public const int HotkeyIdQuickPauseF10 = 0x1007;

        private HwndSource? _hwndSource;
        private IntPtr _hwnd = IntPtr.Zero;

        public event Action? ToggleOverlayHotkeyPressed;
        public event Action? QuickPauseHotkeyPressed;
        public event Action? EmergencyResumeAllHotkeyPressed;
        public event Action? RdpConnected;
        public event Action? ConsoleConnected;
        public event Action? SessionLocked;
        public event Action? SessionUnlocked;

        public void Attach(IntPtr hwnd)
        {
            Detach();
            if (hwnd == IntPtr.Zero)
                return;

            _hwnd = hwnd;
            _hwndSource = HwndSource.FromHwnd(hwnd);
            _hwndSource?.AddHook(WndProc);

            NativeMethods.WTSRegisterSessionNotification(hwnd, NativeMethods.NOTIFY_FOR_THIS_SESSION);

            // Ctrl + Shift + Q / Ctrl + F9 / Ctrl + Alt + Q: abrir/fechar Overlay
            NativeMethods.RegisterHotKey(
                hwnd,
                HotkeyIdToggleOverlayShift,
                NativeMethods.MOD_CONTROL | NativeMethods.MOD_SHIFT | NativeMethods.MOD_NOREPEAT,
                (uint)'Q');
            NativeMethods.RegisterHotKey(
                hwnd,
                HotkeyIdToggleOverlayF9,
                NativeMethods.MOD_CONTROL | NativeMethods.MOD_NOREPEAT,
                (uint)NativeMethods.VK_F9);
            NativeMethods.RegisterHotKey(
                hwnd,
                HotkeyIdToggleOverlay,
                NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT | NativeMethods.MOD_NOREPEAT,
                (uint)'Q');

            // Ctrl + Shift + P / Ctrl + F10 / Ctrl + Alt + P: pausa rápida do jogo ativo
            NativeMethods.RegisterHotKey(
                hwnd,
                HotkeyIdQuickPauseShift,
                NativeMethods.MOD_CONTROL | NativeMethods.MOD_SHIFT | NativeMethods.MOD_NOREPEAT,
                (uint)'P');
            NativeMethods.RegisterHotKey(
                hwnd,
                HotkeyIdQuickPauseF10,
                NativeMethods.MOD_CONTROL | NativeMethods.MOD_NOREPEAT,
                (uint)NativeMethods.VK_F10);
            NativeMethods.RegisterHotKey(
                hwnd,
                HotkeyIdQuickPause,
                NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT | NativeMethods.MOD_NOREPEAT,
                (uint)'P');

            // Ctrl + Alt + Shift + R: retomar todos em emergência
            NativeMethods.RegisterHotKey(
                hwnd,
                HotkeyIdEmergencyResumeAll,
                NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT | NativeMethods.MOD_SHIFT | NativeMethods.MOD_NOREPEAT,
                (uint)'R');
        }

        public void Detach()
        {
            if (_hwnd != IntPtr.Zero)
            {
                NativeMethods.UnregisterHotKey(_hwnd, HotkeyIdToggleOverlay);
                NativeMethods.UnregisterHotKey(_hwnd, HotkeyIdToggleOverlayShift);
                NativeMethods.UnregisterHotKey(_hwnd, HotkeyIdToggleOverlayF9);
                NativeMethods.UnregisterHotKey(_hwnd, HotkeyIdQuickPause);
                NativeMethods.UnregisterHotKey(_hwnd, HotkeyIdQuickPauseShift);
                NativeMethods.UnregisterHotKey(_hwnd, HotkeyIdQuickPauseF10);
                NativeMethods.UnregisterHotKey(_hwnd, HotkeyIdEmergencyResumeAll);
                NativeMethods.WTSUnRegisterSessionNotification(_hwnd);
            }

            if (_hwndSource != null)
            {
                _hwndSource.RemoveHook(WndProc);
                _hwndSource = null;
            }

            _hwnd = IntPtr.Zero;
        }

        public void Dispose() => Detach();

        public static bool DisconnectRdpToConsole(out string message)
        {
            try
            {
                uint pid = unchecked((uint)Environment.ProcessId);
                if (!NativeMethods.ProcessIdToSessionId(pid, out uint sessionId))
                {
                    message = "Não foi possível obter o SessionId atual.";
                    return false;
                }

                string tsconPath = Path.Combine(Environment.SystemDirectory, "tscon.exe");
                var psi = new ProcessStartInfo
                {
                    FileName = tsconPath,
                    Arguments = $"{sessionId} /dest:console",
                    UseShellExecute = !NativeMethods.IsElevated(),
                    CreateNoWindow = NativeMethods.IsElevated()
                };

                if (!NativeMethods.IsElevated())
                    psi.Verb = "runas";

                Process.Start(psi);
                message = $"Sessão {sessionId} sendo devolvida para o Console (GPU física).";
                return true;
            }
            catch (Exception ex)
            {
                message = $"Falha ao executar tscon: {ex.Message}";
                return false;
            }
        }

        public static bool HibernatePc(out string message)
        {
            try
            {
                bool ok = NativeMethods.SetSuspendState(hibernate: true, forceCritical: false, disableWakeEvent: false);
                message = ok
                    ? Loc.Pick("Hibernando PC (0W) mantendo Wake-on-LAN ativo...", "Hibernating PC (0W) with Wake-on-LAN ready...")
                    : Loc.Pick("O Windows recusou a hibernação. Verifique se 'powercfg /hibernate on' está ativo.", "Windows refused to hibernate. Verify 'powercfg /hibernate on' is enabled.");
                return ok;
            }
            catch (Exception ex)
            {
                message = $"Erro ao hibernar PC: {ex.Message}";
                return false;
            }
        }

        public static bool IsCurrentSessionConsole()
        {
            try
            {
                uint pid = unchecked((uint)Environment.ProcessId);
                if (!NativeMethods.ProcessIdToSessionId(pid, out uint sessionId))
                    return true;

                uint consoleId = NativeMethods.WTSGetActiveConsoleSessionId();
                return sessionId == consoleId;
            }
            catch
            {
                return true;
            }
        }

        public static string GetCurrentSessionLabel()
        {
            try
            {
                uint pid = unchecked((uint)Environment.ProcessId);
                if (!NativeMethods.ProcessIdToSessionId(pid, out uint sessionId))
                    return "Sessão ?";

                uint consoleId = NativeMethods.WTSGetActiveConsoleSessionId();
                return sessionId == consoleId
                    ? Loc.Format("Console #{0} (GPU física)", "Console #{0} (Physical GPU)", sessionId)
                    : $"RDP #{sessionId}";
            }
            catch
            {
                return "Sessão ?";
            }
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == NativeMethods.WM_HOTKEY)
            {
                int id = wParam.ToInt32();
                switch (id)
                {
                    case HotkeyIdToggleOverlay:
                    case HotkeyIdToggleOverlayShift:
                    case HotkeyIdToggleOverlayF9:
                        ToggleOverlayHotkeyPressed?.Invoke();
                        handled = true;
                        break;
                    case HotkeyIdQuickPause:
                    case HotkeyIdQuickPauseShift:
                    case HotkeyIdQuickPauseF10:
                        QuickPauseHotkeyPressed?.Invoke();
                        handled = true;
                        break;
                    case HotkeyIdEmergencyResumeAll:
                        EmergencyResumeAllHotkeyPressed?.Invoke();
                        handled = true;
                        break;
                }
            }
            else if (msg == NativeMethods.WM_WTSSESSION_CHANGE)
            {
                int eventType = wParam.ToInt32();
                if (eventType == NativeMethods.WTS_REMOTE_CONNECT)
                {
                    RdpConnected?.Invoke();
                }
                else if (eventType == NativeMethods.WTS_CONSOLE_CONNECT)
                {
                    ConsoleConnected?.Invoke();
                }
                else if (eventType == NativeMethods.WTS_SESSION_LOCK)
                {
                    SessionLocked?.Invoke();
                }
                else if (eventType == NativeMethods.WTS_SESSION_UNLOCK)
                {
                    SessionUnlocked?.Invoke();
                }
            }

            return IntPtr.Zero;
        }
    }
}
