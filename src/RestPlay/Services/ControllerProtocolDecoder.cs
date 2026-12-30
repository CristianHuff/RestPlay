using System;
using System.Text.RegularExpressions;
using RestPlay.Interop;

namespace RestPlay.Services
{
    internal readonly record struct DecodedPadReport(
        bool Valid,
        NativeMethods.XInputButtons Buttons,
        byte LeftTrigger,
        byte RightTrigger,
        short ThumbLX,
        short ThumbLY);

    internal static class ControllerProtocolDecoder
    {
        private static readonly Regex UsbVidRegex = new Regex(@"VID_([0-9A-Fa-f]{4})", RegexOptions.Compiled);
        private static readonly Regex UsbPidRegex = new Regex(@"PID_([0-9A-Fa-f]{4})", RegexOptions.Compiled);
        private static readonly Regex BtVidRegex = new Regex(@"VID&[0-9A-Fa-f]{4}([0-9A-Fa-f]{4})", RegexOptions.Compiled);
        private static readonly Regex BtPidRegex = new Regex(@"PID&([0-9A-Fa-f]{4})", RegexOptions.Compiled);

        public static void ExtractVidPidFromDevicePath(string? devicePath, ref ushort vid, ref ushort pid)
        {
            if (string.IsNullOrWhiteSpace(devicePath))
                return;

            if (vid == 0)
            {
                var m = UsbVidRegex.Match(devicePath);
                if (!m.Success)
                    m = BtVidRegex.Match(devicePath);
                if (m.Success && ushort.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.HexNumber, null, out ushort parsedVid))
                    vid = parsedVid;
            }

            if (pid == 0)
            {
                var m = UsbPidRegex.Match(devicePath);
                if (!m.Success)
                    m = BtPidRegex.Match(devicePath);
                if (m.Success && ushort.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.HexNumber, null, out ushort parsedPid))
                    pid = parsedPid;
            }
        }

        public static string ResolveFriendlyControllerName(ushort vid, ushort pid, string? productString, string? rawPath)
        {
            switch (vid)
            {
                case 0x057E:
                    return pid switch
                    {
                        0x2006 => "Nintendo Joy-Con (L)",
                        0x2007 => "Nintendo Joy-Con (R)",
                        _ => "Nintendo Switch Pro"
                    };
                case 0x054C:
                    return pid is 0x0CE6 or 0x0DF2 ? "PS5 DualSense" : "PS4 DualShock 4";
                case 0x045E:
                    return "Xbox Controller";
                case 0x2DC8:
                    return "8BitDo Controller";
                case 0x3537:
                    return "GameSir Controller";
                case 0x046D:
                    return "Logitech Gamepad";
                case 0x0F0D:
                    return "HORI Controller";
                case 0x1532:
                    return "Razer Controller";
            }

            if (!string.IsNullOrWhiteSpace(productString) &&
                !productString.StartsWith(@"\\", StringComparison.Ordinal) &&
                !productString.StartsWith(@"\??\", StringComparison.Ordinal))
            {
                return productString.Trim();
            }

            if (vid != 0 || pid != 0)
                return $"Gamepad ({vid:X4}:{pid:X4})";

            return "Gamepad HID";
        }

        public static bool TryDecodeNintendoSwitch(
            ushort pid,
            ReadOnlySpan<byte> report,
            ref int centerX,
            ref int centerY,
            out DecodedPadReport decoded)
        {
            decoded = default;
            if (report.Length < 1)
                return true;

            byte reportId = report[0];

            // Native Switch Pro / Joy-Con reports (0x30 60Hz, 0x21 subcmd, 0x31 NFC, 0x32/0x33)
            // Byte 1 is the 60Hz rolling timer; Bytes 3, 4, 5 are the real button bitfields.
            if (reportId is 0x30 or 0x21 or 0x31 or 0x32 or 0x33)
            {
                if (report.Length < 12)
                    return true;

                byte right = report[3];
                byte shared = report[4];
                byte left = report[5];

                var btns = NativeMethods.XInputButtons.None;
                byte lt = 0;
                byte rt = 0;

                if ((right & 0x01) != 0) btns |= NativeMethods.XInputButtons.X;             // Y (West)
                if ((right & 0x02) != 0) btns |= NativeMethods.XInputButtons.Y;             // X (North)
                if ((right & 0x04) != 0) btns |= NativeMethods.XInputButtons.A;             // B (South)
                if ((right & 0x08) != 0) btns |= NativeMethods.XInputButtons.B;             // A (East)
                if ((right & 0x40) != 0) btns |= NativeMethods.XInputButtons.RightShoulder; // R
                if ((right & 0x80) != 0) rt = 255;                                          // ZR

                if ((shared & 0x01) != 0) btns |= NativeMethods.XInputButtons.Back;         // Minus
                if ((shared & 0x02) != 0) btns |= NativeMethods.XInputButtons.Start;        // Plus
                if ((shared & 0x04) != 0) btns |= NativeMethods.XInputButtons.RightThumb;
                if ((shared & 0x08) != 0) btns |= NativeMethods.XInputButtons.LeftThumb;
                if ((shared & 0x10) != 0) btns |= NativeMethods.XInputButtons.Guide;        // Home

                if ((left & 0x01) != 0) btns |= NativeMethods.XInputButtons.DPadDown;
                if ((left & 0x02) != 0) btns |= NativeMethods.XInputButtons.DPadUp;
                if ((left & 0x04) != 0) btns |= NativeMethods.XInputButtons.DPadRight;
                if ((left & 0x08) != 0) btns |= NativeMethods.XInputButtons.DPadLeft;
                if ((left & 0x40) != 0) btns |= NativeMethods.XInputButtons.LeftShoulder;   // L
                if ((left & 0x80) != 0) lt = 255;                                           // ZL

                short lx = 0;
                short ly = 0;
                if (pid != 0x2007)
                {
                    int rawLX = report[6] | ((report[7] & 0x0F) << 8);
                    int rawLY = (report[7] >> 4) | (report[8] << 4);

                    if (centerX == 0 && rawLX >= 1600 && rawLX <= 2500 && rawLY >= 1600 && rawLY <= 2500)
                    {
                        centerX = rawLX;
                        centerY = rawLY;
                    }

                    if (centerX != 0 && rawLX > 100 && rawLY > 100)
                    {
                        lx = (short)Math.Clamp((rawLX - centerX) * 24, -32767, 32767);
                        ly = (short)Math.Clamp((rawLY - centerY) * 24, -32767, 32767);
                    }
                }

                decoded = new DecodedPadReport(true, btns, lt, rt, lx, ly);
                return true;
            }

            // Simple Bluetooth HID report 0x3F
            if (reportId == 0x3F && report.Length >= 12)
            {
                byte b1 = report[1];
                byte b2 = report[2];
                byte hat = report[3];

                var btns = NativeMethods.XInputButtons.None;
                byte lt = 0;
                byte rt = 0;

                if ((b1 & 0x01) != 0) btns |= NativeMethods.XInputButtons.A;
                if ((b1 & 0x02) != 0) btns |= NativeMethods.XInputButtons.B;
                if ((b1 & 0x04) != 0) btns |= NativeMethods.XInputButtons.X;
                if ((b1 & 0x08) != 0) btns |= NativeMethods.XInputButtons.Y;
                if ((b1 & 0x10) != 0) btns |= NativeMethods.XInputButtons.LeftShoulder;
                if ((b1 & 0x20) != 0) btns |= NativeMethods.XInputButtons.RightShoulder;
                if ((b1 & 0x40) != 0) lt = 255;
                if ((b1 & 0x80) != 0) rt = 255;

                if ((b2 & 0x01) != 0) btns |= NativeMethods.XInputButtons.Back;
                if ((b2 & 0x02) != 0) btns |= NativeMethods.XInputButtons.Start;
                if ((b2 & 0x04) != 0) btns |= NativeMethods.XInputButtons.LeftThumb;
                if ((b2 & 0x08) != 0) btns |= NativeMethods.XInputButtons.RightThumb;
                if ((b2 & 0x10) != 0) btns |= NativeMethods.XInputButtons.Guide;

                ApplyHat0To7(hat, ref btns);

                ushort rx = (ushort)(report[4] | (report[5] << 8));
                ushort ry = (ushort)(report[6] | (report[7] << 8));
                short lx = 0;
                short ly = 0;
                if (centerX == 0 && rx >= 20000 && rx <= 45535 && ry >= 20000 && ry <= 45535)
                {
                    centerX = rx;
                    centerY = ry;
                }
                if (centerX != 0)
                {
                    lx = (short)Math.Clamp((int)rx - 32768, -32767, 32767);
                    ly = (short)Math.Clamp(32767 - (int)ry, -32767, 32767);
                }

                decoded = new DecodedPadReport(true, btns, lt, rt, lx, ly);
                return true;
            }

            // Ignore auxiliary / USB handshake packets (e.g. 0x81)
            return true;
        }

        public static bool TryDecodeSony(
            ushort pid,
            ReadOnlySpan<byte> report,
            out DecodedPadReport decoded)
        {
            decoded = default;
            if (report.Length < 1)
                return true;

            byte reportId = report[0];
            bool isDualSense = pid is 0x0CE6 or 0x0DF2;

            if (isDualSense)
            {
                if (reportId == 0x01 && report.Length >= 48)
                {
                    ParseDualSenseNativePayload(report, offset: 1, out decoded);
                    return true;
                }
                if (reportId == 0x31 && report.Length >= 48)
                {
                    ParseDualSenseNativePayload(report, offset: 2, out decoded);
                    return true;
                }
                if (reportId == 0x01 && report.Length >= 10)
                {
                    ParseDualShock4Payload(report, offset: 1, out decoded);
                    return true;
                }
                return true;
            }

            // DualShock 4 (USB / Official Dongle 0x0BA0 / Bluetooth)
            if (reportId == 0x01 && report.Length >= 10)
            {
                ParseDualShock4Payload(report, offset: 1, out decoded);
                return true;
            }
            if (reportId >= 0x11 && reportId <= 0x19 && report.Length >= 12)
            {
                ParseDualShock4Payload(report, offset: 3, out decoded);
                return true;
            }

            return true;
        }

        private static void ParseDualSenseNativePayload(ReadOnlySpan<byte> report, int offset, out DecodedPadReport decoded)
        {
            short lx = ScaleByteAxis(report[offset + 0]);
            short ly = ScaleByteAxisInverted(report[offset + 1]);
            byte lt = report[offset + 4];
            byte rt = report[offset + 5];
            // offset + 6 is sequence counter — skip.
            byte b0 = report[offset + 7];
            byte b1 = report[offset + 8];
            byte b2 = report[offset + 9];

            var btns = NativeMethods.XInputButtons.None;
            ApplyHat0To7((byte)(b0 & 0x0F), ref btns);

            if ((b0 & 0x10) != 0) btns |= NativeMethods.XInputButtons.X;             // Square
            if ((b0 & 0x20) != 0) btns |= NativeMethods.XInputButtons.A;             // Cross
            if ((b0 & 0x40) != 0) btns |= NativeMethods.XInputButtons.B;             // Circle
            if ((b0 & 0x80) != 0) btns |= NativeMethods.XInputButtons.Y;             // Triangle

            if ((b1 & 0x01) != 0) btns |= NativeMethods.XInputButtons.LeftShoulder;  // L1
            if ((b1 & 0x02) != 0) btns |= NativeMethods.XInputButtons.RightShoulder; // R1
            if ((b1 & 0x04) != 0) lt = Math.Max(lt, (byte)255);                      // L2 digital
            if ((b1 & 0x08) != 0) rt = Math.Max(rt, (byte)255);                      // R2 digital
            if ((b1 & 0x10) != 0) btns |= NativeMethods.XInputButtons.Back;          // Create
            if ((b1 & 0x20) != 0) btns |= NativeMethods.XInputButtons.Start;         // Options
            if ((b1 & 0x40) != 0) btns |= NativeMethods.XInputButtons.LeftThumb;
            if ((b1 & 0x80) != 0) btns |= NativeMethods.XInputButtons.RightThumb;

            if ((b2 & 0x01) != 0) btns |= NativeMethods.XInputButtons.Guide;         // PS

            decoded = new DecodedPadReport(true, btns, lt, rt, lx, ly);
        }

        private static void ParseDualShock4Payload(ReadOnlySpan<byte> report, int offset, out DecodedPadReport decoded)
        {
            short lx = ScaleByteAxis(report[offset + 0]);
            short ly = ScaleByteAxisInverted(report[offset + 1]);
            byte b0 = report[offset + 4];
            byte b1 = report[offset + 5];
            byte b2 = report[offset + 6];
            byte lt = 0;
            byte rt = 0;

            var btns = NativeMethods.XInputButtons.None;
            ApplyHat0To7((byte)(b0 & 0x0F), ref btns);

            if ((b0 & 0x10) != 0) btns |= NativeMethods.XInputButtons.X;
            if ((b0 & 0x20) != 0) btns |= NativeMethods.XInputButtons.A;
            if ((b0 & 0x40) != 0) btns |= NativeMethods.XInputButtons.B;
            if ((b0 & 0x80) != 0) btns |= NativeMethods.XInputButtons.Y;

            if ((b1 & 0x01) != 0) btns |= NativeMethods.XInputButtons.LeftShoulder;
            if ((b1 & 0x02) != 0) btns |= NativeMethods.XInputButtons.RightShoulder;
            if ((b1 & 0x04) != 0) lt = 255;
            if ((b1 & 0x08) != 0) rt = 255;
            if ((b1 & 0x10) != 0) btns |= NativeMethods.XInputButtons.Back;
            if ((b1 & 0x20) != 0) btns |= NativeMethods.XInputButtons.Start;
            if ((b1 & 0x40) != 0) btns |= NativeMethods.XInputButtons.LeftThumb;
            if ((b1 & 0x80) != 0) btns |= NativeMethods.XInputButtons.RightThumb;

            if ((b2 & 0x01) != 0) btns |= NativeMethods.XInputButtons.Guide;

            if (report.Length >= offset + 9)
            {
                lt = Math.Max(lt, report[offset + 7]);
                rt = Math.Max(rt, report[offset + 8]);
            }

            decoded = new DecodedPadReport(true, btns, lt, rt, lx, ly);
        }

        private static void ApplyHat0To7(byte hat, ref NativeMethods.XInputButtons btns)
        {
            switch (hat)
            {
                case 0: btns |= NativeMethods.XInputButtons.DPadUp; break;
                case 1: btns |= NativeMethods.XInputButtons.DPadUp | NativeMethods.XInputButtons.DPadRight; break;
                case 2: btns |= NativeMethods.XInputButtons.DPadRight; break;
                case 3: btns |= NativeMethods.XInputButtons.DPadDown | NativeMethods.XInputButtons.DPadRight; break;
                case 4: btns |= NativeMethods.XInputButtons.DPadDown; break;
                case 5: btns |= NativeMethods.XInputButtons.DPadDown | NativeMethods.XInputButtons.DPadLeft; break;
                case 6: btns |= NativeMethods.XInputButtons.DPadLeft; break;
                case 7: btns |= NativeMethods.XInputButtons.DPadUp | NativeMethods.XInputButtons.DPadLeft; break;
            }
        }

        private static short ScaleByteAxis(byte val) =>
            (short)Math.Clamp(((int)val - 128) * 256, -32767, 32767);

        private static short ScaleByteAxisInverted(byte val) =>
            (short)Math.Clamp((128 - (int)val) * 256, -32767, 32767);
    }
}
