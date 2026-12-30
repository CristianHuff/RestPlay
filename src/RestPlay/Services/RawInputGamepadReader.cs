using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using RestPlay.Interop;

namespace RestPlay.Services
{
    internal struct RawHidPadState
    {
        public bool Connected;
        public ushort VendorId;
        public ushort ProductId;
        public string DeviceName;
        public string BackendTag;
        public NativeMethods.XInputButtons Buttons;
        public byte LeftTrigger;
        public byte RightTrigger;
        public short ThumbLX;
        public short ThumbLY;
        public long LastPacketTick;
    }

    internal sealed class RawInputGamepadReader : IDisposable
    {
        private sealed class DeviceMeta
        {
            public IntPtr Handle;
            public ushort VendorId;
            public ushort ProductId;
            public string Name = string.Empty;
            public bool Ignored;
            public bool Is16BitAxes;
            public bool AxesCalibrated;
            public bool HatIsOneBased;
            public bool HatDetected;
        }

        private readonly Dictionary<IntPtr, DeviceMeta> _devices = new Dictionary<IntPtr, DeviceMeta>();
        private HwndSource? _hwndSource;
        private RawHidPadState _latestState;
        private long _latestActiveTick;

        public void Attach(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero)
                return;

            Detach();

            try
            {
                var devices = new[]
                {
                    new NativeMethods.RAWINPUTDEVICE
                    {
                        usUsagePage = 0x01,
                        usUsage = 0x05, // Gamepad
                        dwFlags = NativeMethods.RIDEV_INPUTSINK,
                        hwndTarget = hwnd
                    },
                    new NativeMethods.RAWINPUTDEVICE
                    {
                        usUsagePage = 0x01,
                        usUsage = 0x04, // Joystick
                        dwFlags = NativeMethods.RIDEV_INPUTSINK,
                        hwndTarget = hwnd
                    }
                };

                bool ok = NativeMethods.RegisterRawInputDevices(
                    devices,
                    (uint)devices.Length,
                    (uint)Marshal.SizeOf<NativeMethods.RAWINPUTDEVICE>());

                if (ok)
                {
                    _hwndSource = HwndSource.FromHwnd(hwnd);
                    _hwndSource?.AddHook(WndProc);
                    DiagnosticLogger.Info("RawInput", "Registered RIDEV_INPUTSINK for Gamepad/Joystick.");
                }
            }
            catch (Exception ex)
            {
                DiagnosticLogger.Warn("RawInput", $"Attach failed: {ex.Message}");
            }
        }

        public bool TryGetLatestState(int maxIdleMs, out RawHidPadState state)
        {
            state = _latestState;
            if (!state.Connected)
                return false;

            long age = Environment.TickCount64 - state.LastPacketTick;
            return age <= maxIdleMs;
        }

        public bool HasRecentActiveInput(int windowMs = 200)
        {
            if (_latestActiveTick == 0)
                return false;
            return (Environment.TickCount64 - _latestActiveTick) <= windowMs;
        }

        public object[] GetDiagnosticDevicesSummary()
        {
            return _devices.Values
                .Where(d => !d.Ignored)
                .Select(d => (object)new
                {
                    VendorId = $"0x{d.VendorId:X4}",
                    ProductId = $"0x{d.ProductId:X4}",
                    Name = d.Name,
                    Calibrated = d.AxesCalibrated,
                    Is16Bit = d.Is16BitAxes
                })
                .ToArray();
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == NativeMethods.WM_INPUT)
            {
                ProcessRawInput(lParam);
            }
            return IntPtr.Zero;
        }

        private void ProcessRawInput(IntPtr hRawInput)
        {
            uint headerSize = (uint)Marshal.SizeOf<NativeMethods.RAWINPUTHEADER>();
            uint size = 0;
            if (NativeMethods.GetRawInputData(hRawInput, NativeMethods.RID_INPUT, IntPtr.Zero, ref size, headerSize) != 0 || size < headerSize)
                return;

            IntPtr buffer = Marshal.AllocHGlobal((int)size);
            IntPtr preparsed = IntPtr.Zero;
            try
            {
                if (NativeMethods.GetRawInputData(hRawInput, NativeMethods.RID_INPUT, buffer, ref size, headerSize) != size)
                    return;

                var header = Marshal.PtrToStructure<NativeMethods.RAWINPUTHEADER>(buffer);
                if (header.dwType != NativeMethods.RIM_TYPEHID)
                    return;

                var meta = GetOrCreateDeviceMeta(header.hDevice);
                if (meta.Ignored)
                    return;

                // On x64/x86, RAWHID starts right after RAWINPUTHEADER: dwSizeHid (uint), dwCount (uint), bRawData[1]
                int rawHidOffset = (int)headerSize;
                uint dwSizeHid = unchecked((uint)Marshal.ReadInt32(buffer, rawHidOffset));
                uint dwCount = unchecked((uint)Marshal.ReadInt32(buffer, rawHidOffset + 4));
                if (dwSizeHid == 0 || dwCount == 0)
                    return;

                IntPtr reportPtr = IntPtr.Add(buffer, rawHidOffset + 8);

                uint ppSize = 0;
                NativeMethods.GetRawInputDeviceInfoW(header.hDevice, NativeMethods.RIDI_PREPARSEDDATA, IntPtr.Zero, ref ppSize);
                if (ppSize == 0)
                    return;

                preparsed = Marshal.AllocHGlobal((int)ppSize);
                if (NativeMethods.GetRawInputDeviceInfoW(header.hDevice, NativeMethods.RIDI_PREPARSEDDATA, preparsed, ref ppSize) == uint.MaxValue)
                    return;

                if (NativeMethods.HidP_GetCaps(preparsed, out _) != NativeMethods.HIDP_STATUS_SUCCESS)
                    return;

                ushort[] usages = new ushort[32];
                uint usageLen = (uint)usages.Length;
                int btnStatus = NativeMethods.HidP_GetUsages(
                    NativeMethods.HidP_Input,
                    0x09, // Button usage page
                    0,
                    usages,
                    ref usageLen,
                    preparsed,
                    reportPtr,
                    dwSizeHid);

                ushort[] pressed = (btnStatus == NativeMethods.HIDP_STATUS_SUCCESS && usageLen > 0)
                    ? usages.Take((int)Math.Min(usageLen, (uint)usages.Length)).ToArray()
                    : Array.Empty<ushort>();

                // Hat switch (D-Pad)
                uint dwPov = NativeMethods.JOY_POVCENTERED;
                if (NativeMethods.HidP_GetUsageValue(
                    NativeMethods.HidP_Input, 0x01, 0, 0x39, out uint rawHat, preparsed, reportPtr, dwSizeHid) == NativeMethods.HIDP_STATUS_SUCCESS)
                {
                    if (!meta.HatDetected && pressed.Length == 0)
                    {
                        if (rawHat == 8 || rawHat == 15)
                        {
                            meta.HatIsOneBased = false;
                            meta.HatDetected = true;
                        }
                        else if (rawHat == 0)
                        {
                            meta.HatIsOneBased = true;
                            meta.HatDetected = true;
                        }
                    }

                    if (meta.HatIsOneBased)
                    {
                        if (rawHat >= 1 && rawHat <= 8)
                            dwPov = (rawHat - 1) * 4500u;
                    }
                    else
                    {
                        if (rawHat <= 7)
                            dwPov = rawHat * 4500u;
                    }
                }

                // Axes X (0x30) & Y (0x31)
                short lx = 0;
                short ly = 0;
                if (NativeMethods.HidP_GetUsageValue(NativeMethods.HidP_Input, 0x01, 0, 0x30, out uint rawX, preparsed, reportPtr, dwSizeHid) == NativeMethods.HIDP_STATUS_SUCCESS &&
                    NativeMethods.HidP_GetUsageValue(NativeMethods.HidP_Input, 0x01, 0, 0x31, out uint rawY, preparsed, reportPtr, dwSizeHid) == NativeMethods.HIDP_STATUS_SUCCESS)
                {
                    if (rawX > 255 || rawY > 255)
                        meta.Is16BitAxes = true;

                    if (meta.Is16BitAxes)
                    {
                        if (rawX >= 20000 && rawX <= 45535 && rawY >= 20000 && rawY <= 45535)
                            meta.AxesCalibrated = true;
                        if (meta.AxesCalibrated)
                        {
                            lx = (short)Math.Clamp((int)rawX - 32768, -32767, 32767);
                            ly = (short)Math.Clamp(32767 - (int)rawY, -32767, 32767);
                        }
                    }
                    else
                    {
                        if (rawX >= 96 && rawX <= 160 && rawY >= 96 && rawY <= 160)
                            meta.AxesCalibrated = true;
                        if (meta.AxesCalibrated)
                        {
                            lx = (short)Math.Clamp(((int)rawX - 128) * 256, -32767, 32767);
                            ly = (short)Math.Clamp((128 - (int)rawY) * 256, -32767, 32767);
                        }
                    }
                }

                var mapped = GamepadInputService.MapHidButtons(meta.VendorId, meta.ProductId, pressed, dwPov, out byte lt, out byte rt);

                long now = Environment.TickCount64;
                string label = meta.VendorId switch
                {
                    0x054C => "DS4 / DualSense",
                    0x057E => "Nintendo Switch",
                    0x045E => "Xbox (RawHID)",
                    _ => string.IsNullOrWhiteSpace(meta.Name) ? $"HID {meta.VendorId:X4}:{meta.ProductId:X4}" : meta.Name
                };

                _latestState = new RawHidPadState
                {
                    Connected = true,
                    VendorId = meta.VendorId,
                    ProductId = meta.ProductId,
                    DeviceName = label,
                    BackendTag = $"RawHID {meta.VendorId:X4}:{meta.ProductId:X4}",
                    Buttons = mapped,
                    LeftTrigger = lt,
                    RightTrigger = rt,
                    ThumbLX = lx,
                    ThumbLY = ly,
                    LastPacketTick = now
                };

                if (mapped != NativeMethods.XInputButtons.None || lt > 80 || rt > 80 || GamepadInputService.HasStickDeflection(lx, ly))
                {
                    _latestActiveTick = now;
                }
            }
            catch
            {
                // Ignore malformed HID packets.
            }
            finally
            {
                if (preparsed != IntPtr.Zero)
                    Marshal.FreeHGlobal(preparsed);
                Marshal.FreeHGlobal(buffer);
            }
        }

        private DeviceMeta GetOrCreateDeviceMeta(IntPtr hDevice)
        {
            if (_devices.TryGetValue(hDevice, out var existing))
                return existing;

            var meta = new DeviceMeta { Handle = hDevice };

            uint infoSize = (uint)Marshal.SizeOf<NativeMethods.RID_DEVICE_INFO>();
            IntPtr infoPtr = Marshal.AllocHGlobal((int)infoSize);
            try
            {
                Marshal.WriteInt32(infoPtr, 0, (int)infoSize);
                if (NativeMethods.GetRawInputDeviceInfoW(hDevice, NativeMethods.RIDI_DEVICEINFO, infoPtr, ref infoSize) != uint.MaxValue)
                {
                    var info = Marshal.PtrToStructure<NativeMethods.RID_DEVICE_INFO>(infoPtr);
                    meta.VendorId = (ushort)info.hid.dwVendorId;
                    meta.ProductId = (ushort)info.hid.dwProductId;
                }
            }
            finally
            {
                Marshal.FreeHGlobal(infoPtr);
            }

            uint nameLen = 0;
            NativeMethods.GetRawInputDeviceInfoW(hDevice, NativeMethods.RIDI_DEVICENAME, IntPtr.Zero, ref nameLen);
            if (nameLen > 0)
            {
                IntPtr namePtr = Marshal.AllocHGlobal((int)(nameLen * 2 + 4));
                try
                {
                    if (NativeMethods.GetRawInputDeviceInfoW(hDevice, NativeMethods.RIDI_DEVICENAME, namePtr, ref nameLen) != uint.MaxValue)
                    {
                        meta.Name = Marshal.PtrToStringUni(namePtr) ?? string.Empty;
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(namePtr);
                }
            }

            meta.Ignored = GamepadInputService.IsIgnoredDeviceName(meta.Name);
            _devices[hDevice] = meta;
            return meta;
        }

        public void Detach()
        {
            if (_hwndSource != null)
            {
                _hwndSource.RemoveHook(WndProc);
                _hwndSource = null;
            }
        }

        public void Dispose() => Detach();
    }
}
