using System;

namespace RestPlay.Services
{
    public enum ControlProfileKind
    {
        Switch,
        Xbox,
        PlayStation,
        Keyboard
    }

    public sealed class DevicePrompts
    {
        public ControlProfileKind Kind { get; set; }
        public string ProfileBadge { get; set; } = string.Empty;
        public string Confirm { get; set; } = string.Empty;
        public string Cancel { get; set; } = string.Empty;
        public string Pause { get; set; } = string.Empty;
        public string Kill { get; set; } = string.Empty;
        public string Shoulders { get; set; } = string.Empty;
        public string OpenDashCombo { get; set; } = string.Empty;
        public string FastPauseCombo { get; set; } = string.Empty;
        public string FastResumeCombo { get; set; } = string.Empty;
        public string FooterSummary { get; set; } = string.Empty;
    }

    public static class DevicePromptHelper
    {
        public static ControlProfileKind ResolveEffectiveProfile(
            string configuredProfile,
            string activeControllerLabel,
            double viewportWidth,
            double viewportHeight)
        {
            if (!string.IsNullOrWhiteSpace(configuredProfile))
            {
                if (string.Equals(configuredProfile, "Switch", StringComparison.OrdinalIgnoreCase))
                    return ControlProfileKind.Switch;
                if (string.Equals(configuredProfile, "Xbox", StringComparison.OrdinalIgnoreCase))
                    return ControlProfileKind.Xbox;
                if (string.Equals(configuredProfile, "PlayStation", StringComparison.OrdinalIgnoreCase))
                    return ControlProfileKind.PlayStation;
                if (string.Equals(configuredProfile, "Keyboard", StringComparison.OrdinalIgnoreCase))
                    return ControlProfileKind.Keyboard;
            }

            if (string.IsNullOrWhiteSpace(activeControllerLabel) ||
                string.Equals(activeControllerLabel, "Sem controle", StringComparison.OrdinalIgnoreCase))
            {
                return ControlProfileKind.Keyboard;
            }

            if (activeControllerLabel.Contains("DualSense", StringComparison.OrdinalIgnoreCase) ||
                activeControllerLabel.Contains("DualShock", StringComparison.OrdinalIgnoreCase) ||
                activeControllerLabel.Contains("DS4", StringComparison.OrdinalIgnoreCase) ||
                activeControllerLabel.Contains("PS4", StringComparison.OrdinalIgnoreCase) ||
                activeControllerLabel.Contains("PS5", StringComparison.OrdinalIgnoreCase) ||
                activeControllerLabel.Contains("PlayStation", StringComparison.OrdinalIgnoreCase))
            {
                return ControlProfileKind.PlayStation;
            }

            if (activeControllerLabel.Contains("Switch", StringComparison.OrdinalIgnoreCase) ||
                activeControllerLabel.Contains("Joy-Con", StringComparison.OrdinalIgnoreCase))
            {
                return ControlProfileKind.Switch;
            }

            // Resolução HD 1280x720 típica do Nintendo Switch no Moonlight (quando XInput genérico)
            if (viewportWidth > 0 && viewportWidth <= 1380 && viewportHeight > 0 && viewportHeight <= 820)
                return ControlProfileKind.Switch;

            return ControlProfileKind.Xbox;
        }

        public static DevicePrompts GetPrompts(ControlProfileKind kind, bool swapAB, bool isAuto)
        {
            string autoSuffix = isAuto ? " (Auto)" : string.Empty;
            string profileWord = Loc.Pick("Perfil", "Profile");

            return kind switch
            {
                ControlProfileKind.Switch => new DevicePrompts
                {
                    Kind = kind,
                    ProfileBadge = $"{profileWord}: Switch{autoSuffix}",
                    Confirm = swapAB ? "[A]" : "[B ↓]",
                    Cancel = swapAB ? "[B]" : "[A →]",
                    Pause = "[Y ←]",
                    Kill = "[X ↑]",
                    Shoulders = "[L/R]",
                    OpenDashCombo = "L+R+⬇",
                    FastPauseCombo = "L+R+⬆",
                    FastResumeCombo = "L+R+➡",
                    FooterSummary = Loc.Pick(
                        "L+R+⬇ Menu  •  L+R+⬆ Fast Pause  •  L+R+➡ Último  •  Toque/Arraste ativo",
                        "L+R+⬇ Menu  •  L+R+⬆ Fast Pause  •  L+R+➡ Last  •  Touch/Drag active")
                },
                ControlProfileKind.PlayStation => new DevicePrompts
                {
                    Kind = kind,
                    ProfileBadge = $"{profileWord}: PlayStation{autoSuffix}",
                    Confirm = swapAB ? "[○]" : "[✕]",
                    Cancel = swapAB ? "[✕]" : "[○]",
                    Pause = "[□]",
                    Kill = "[△]",
                    Shoulders = "[L1/R1]",
                    OpenDashCombo = "L1+R1+⬇",
                    FastPauseCombo = "L1+R1+⬆",
                    FastResumeCombo = "L1+R1+➡",
                    FooterSummary = Loc.Pick(
                        "L1+R1+⬇ Menu  •  L1+R1+⬆ Fast Pause  •  L1+R1+➡ Último",
                        "L1+R1+⬇ Menu  •  L1+R1+⬆ Fast Pause  •  L1+R1+➡ Last")
                },
                ControlProfileKind.Xbox => new DevicePrompts
                {
                    Kind = kind,
                    ProfileBadge = $"{profileWord}: Xbox{autoSuffix}",
                    Confirm = swapAB ? "[B]" : "[A]",
                    Cancel = swapAB ? "[A]" : "[B]",
                    Pause = "[X]",
                    Kill = "[Y]",
                    Shoulders = "[LB/RB]",
                    OpenDashCombo = "LB+RB+⬇",
                    FastPauseCombo = "LB+RB+⬆",
                    FastResumeCombo = "LB+RB+➡",
                    FooterSummary = Loc.Pick(
                        "LB+RB+⬇ Menu  •  LB+RB+⬆ Fast Pause  •  LB+RB+➡ Último",
                        "LB+RB+⬇ Menu  •  LB+RB+⬆ Fast Pause  •  LB+RB+➡ Last")
                },
                _ => new DevicePrompts
                {
                    Kind = kind,
                    ProfileBadge = $"{profileWord}: {Loc.Pick("Teclado", "Keyboard")}{autoSuffix}",
                    Confirm = "[Enter]",
                    Cancel = "[Esc]",
                    Pause = "Ctrl+Shift+P",
                    Kill = Loc.Pick("Encerrar", "Close"),
                    Shoulders = Loc.Pick("Lojas", "Stores"),
                    OpenDashCombo = "Ctrl+Shift+Q / Ctrl+F9",
                    FastPauseCombo = "Ctrl+Shift+P / Ctrl+F10",
                    FastResumeCombo = Loc.Pick("Clique no Slot", "Click Slot"),
                    FooterSummary = "Ctrl+Shift+Q (Ctrl+F9) Menu  •  Ctrl+Shift+P (Ctrl+F10) Fast Pause"
                }
            };
        }

        public static string CycleProfileSetting(string current)
        {
            return current switch
            {
                "Auto" => "Switch",
                "Switch" => "Xbox",
                "Xbox" => "PlayStation",
                "PlayStation" => "Keyboard",
                _ => "Auto"
            };
        }
    }
}
