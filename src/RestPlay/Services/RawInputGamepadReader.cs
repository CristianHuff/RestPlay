using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Interop;
using RestPlay.Interop;

namespace RestPlay.Services
{
    internal struct RawHidPadState
    {
        public bool Connected;
        public IntPtr DeviceHandle;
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
            public string RawPath = string.Empty;
            public string DisplayName = string.Empty;
            public bool Ignored;
            public int MaxButtonUsage;
            public bool Is16BitAxes;
            public bool AxesCalibrated;
            public int SwitchCenterX;
            public int SwitchCenterY;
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

        public void RefreshConnectedDevices()
        {
            try
            {
                uint numDevices = 0;
                uint cbSize = (uint)Marshal.SizeOf<NativeMethods.RAWINPUTDEVICELIST>();
                if (NativeMethods.GetRawInputDeviceList(null, ref numDevices, cbSize) != 0 || numDevices == 0)
                    return;

                var list = new NativeMethods.RAWINPUTDEVICELIST[numDevices];
                if (NativeMethods.GetRawInputDeviceList(list, ref numDevices, cbSize) == uint.MaxValue)
                    return;

                var present = new HashSet<IntPtr>();
                for (int i = 0; i < numDevices; i++)
                {
                    if (list[i].dwType == NativeMethods.RIM_TYPEHID)
                        present.Add(list[i].hDevice);
                }

                // Prune unplugged devices
                var stale = _devices.Keys.Where(h => !present.Contains(h)).ToList();
                foreach (var h in stale)
                    _devices.Remove(h);

                if (_latestState.Connected && !present.Contains(_latestState.DeviceHandle))
                {
                    _latestState = default;
                }
            }
            catch
            {
                // Ignore transient device enumeration errors.
            }
        }

        public bool HasActiveDeviceForVendor(ushort vendorId)
        {
            if (vendorId == 0)
                return false;
            return _devices.Values.Any(d => !d.Ignored && d.VendorId == vendorId);
        }

        public bool TryGetLatestState(int maxIdleMs, out RawHidPadState state)
        {
            state = _latestState;
            if (!state.Connected)
                return false;

            long age = Environment.TickCount64 - state.LastPacketTick;
            if (age > maxIdleMs)
            {
                // Keep event-driven BLE controllers shown as connected with neutral inputs if still present.
                if (_devices.ContainsKey(state.DeviceHandle))
                {
                    state.Buttons = NativeMethods.XInputButtons.None;
                    state.LeftTrigger = 0;
                    state.RightTrigger = 0;
                    state.ThumbLX = 0;
                    state.ThumbLY = 0;
                    return true;
                }
                return false;
            }

            return true;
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
                    Name = d.DisplayName,
                    MaxButtonUsage = d.MaxButtonUsage,
                    Calibrated = d.AxesCalibrated || d.SwitchCenterX != 0,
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

                int rawHidOffset = (int)headerSize;
                uint dwSizeHid = unchecked((uint)Marshal.ReadInt32(buffer, rawHidOffset));
                uint dwCount = unchecked((uint)Marshal.ReadInt32(buffer, rawHidOffset + 4));
                if (dwSizeHid == 0 || dwCount == 0)
                    return;

                IntPtr reportPtr = IntPtr.Add(buffer, rawHidOffset + 8);
                byte[] reportBytes = new byte[dwSizeHid];
                Marshal.Copy(reportPtr, reportBytes, 0, (int)dwSizeHid);

                // Path A: Nintendo Switch Pro / Joy-Con native protocol (0x30 / 0x21 / 0x3F)
                if (meta.VendorId == 0x057E)
                {
                    if (ControllerProtocolDecoder.TryDecodeNintendoSwitch(
                        meta.ProductId,
                        reportBytes,
                        ref meta.SwitchCenterX,
                        ref meta.SwitchCenterY,
                        out var swDecoded))
                    {
                        if (!swDecoded.Valid)
                            return;

                        UpdateState(meta, swDecoded.Buttons, swDecoded.LeftTrigger, swDecoded.RightTrigger, swDecoded.ThumbLX, swDecoded.ThumbLY);
                        return;
                    }
                }

                // Path B: Sony DualShock 4 / DualSense native protocol (USB / Dongle / Bluetooth)
                if (meta.VendorId == 0x054C)
                {
                    if (ControllerProtocolDecoder.TryDecodeSony(meta.ProductId, reportBytes, out var sonyDecoded))
                    {
                        if (!sonyDecoded.Valid)
                            return;

                        UpdateState(meta, sonyDecoded.Buttons, sonyDecoded.LeftTrigger, sonyDecoded.RightTrigger, sonyDecoded.ThumbLX, sonyDecoded.ThumbLY);
                        return;
                    }
                }

                // Path C: Standard HID (Xbox BLE/USB, 8BitDo, GameSir, Logitech, Generic DirectInput)
                uint ppSize = 0;
                NativeMethods.GetRawInputDeviceInfoW(header.hDevice, NativeMethods.RIDI_PREPARSEDDATA, IntPtr.Zero, ref ppSize);
                if (ppSize == 0)
                    return;

                preparsed = Marshal.AllocHGlobal((int)ppSize);
                if (NativeMethods.GetRawInputDeviceInfoW(header.hDevice, NativeMethods.RIDI_PREPARSEDDATA, preparsed, ref ppSize) == uint.MaxValue)
                    return;

                if (NativeMethods.HidP_GetCaps(preparsed, out var caps) != NativeMethods.HIDP_STATUS_SUCCESS)
                    return;

                if (caps.NumberInputButtonCaps == 0)
                    return;

                if (meta.MaxButtonUsage == 0)
                    meta.MaxButtonUsage = ReadMaxButtonUsage(preparsed, caps.NumberInputButtonCaps);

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

                // Ignore non-button telemetry / battery / vendor reports without clearing held buttons
                if (btnStatus != NativeMethods.HIDP_STATUS_SUCCESS)
                    return;

                ushort[] pressed = usageLen > 0
                    ? usages.Take((int)Math.Min(usageLen, (uint)usages.Length)).ToArray()
                    : Array.Empty<ushort>();

                // Hat switch (D-Pad)
                uint dwPov = NativeMethods.JOY_POVCENTERED;
                if (NativeMethods.HidP_GetUsageValue(
                    NativeMethods.HidP_Input, 0x01, 0, 0x39, out uint rawHat, preparsed, reportPtr, dwSizeHid) == NativeMethods.HIDP_STATUS_SUCCESS)
                {
                    if (rawHat >= 8)
                    {
                        meta.HatIsOneBased = false;
                        meta.HatDetected = true;
                    }
                    else if (!meta.HatDetected && rawHat == 0 && pressed.Length == 0)
                    {
                        meta.HatIsOneBased = true;
                        meta.HatDetected = true;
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

                bool isBle15Button = meta.MaxButtonUsage >= 15 ||
                                     (meta.VendorId == 0x045E && meta.ProductId is 0x02E0 or 0x0B13 or 0x0B20 or 0x0B22);
                var mapped = GamepadInputService.MapHidButtons(
                    meta.VendorId,
                    meta.ProductId,
                    pressed,
                    dwPov,
                    out byte lt,
                    out byte rt,
                    isBle15Button);

                // Read Simulation Controls Brake (0xC5) / Accelerator (0xC4) triggers (Xbox BLE GATT)
                if (NativeMethods.HidP_GetUsageValue(NativeMethods.HidP_Input, 0x02, 0, 0xC5, out uint rawBrake, preparsed, reportPtr, dwSizeHid) == NativeMethods.HIDP_STATUS_SUCCESS)
                    lt = Math.Max(lt, ScaleTriggerValue(rawBrake));
                if (NativeMethods.HidP_GetUsageValue(NativeMethods.HidP_Input, 0x02, 0, 0xC4, out uint rawAccel, preparsed, reportPtr, dwSizeHid) == NativeMethods.HIDP_STATUS_SUCCESS)
                    rt = Math.Max(rt, ScaleTriggerValue(rawAccel));

                UpdateState(meta, mapped, lt, rt, lx, ly);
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

        private void UpdateState(
            DeviceMeta meta,
            NativeMethods.XInputButtons buttons,
            byte lt,
            byte rt,
            short lx,
            short ly)
        {
            long now = Environment.TickCount64;
            _latestState = new RawHidPadState
            {
                Connected = true,
                DeviceHandle = meta.Handle,
                VendorId = meta.VendorId,
                ProductId = meta.ProductId,
                DeviceName = meta.DisplayName,
                BackendTag = $"RawHID {meta.VendorId:X4}:{meta.ProductId:X4}",
                Buttons = buttons,
                LeftTrigger = lt,
                RightTrigger = rt,
                ThumbLX = lx,
                ThumbLY = ly,
                LastPacketTick = now
            };

            if (buttons != NativeMethods.XInputButtons.None || lt > 80 || rt > 80 || GamepadInputService.HasStickDeflection(lx, ly))
            {
                _latestActiveTick = now;
            }
        }

        private static byte ScaleTriggerValue(uint val)
        {
            if (val > 255)
                return (byte)Math.Clamp(val / 4, 0, 255);
            return (byte)val;
        }

        private static int ReadMaxButtonUsage(IntPtr preparsed, ushort buttonCapsCount)
        {
            const int capSize = 72; // HIDP_BUTTON_CAPS size on Windows SDK (x86/x64)
            IntPtr buf = Marshal.AllocHGlobal(capSize * buttonCapsCount);
            try
            {
                ushort count = buttonCapsCount;
                if (NativeMethods.HidP_GetButtonCaps(NativeMethods.HidP_Input, buf, ref count, preparsed) != NativeMethods.HIDP_STATUS_SUCCESS)
                    return 0;

                int maxUsage = 0;
                for (int i = 0; i < count; i++)
                {
                    int off = i * capSize;
                    ushort usagePage = (ushort)Marshal.ReadInt16(buf, off + 0);
                    if (usagePage != 0x09)
                        continue;

                    bool isRange = Marshal.ReadByte(buf, off + 12) != 0;
                    ushort uMax = isRange
                        ? (ushort)Marshal.ReadInt16(buf, off + 58)
                        : (ushort)Marshal.ReadInt16(buf, off + 56);
                    if (uMax > maxUsage)
                        maxUsage = uMax;
                }
                return maxUsage;
            }
            finally
            {
                Marshal.FreeHGlobal(buf);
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
                        meta.RawPath = Marshal.PtrToStringUni(namePtr) ?? string.Empty;
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(namePtr);
                }
            }

            ControllerProtocolDecoder.ExtractVidPidFromDevicePath(meta.RawPath, ref meta.VendorId, ref meta.ProductId);

            string? productStr = TryReadHidProductString(meta.RawPath);
            meta.DisplayName = ControllerProtocolDecoder.ResolveFriendlyControllerName(
                meta.VendorId, meta.ProductId, productStr, meta.RawPath);

            // Ignore Sim Racing wheels/pedals and PS VR2 Sense motion controllers
            bool isPsVr2Sense = meta.VendorId == 0x054C && meta.ProductId is 0x0CDE or 0x0CDF;
            meta.Ignored = isPsVr2Sense ||
                           GamepadInputService.IsIgnoredDeviceName(meta.RawPath) ||
                           GamepadInputService.IsIgnoredDeviceName(productStr);

            _devices[hDevice] = meta;
            return meta;
        }

        private static string? TryReadHidProductString(string? devicePath)
        {
            if (string.IsNullOrWhiteSpace(devicePath))
                return null;

            IntPtr handle = IntPtr.Zero;
            try
            {
                handle = NativeMethods.CreateFileW(
                    devicePath,
                    0, // Query metadata only, never lock device
                    NativeMethods.FILE_SHARE_READ | NativeMethods.FILE_SHARE_WRITE,
                    IntPtr.Zero,
                    NativeMethods.OPEN_EXISTING,
                    0,
                    IntPtr.Zero);

                if (handle == IntPtr.Zero || handle == NativeMethods.INVALID_HANDLE_VALUE)
                    return null;

                byte[] buf = new byte[256];
                if (NativeMethods.HidD_GetProductString(handle, buf, (uint)buf.Length))
                {
                    string s = Encoding.Unicode.GetString(buf).TrimEnd('\0').Trim();
                    return string.IsNullOrWhiteSpace(s) ? null : s;
                }
            }
            catch
            {
                // Ignore inaccessible product string.
            }
            finally
            {
                if (handle != IntPtr.Zero && handle != NativeMethods.INVALID_HANDLE_VALUE)
                    NativeMethods.CloseHandle(handle);
            }
            return null;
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
