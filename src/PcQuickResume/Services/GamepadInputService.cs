using System;
using System.Diagnostics;
using System.Windows.Threading;
using PcQuickResume.Interop;

namespace PcQuickResume.Services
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
        private readonly DispatcherTimer _timer;
        private readonly int _comboHoldMs;
        private readonly NativeMethods.XInputButtons _primaryCombo;
        private readonly NativeMethods.XInputButtons _altCombo =
            NativeMethods.XInputButtons.LeftShoulder |
            NativeMethods.XInputButtons.RightShoulder |
            NativeMethods.XInputButtons.Back;

        private readonly Stopwatch _comboStopwatch = new Stopwatch();
        private bool _comboArmed = true;
        private ushort _prevButtons;
        private GamepadDirection? _heldDirection;
        private readonly Stopwatch _dirRepeatStopwatch = new Stopwatch();

        public bool IsOverlayOpen { get; set; }

        public event Action? ToggleOverlayRequested;
        public event Action<GamepadDirection>? NavigateDirection;
        public event Action? ActionA;
        public event Action? ActionB;
        public event Action? ActionX;
        public event Action? ActionY;
        public event Action? PrevTab;
        public event Action? NextTab;

        public GamepadInputService(string comboSpec, int comboHoldMs = 450)
        {
            _comboHoldMs = Math.Max(200, comboHoldMs);
            _primaryCombo = ParseCombo(comboSpec);

            _timer = new DispatcherTimer(DispatcherPriority.Input)
            {
                Interval = TimeSpan.FromMilliseconds(25)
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

        private void OnTick(object? sender, EventArgs e)
        {
            NativeMethods.XInputGamepad pad = default;
            bool connected = false;

            for (uint i = 0; i < 4; i++)
            {
                if (NativeMethods.XInputGetState(i, out var state) == 0)
                {
                    pad = state.Gamepad;
                    connected = true;
                    break;
                }
            }

            if (!connected)
            {
                _comboStopwatch.Reset();
                _comboArmed = true;
                _prevButtons = 0;
                _heldDirection = null;
                return;
            }

            var buttons = (NativeMethods.XInputButtons)pad.wButtons;
            bool comboPressed =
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

            if (!IsOverlayOpen)
            {
                _prevButtons = pad.wButtons;
                _heldDirection = null;
                return;
            }

            ushort pressedEdge = (ushort)(pad.wButtons & ~_prevButtons);
            _prevButtons = pad.wButtons;

            if ((pressedEdge & (ushort)NativeMethods.XInputButtons.A) != 0) ActionA?.Invoke();
            if ((pressedEdge & (ushort)NativeMethods.XInputButtons.B) != 0) ActionB?.Invoke();
            if ((pressedEdge & (ushort)NativeMethods.XInputButtons.X) != 0) ActionX?.Invoke();
            if ((pressedEdge & (ushort)NativeMethods.XInputButtons.Y) != 0) ActionY?.Invoke();
            if ((pressedEdge & (ushort)NativeMethods.XInputButtons.LeftShoulder) != 0) PrevTab?.Invoke();
            if ((pressedEdge & (ushort)NativeMethods.XInputButtons.RightShoulder) != 0) NextTab?.Invoke();

            GamepadDirection? currentDir = GetDirection(buttons, pad.sThumbLX, pad.sThumbLY);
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
