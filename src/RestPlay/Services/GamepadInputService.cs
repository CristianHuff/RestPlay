using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using RestPlay.Interop;

namespace RestPlay.Services
{
    public enum GamepadDirection
    {
        Up,
        Down,
        Left,
        Right
    }

    public sealed class GamepadInputService : IDisposable
    {
        private const short StickDeadzone = 16000;
        private static readonly string[] IgnoredDeviceTerms =
        {
            "wheel", "pedal", "shifter", "handbrake", "pxn", "ruito",
            "simagic", "moza", "fanatec", "g29", "g920", "g923", "thrustmaster"
        };

        private readonly DispatcherTimer _timer;
        private readonly int _comboHoldMs;
        private readonly NativeMethods.XInputButtons _primaryCombo;
        private readonly NativeMethods.XInputButtons _switchEasyCombo =
            NativeMethods.XInputButtons.LeftShoulder |
            NativeMethods.XInputButtons.RightShoulder |
            NativeMethods.XInputButtons.DPadDown;
        private readonly NativeMethods.XInputButtons _fastPauseCombo =
            NativeMethods.XInputButtons.LeftShoulder |
            NativeMethods.XInputButtons.RightShoulder |
            NativeMethods.XInputButtons.DPadUp;
        private readonly NativeMethods.XInputButtons _fastResumeCombo =
            NativeMethods.XInputButtons.LeftShoulder |
            NativeMethods.XInputButtons.RightShoulder |
            NativeMethods.XInputButtons.DPadRight;
        private readonly NativeMethods.XInputButtons _altCombo =
            NativeMethods.XInputButtons.LeftShoulder |
            NativeMethods.XInputButtons.RightShoulder |
            NativeMethods.XInputButtons.Back;

        private readonly Stopwatch _comboStopwatch = new Stopwatch();
        private readonly Stopwatch _fastPauseStopwatch = new Stopwatch();
        private readonly Stopwatch _fastResumeStopwatch = new Stopwatch();
        private readonly Stopwatch _guideStopwatch = new Stopwatch();
        private readonly Stopwatch _winMmRescanStopwatch = new Stopwatch();
        private readonly List<(uint Id, NativeMethods.JOYCAPSW Caps)> _winMmPads = new List<(uint, NativeMethods.JOYCAPSW)>();

        private bool _comboArmed = true;
        private bool _fastPauseArmed = true;
        private bool _fastResumeArmed = true;
        private bool _guideArmed = true;
        private ushort _prevButtons;
        private GamepadDirection? _heldDirection;
        private readonly Stopwatch _dirRepeatStopwatch = new Stopwatch();
        private string _activeControllerLabel = "Sem controle";
        private readonly HashSet<uint> _winMmCalibratedIds = new HashSet<uint>();
        private static long _lastPhysicalInputTick;
        private long _overlayOpenedTick;

        public bool IsOverlayOpen { get; set; }
        public bool SwapConfirmCancelButtons { get; set; }
        public string ActiveControllerLabel => _activeControllerLabel;
        public string LastTraceSummary { get; private set; } = string.Empty;

        public event Action? ToggleOverlayRequested;
        public event Action? QuickPauseRequested;
        public event Action? QuickResumeLastRequested;
        public event Action<GamepadDirection>? NavigateDirection;
        public event Action? ActionA;
        public event Action? ActionB;
        public event Action? ActionX;
        public event Action? ActionY;
        public event Action? PrevTab;
        public event Action? NextTab;
        public event Action<string>? ControllerStatusChanged;
        public event Action<string>? DiagnosticTraceChanged;

        public static void MarkPhysicalInput()
        {
            System.Threading.Interlocked.Exchange(ref _lastPhysicalInputTick, Environment.TickCount64);
        }

        public static bool HasRecentPhysicalInput(int windowMs = 450)
        {
            long last = System.Threading.Interlocked.Read(ref _lastPhysicalInputTick);
            if (last == 0)
                return false;
            return (Environment.TickCount64 - last) <= windowMs;
        }

        public void NotifyOverlayOpened()
        {
            _overlayOpenedTick = Environment.TickCount64;
            _heldDirection = null;
            _dirRepeatStopwatch.Reset();
            DiagnosticLogger.Info("Gamepad", "Overlay opened (240ms edge guard armed).");
        }

        private struct UnifiedPadState
        {
            public bool Connected;
            public string DeviceName;
            public NativeMethods.XInputButtons Buttons;
            public short ThumbLX;
            public short ThumbLY;
        }

        public GamepadInputService(string comboSpec, int comboHoldMs = 350)
        {
            _comboHoldMs = Math.Max(200, Math.Min(comboHoldMs, 400));
            _primaryCombo = ParseCombo(comboSpec);

            _timer = new DispatcherTimer(DispatcherPriority.Input)
            {
                Interval = TimeSpan.FromMilliseconds(25)
            };
            _timer.Tick += OnTick;
        }

        public void Start()
        {
            RefreshWinMmDevices();
            _winMmRescanStopwatch.Restart();
            _timer.Start();
        }

        public void Stop() => _timer.Stop();

        public void Dispose()
        {
            _timer.Stop();
            _timer.Tick -= OnTick;
        }

        public static bool HasStickDeflection(short lx, short ly) =>
            Math.Abs((int)lx) > StickDeadzone || Math.Abs((int)ly) > StickDeadzone;

        private void OnTick(object? sender, EventArgs e)
        {
            if (_winMmRescanStopwatch.ElapsedMilliseconds >= 2000)
            {
                RefreshWinMmDevices();
                _winMmRescanStopwatch.Restart();
            }

            UnifiedPadState pad = ReadUnifiedPadState();
            string newLabel = pad.Connected ? pad.DeviceName : "Sem controle";
            if (!string.Equals(newLabel, _activeControllerLabel, StringComparison.Ordinal))
            {
                _activeControllerLabel = newLabel;
                ControllerStatusChanged?.Invoke(_activeControllerLabel);
            }

            if (!pad.Connected)
            {
                _comboStopwatch.Reset();
                _fastPauseStopwatch.Reset();
                _fastResumeStopwatch.Reset();
                _guideStopwatch.Reset();
                _comboArmed = true;
                _fastPauseArmed = true;
                _fastResumeArmed = true;
                _guideArmed = true;
                _prevButtons = 0;
                _heldDirection = null;
                return;
            }

            var buttons = pad.Buttons;
            bool comboPressed =
                (buttons & _switchEasyCombo) == _switchEasyCombo ||
                (buttons & _primaryCombo) == _primaryCombo ||
                (buttons & _altCombo) == _altCombo;

            if (comboPressed)
            {
                if (!_comboStopwatch.IsRunning)
                    _comboStopwatch.Restart();

                if (_comboArmed && _comboStopwatch.ElapsedMilliseconds >= _comboHoldMs)
                {
                    _comboArmed = false;
                    ToggleOverlayRequested?.Invoke();
                }
            }
            else
            {
                _comboStopwatch.Reset();
                _comboArmed = true;
            }

            // Fast Pause: L + R + Cima (350ms)
            if ((buttons & _fastPauseCombo) == _fastPauseCombo)
            {
                if (!_fastPauseStopwatch.IsRunning)
                    _fastPauseStopwatch.Restart();

                if (_fastPauseArmed && _fastPauseStopwatch.ElapsedMilliseconds >= _comboHoldMs)
                {
                    _fastPauseArmed = false;
                    QuickPauseRequested?.Invoke();
                }
            }
            else
            {
                _fastPauseStopwatch.Reset();
                _fastPauseArmed = true;
            }

            // Fast Resume último slot: L + R + Direita (350ms)
            if ((buttons & _fastResumeCombo) == _fastResumeCombo)
            {
                if (!_fastResumeStopwatch.IsRunning)
                    _fastResumeStopwatch.Restart();

                if (_fastResumeArmed && _fastResumeStopwatch.ElapsedMilliseconds >= _comboHoldMs)
                {
                    _fastResumeArmed = false;
                    QuickResumeLastRequested?.Invoke();
                }
            }
            else
            {
                _fastResumeStopwatch.Reset();
                _fastResumeArmed = true;
            }

            // Botão Home/PS/Guide segurado por 550ms também abre/fecha o Overlay.
            if (buttons.HasFlag(NativeMethods.XInputButtons.Guide))
            {
                if (!_guideStopwatch.IsRunning)
                    _guideStopwatch.Restart();

                if (_guideArmed && _guideStopwatch.ElapsedMilliseconds >= 550)
                {
                    _guideArmed = false;
                    ToggleOverlayRequested?.Invoke();
                }
            }
            else
            {
                _guideStopwatch.Reset();
                _guideArmed = true;
            }

            ushort rawButtons = (ushort)buttons;
            bool hasStickMotion = HasStickDeflection(pad.ThumbLX, pad.ThumbLY);
            if (rawButtons != 0 || hasStickMotion)
            {
                MarkPhysicalInput();
            }

            if (!IsOverlayOpen)
            {
                _prevButtons = rawButtons;
                _heldDirection = null;
                return;
            }

            if ((Environment.TickCount64 - _overlayOpenedTick) < 240)
            {
                _prevButtons = rawButtons;
                _heldDirection = null;
                return;
            }

            ushort pressedEdge = (ushort)(rawButtons & ~_prevButtons);
            _prevButtons = rawButtons;

            if (pressedEdge != 0)
            {
                string trace = $"{pad.DeviceName} | btn={((NativeMethods.XInputButtons)pressedEdge)} | LX={pad.ThumbLX} LY={pad.ThumbLY}";
                LastTraceSummary = trace;
                DiagnosticTraceChanged?.Invoke(trace);
                DiagnosticLogger.Info("Gamepad", trace);
            }

            bool pressedA = (pressedEdge & (ushort)NativeMethods.XInputButtons.A) != 0;
            bool pressedB = (pressedEdge & (ushort)NativeMethods.XInputButtons.B) != 0;

            if (SwapConfirmCancelButtons)
            {
                if (pressedA) ActionB?.Invoke();
                if (pressedB) ActionA?.Invoke();
            }
            else
            {
                if (pressedA) ActionA?.Invoke();
                if (pressedB) ActionB?.Invoke();
            }

            if ((pressedEdge & (ushort)NativeMethods.XInputButtons.X) != 0) ActionX?.Invoke();
            if ((pressedEdge & (ushort)NativeMethods.XInputButtons.Y) != 0) ActionY?.Invoke();
            if ((pressedEdge & (ushort)NativeMethods.XInputButtons.LeftShoulder) != 0) PrevTab?.Invoke();
            if ((pressedEdge & (ushort)NativeMethods.XInputButtons.RightShoulder) != 0) NextTab?.Invoke();

            GamepadDirection? currentDir = GetDirection(buttons, pad.ThumbLX, pad.ThumbLY);
            if (currentDir == null)
            {
                _heldDirection = null;
                _dirRepeatStopwatch.Reset();
                return;
            }

            if (_heldDirection != currentDir)
            {
                _heldDirection = currentDir;
                _dirRepeatStopwatch.Restart();
                NavigateDirection?.Invoke(currentDir.Value);
            }
            else if (_dirRepeatStopwatch.ElapsedMilliseconds >= 180)
            {
                _dirRepeatStopwatch.Restart();
                NavigateDirection?.Invoke(currentDir.Value);
            }
        }

        private UnifiedPadState ReadUnifiedPadState()
        {
            UnifiedPadState firstConnected = default;
            bool hasXInput = false;

            // 1. XInput (Xbox / ViGEm Xbox 360)
            for (uint i = 0; i < 4; i++)
            {
                if (NativeMethods.XInputGetState(i, out var state) == 0)
                {
                    hasXInput = true;
                    var candidate = new UnifiedPadState
                    {
                        Connected = true,
                        DeviceName = $"Xbox (XInput #{i})",
                        Buttons = (NativeMethods.XInputButtons)state.Gamepad.wButtons,
                        ThumbLX = state.Gamepad.sThumbLX,
                        ThumbLY = state.Gamepad.sThumbLY
                    };

                    bool hasInput =
                        candidate.Buttons != NativeMethods.XInputButtons.None ||
                        HasStickDeflection(candidate.ThumbLX, candidate.ThumbLY);

                    if (hasInput)
                        return candidate;

                    if (!firstConnected.Connected)
                        firstConnected = candidate;
                }
            }

            // 2. WinMM / DirectInput (DS4 / Switch Pro emulado pelo Sunshine)
            uint cbSize = (uint)Marshal.SizeOf<NativeMethods.JOYINFOEX>();
            foreach (var (id, caps) in _winMmPads)
            {
                // Se já lemos um controle XInput ativo, ignora WinMM que não seja Sony/Nintendo
                // para evitar leitura duplicada (ex.: 8BitDo, Gamesir, Logitech, Redragon).
                if (hasXInput && caps.wMid != 0x054C && caps.wMid != 0x057E)
                    continue;

                var info = new NativeMethods.JOYINFOEX
                {
                    dwSize = cbSize,
                    dwFlags = NativeMethods.JOY_RETURNALL
                };

                if (NativeMethods.joyGetPosEx(id, ref info) != 0)
                    continue;

                var mappedButtons = MapWinMmButtons(caps.wMid, info.dwButtons, info.dwPOV);

                // Gate analógico até observar uma leitura próxima ao centro (20000..45535).
                bool isCentered = info.dwXpos >= 20000 && info.dwXpos <= 45535 &&
                                  info.dwYpos >= 20000 && info.dwYpos <= 45535;
                if (isCentered)
                    _winMmCalibratedIds.Add(id);

                short lx = 0;
                short ly = 0;
                if (_winMmCalibratedIds.Contains(id))
                {
                    lx = (short)Math.Clamp((int)info.dwXpos - 32768, -32767, 32767);
                    ly = (short)Math.Clamp(32767 - (int)info.dwYpos, -32767, 32767);
                }

                string label = caps.wMid switch
                {
                    0x054C => "DS4 / Switch (Sunshine)",
                    0x057E => "Nintendo Switch",
                    _ => string.IsNullOrWhiteSpace(caps.szPname) ? $"Gamepad HID #{id}" : caps.szPname
                };

                var candidate = new UnifiedPadState
                {
                    Connected = true,
                    DeviceName = label,
                    Buttons = mappedButtons,
                    ThumbLX = lx,
                    ThumbLY = ly
                };

                bool hasInput =
                    mappedButtons != NativeMethods.XInputButtons.None ||
                    HasStickDeflection(lx, ly);

                if (hasInput)
                    return candidate;

                if (!firstConnected.Connected)
                    firstConnected = candidate;
            }

            return firstConnected;
        }

        private void RefreshWinMmDevices()
        {
            _winMmPads.Clear();
            uint numDevs = Math.Min(NativeMethods.joyGetNumDevs(), 16);
            uint cbCaps = (uint)Marshal.SizeOf<NativeMethods.JOYCAPSW>();

            for (uint i = 0; i < numDevs; i++)
            {
                if (NativeMethods.joyGetDevCapsW(new UIntPtr(i), out var caps, cbCaps) != 0)
                    continue;

                // Ignora volantes, pedais e periféricos de sim racing sem POV / poucos botões.
                if ((caps.wCaps & NativeMethods.JOYCAPS_HASPOV) == 0 || caps.wNumButtons < 10)
                    continue;

                string lowerName = (caps.szPname ?? string.Empty).ToLowerInvariant();
                if (IgnoredDeviceTerms.Any(term => lowerName.Contains(term)))
                    continue;

                _winMmPads.Add((i, caps));
            }
        }

        internal static NativeMethods.XInputButtons MapWinMmButtons(ushort vendorId, uint dwButtons, uint dwPov)
        {
            var result = NativeMethods.XInputButtons.None;

            // POV Hat (0..35900, 0xFFFF = neutro)
            if (dwPov != NativeMethods.JOY_POVCENTERED && dwPov < 36000)
            {
                if (dwPov <= 4500 || dwPov >= 31500)
                    result |= NativeMethods.XInputButtons.DPadUp;
                if (dwPov >= 4500 && dwPov <= 13500)
                    result |= NativeMethods.XInputButtons.DPadRight;
                if (dwPov >= 13500 && dwPov <= 22500)
                    result |= NativeMethods.XInputButtons.DPadDown;
                if (dwPov >= 22500 && dwPov <= 31500)
                    result |= NativeMethods.XInputButtons.DPadLeft;
            }

            if (vendorId == 0x054C)
            {
                // Sony DualShock 4 / DualSense (Sunshine auto-seleciona DS4 para Nintendo Switch!)
                if ((dwButtons & (1u << 0)) != 0) result |= NativeMethods.XInputButtons.X;             // Square
                if ((dwButtons & (1u << 1)) != 0) result |= NativeMethods.XInputButtons.A;             // Cross
                if ((dwButtons & (1u << 2)) != 0) result |= NativeMethods.XInputButtons.B;             // Circle
                if ((dwButtons & (1u << 3)) != 0) result |= NativeMethods.XInputButtons.Y;             // Triangle
                if ((dwButtons & (1u << 4)) != 0) result |= NativeMethods.XInputButtons.LeftShoulder;  // L1
                if ((dwButtons & (1u << 5)) != 0) result |= NativeMethods.XInputButtons.RightShoulder; // R1
                if ((dwButtons & (1u << 8)) != 0) result |= NativeMethods.XInputButtons.Back;          // Share/Select
                if ((dwButtons & (1u << 9)) != 0) result |= NativeMethods.XInputButtons.Start;         // Options/Start
                if ((dwButtons & (1u << 10)) != 0) result |= NativeMethods.XInputButtons.LeftThumb;    // L3
                if ((dwButtons & (1u << 11)) != 0) result |= NativeMethods.XInputButtons.RightThumb;   // R3
                if ((dwButtons & (1u << 12)) != 0) result |= NativeMethods.XInputButtons.Guide;        // PS / Home
            }
            else if (vendorId == 0x057E)
            {
                // Nintendo Switch Pro direto
                if ((dwButtons & (1u << 0)) != 0) result |= NativeMethods.XInputButtons.A;             // South (B)
                if ((dwButtons & (1u << 1)) != 0) result |= NativeMethods.XInputButtons.B;             // East (A)
                if ((dwButtons & (1u << 2)) != 0) result |= NativeMethods.XInputButtons.X;             // West (Y)
                if ((dwButtons & (1u << 3)) != 0) result |= NativeMethods.XInputButtons.Y;             // North (X)
                if ((dwButtons & (1u << 4)) != 0) result |= NativeMethods.XInputButtons.LeftShoulder;  // L
                if ((dwButtons & (1u << 5)) != 0) result |= NativeMethods.XInputButtons.RightShoulder; // R
                if ((dwButtons & (1u << 8)) != 0) result |= NativeMethods.XInputButtons.Back;          // Minus
                if ((dwButtons & (1u << 9)) != 0) result |= NativeMethods.XInputButtons.Start;         // Plus
                if ((dwButtons & (1u << 10)) != 0) result |= NativeMethods.XInputButtons.LeftThumb;    // L3
                if ((dwButtons & (1u << 11)) != 0) result |= NativeMethods.XInputButtons.RightThumb;   // R3
                if ((dwButtons & (1u << 12)) != 0) result |= NativeMethods.XInputButtons.Guide;        // Home
            }
            else if (vendorId is 0x0079 or 0x046D or 0x0810 or 0x2563)
            {
                // Gamepads DirectInput comuns (DragonRise, Logitech, Twin USB, ShanWan)
                if ((dwButtons & (1u << 0)) != 0) result |= NativeMethods.XInputButtons.X;
                if ((dwButtons & (1u << 1)) != 0) result |= NativeMethods.XInputButtons.A;
                if ((dwButtons & (1u << 2)) != 0) result |= NativeMethods.XInputButtons.B;
                if ((dwButtons & (1u << 3)) != 0) result |= NativeMethods.XInputButtons.Y;
                if ((dwButtons & (1u << 4)) != 0) result |= NativeMethods.XInputButtons.LeftShoulder;
                if ((dwButtons & (1u << 5)) != 0) result |= NativeMethods.XInputButtons.RightShoulder;
                if ((dwButtons & (1u << 8)) != 0) result |= NativeMethods.XInputButtons.Back;
                if ((dwButtons & (1u << 9)) != 0) result |= NativeMethods.XInputButtons.Start;
                if ((dwButtons & (1u << 10)) != 0) result |= NativeMethods.XInputButtons.LeftThumb;
                if ((dwButtons & (1u << 11)) != 0) result |= NativeMethods.XInputButtons.RightThumb;
            }
            else
            {
                // Gamepad HID genérico
                if ((dwButtons & (1u << 0)) != 0) result |= NativeMethods.XInputButtons.A;
                if ((dwButtons & (1u << 1)) != 0) result |= NativeMethods.XInputButtons.B;
                if ((dwButtons & (1u << 2)) != 0) result |= NativeMethods.XInputButtons.X;
                if ((dwButtons & (1u << 3)) != 0) result |= NativeMethods.XInputButtons.Y;
                if ((dwButtons & (1u << 4)) != 0) result |= NativeMethods.XInputButtons.LeftShoulder;
                if ((dwButtons & (1u << 5)) != 0) result |= NativeMethods.XInputButtons.RightShoulder;
                if ((dwButtons & (1u << 6)) != 0) result |= NativeMethods.XInputButtons.Back;
                if ((dwButtons & (1u << 7)) != 0) result |= NativeMethods.XInputButtons.Start;
                if ((dwButtons & (1u << 8)) != 0) result |= NativeMethods.XInputButtons.LeftThumb;
                if ((dwButtons & (1u << 9)) != 0) result |= NativeMethods.XInputButtons.RightThumb;
            }

            return result;
        }

        public string BuildControllersDiagnosticJson()
        {
            var xinputSlots = new List<object>();
            for (uint i = 0; i < 4; i++)
            {
                bool connected = NativeMethods.XInputGetState(i, out var state) == 0;
                xinputSlots.Add(new
                {
                    Slot = i,
                    Connected = connected,
                    Buttons = connected ? state.Gamepad.wButtons : 0,
                    ThumbLX = connected ? state.Gamepad.sThumbLX : 0,
                    ThumbLY = connected ? state.Gamepad.sThumbLY : 0
                });
            }

            var winMmList = _winMmPads.Select(p => new
            {
                Id = p.Id,
                Name = p.Caps.szPname ?? string.Empty,
                VendorId = $"0x{p.Caps.wMid:X4}",
                ProductId = $"0x{p.Caps.wPid:X4}",
                NumButtons = p.Caps.wNumButtons,
                Calibrated = _winMmCalibratedIds.Contains(p.Id)
            }).ToList();

            return System.Text.Json.JsonSerializer.Serialize(new
            {
                ActiveLabel = _activeControllerLabel,
                LastTrace = LastTraceSummary,
                SwapConfirmCancel = SwapConfirmCancelButtons,
                XInput = xinputSlots,
                WinMM = winMmList
            }, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
        }

        private static GamepadDirection? GetDirection(NativeMethods.XInputButtons buttons, short lx, short ly)
        {
            if (buttons.HasFlag(NativeMethods.XInputButtons.DPadUp) || ly > StickDeadzone)
                return GamepadDirection.Up;
            if (buttons.HasFlag(NativeMethods.XInputButtons.DPadDown) || ly < -StickDeadzone)
                return GamepadDirection.Down;
            if (buttons.HasFlag(NativeMethods.XInputButtons.DPadLeft) || lx < -StickDeadzone)
                return GamepadDirection.Left;
            if (buttons.HasFlag(NativeMethods.XInputButtons.DPadRight) || lx > StickDeadzone)
                return GamepadDirection.Right;
            return null;
        }

        private static NativeMethods.XInputButtons ParseCombo(string comboSpec)
        {
            var result = NativeMethods.XInputButtons.None;
            if (!string.IsNullOrWhiteSpace(comboSpec))
            {
                foreach (var part in comboSpec.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (Enum.TryParse<NativeMethods.XInputButtons>(part, ignoreCase: true, out var btn))
                        result |= btn;
                }
            }

            return result == NativeMethods.XInputButtons.None
                ? NativeMethods.XInputButtons.Back | NativeMethods.XInputButtons.RightThumb
                : result;
        }
    }
}
