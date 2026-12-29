using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows.Threading;
using RestPlay.Interop;

namespace RestPlay.Services
{
    public sealed class InputGuardService : IDisposable
    {
        private const uint RawUsLayoutNoAccents = 0x04090409u;
        private const uint PtBrUsIntlLayout = 0xF0010416u;
        private const uint UsIntlHighWord = 0xF001u;
        private const long DefaultCooldownMs = 400;

        private readonly DispatcherTimer _timer;
        private readonly Dictionary<string, Stopwatch> _cooldowns = new Dictionary<string, Stopwatch>(StringComparer.OrdinalIgnoreCase);
        private readonly object _cooldownLock = new object();

        private bool _toggleLatched;
        private bool _pauseLatched;
        private bool _resumeAllLatched;
        private IntPtr _preferredAccentLayout = IntPtr.Zero;

        public event Action? ToggleOverlayRequested;
        public event Action? QuickPauseRequested;
        public event Action? EmergencyResumeAllRequested;

        public InputGuardService()
        {
            CapturePreferredLayout();

            _timer = new DispatcherTimer(DispatcherPriority.Input)
            {
                Interval = TimeSpan.FromMilliseconds(30)
            };
            _timer.Tick += OnTick;
        }

        public void Start() => _timer.Start();

        public void Stop() => _timer.Stop();

        public void Dispose()
        {
            _timer.Stop();
            _timer.Tick -= OnTick;
        }

        public bool TryTriggerWithCooldown(string actionKey, long cooldownMs = DefaultCooldownMs)
        {
            lock (_cooldownLock)
            {
                if (_cooldowns.TryGetValue(actionKey, out var sw))
                {
                    if (sw.ElapsedMilliseconds < cooldownMs)
                        return false;
                    sw.Restart();
                    return true;
                }

                _cooldowns[actionKey] = Stopwatch.StartNew();
                return true;
            }
        }

        internal static bool IsIntrusiveRawUsLayout(IntPtr hkl)
        {
            uint low32 = unchecked((uint)hkl.ToInt64());
            return low32 == RawUsLayoutNoAccents;
        }

        internal static IntPtr SelectPreferredAccentLayout(IntPtr[] layouts)
        {
            if (layouts == null || layouts.Length == 0)
                return IntPtr.Zero;

            // 1. PT-BR com US-International (0xF0010416)
            foreach (var hkl in layouts)
            {
                if (unchecked((uint)hkl.ToInt64()) == PtBrUsIntlLayout)
                    return hkl;
            }

            // 2. Qualquer US-International (high word == 0xF001)
            foreach (var hkl in layouts)
            {
                uint low32 = unchecked((uint)hkl.ToInt64());
                if ((low32 >> 16) == UsIntlHighWord)
                    return hkl;
            }

            // 3. Qualquer layout que não seja o en-US bruto sem dead keys (0x04090409)
            foreach (var hkl in layouts)
            {
                if (!IsIntrusiveRawUsLayout(hkl))
                    return hkl;
            }

            return IntPtr.Zero;
        }

        public void CapturePreferredLayout()
        {
            try
            {
                int count = NativeMethods.GetKeyboardLayoutList(0, null);
                if (count <= 0)
                    return;

                var list = new IntPtr[count];
                int read = NativeMethods.GetKeyboardLayoutList(count, list);
                if (read > 0)
                {
                    _preferredAccentLayout = SelectPreferredAccentLayout(list.Take(read).ToArray());
                }
            }
            catch
            {
                // Best effort.
            }
        }

        public string RestoreKeyboardAndCursor(bool unloadIntrusiveUsLayout = true)
        {
            int unloadedCount = 0;

            try
            {
                // 1. Libera mouse preso por jogos (ClipCursor)
                NativeMethods.ClipCursor(IntPtr.Zero);
            }
            catch
            {
            }

            try
            {
                int count = NativeMethods.GetKeyboardLayoutList(0, null);
                if (count > 0)
                {
                    var list = new IntPtr[count];
                    int read = NativeMethods.GetKeyboardLayoutList(count, list);
                    var currentLayouts = list.Take(read).ToArray();

                    IntPtr target = _preferredAccentLayout;
                    if (target == IntPtr.Zero || IsIntrusiveRawUsLayout(target))
                        target = SelectPreferredAccentLayout(currentLayouts);

                    if (target != IntPtr.Zero)
                    {
                        _preferredAccentLayout = target;
                        NativeMethods.ActivateKeyboardLayout(target, NativeMethods.KLF_ACTIVATE);

                        IntPtr fg = NativeMethods.GetForegroundWindow();
                        if (fg != IntPtr.Zero)
                        {
                            NativeMethods.PostMessageW(fg, NativeMethods.WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, target);
                        }
                    }

                    if (unloadIntrusiveUsLayout && currentLayouts.Length >= 2)
                    {
                        foreach (var hkl in currentLayouts)
                        {
                            if (IsIntrusiveRawUsLayout(hkl))
                            {
                                try
                                {
                                    if (NativeMethods.UnloadKeyboardLayout(hkl))
                                        unloadedCount++;
                                }
                                catch
                                {
                                    // Pode falhar se o jogo em primeiro plano ainda segurar o HKL.
                                }
                            }
                        }
                    }
                }
            }
            catch
            {
                // Best effort.
            }

            if (unloadedCount > 0)
                return Loc.Format(
                    "Cursor liberado e acentos restaurados ({0} layout en-US intruso removido).",
                    "Cursor unlocked and keyboard layout restored ({0} intrusive en-US layout removed).",
                    unloadedCount);

            return Loc.Pick(
                "Cursor liberado e layout de teclado com acentos ativado.",
                "Cursor unlocked and preferred keyboard layout restored.");
        }

        private void OnTick(object? sender, EventArgs e)
        {
            bool ctrl = NativeMethods.IsKeyDown(NativeMethods.VK_CONTROL);
            bool shift = NativeMethods.IsKeyDown(NativeMethods.VK_SHIFT);
            bool alt = NativeMethods.IsKeyDown(NativeMethods.VK_MENU);
            bool lAlt = NativeMethods.IsKeyDown(NativeMethods.VK_LMENU);
            bool rAlt = NativeMethods.IsKeyDown(NativeMethods.VK_RMENU); // AltGr no US-International!

            // Abrir/Fechar Overlay: Ctrl+Shift+Q, Ctrl+F9 ou LeftCtrl+LeftAlt+Q (ignorando AltGr)
            bool toggleNow =
                (ctrl && shift && !alt && NativeMethods.IsKeyDown('Q')) ||
                (ctrl && !alt && NativeMethods.IsKeyDown(NativeMethods.VK_F9)) ||
                (ctrl && lAlt && !rAlt && !shift && NativeMethods.IsKeyDown('Q'));

            if (toggleNow)
            {
                if (!_toggleLatched)
                {
                    _toggleLatched = true;
                    if (TryTriggerWithCooldown("toggle"))
                        ToggleOverlayRequested?.Invoke();
                }
            }
            else
            {
                _toggleLatched = false;
            }

            // Pausa rápida: Ctrl+Shift+P, Ctrl+F10 ou LeftCtrl+LeftAlt+P (ignorando AltGr)
            bool pauseNow =
                (ctrl && shift && !alt && NativeMethods.IsKeyDown('P')) ||
                (ctrl && !alt && NativeMethods.IsKeyDown(NativeMethods.VK_F10)) ||
                (ctrl && lAlt && !rAlt && !shift && NativeMethods.IsKeyDown('P'));

            if (pauseNow)
            {
                if (!_pauseLatched)
                {
                    _pauseLatched = true;
                    if (TryTriggerWithCooldown("pause"))
                        QuickPauseRequested?.Invoke();
                }
            }
            else
            {
                _pauseLatched = false;
            }

            // Emergência: Ctrl+Alt+Shift+R
            bool resumeAllNow = ctrl && alt && shift && NativeMethods.IsKeyDown('R');
            if (resumeAllNow)
            {
                if (!_resumeAllLatched)
                {
                    _resumeAllLatched = true;
                    if (TryTriggerWithCooldown("resume_all"))
                        EmergencyResumeAllRequested?.Invoke();
                }
            }
            else
            {
                _resumeAllLatched = false;
            }
        }
    }
}
