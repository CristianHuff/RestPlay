using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace PcQuickResume.Models
{
    public sealed class AppSettings
    {
        public int MaxSlots { get; set; } = 3;
        public string ToggleOverlayHotkey { get; set; } = "Ctrl+Alt+Q";
        public string QuickPauseHotkey { get; set; } = "Ctrl+Alt+P";
        public string EmergencyResumeAllHotkey { get; set; } = "Ctrl+Alt+Shift+R";
        public string GamepadCombo { get; set; } = "Back+RightThumb";
        public int ComboHoldMs { get; set; } = 450;
        public bool HideFromTaskbarWhenPaused { get; set; } = true;
        public bool TrimRamToSsdOnPause { get; set; } = true;
        public bool AutoPauseOnRdpConnect { get; set; } = true;
        public List<InstalledGame> PinnedGames { get; set; } = new List<InstalledGame>();
        public List<string> IgnoredProcessNames { get; set; } = new List<string>
        {
            "explorer",
            "PcQuickResume",
            "sunshine",
            "apollo",
            "steam",
            "steamwebhelper",
            "EpicGamesLauncher",
            "GalaxyClient",
            "EADesktop",
            "EABackgroundService",
            "upc",
            "UbisoftConnect",
            "XboxPcApp",
            "XboxApp",
            "Battle.net",
            "mstsc",
            "dwm",
            "ShellExperienceHost",
            "StartMenuExperienceHost",
            "SearchHost",
            "TextInputHost",
            "ApplicationFrameHost",
            "Taskmgr",
            "cmd",
            "powershell",
            "pwsh",
            "WindowsTerminal",
            "Code",
            "devenv",
            "msedge",
            "chrome",
            "firefox"
        };

        public static string GetDefaultDataDirectory()
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "PcQuickResume");
        }

        public static string GetDefaultSettingsPath()
        {
            return Path.Combine(GetDefaultDataDirectory(), "settings.json");
        }

        public static AppSettings Load(string? path = null)
        {
            string targetPath = path ?? GetDefaultSettingsPath();
            try
            {
                if (File.Exists(targetPath))
                {
                    string json = File.ReadAllText(targetPath);
                    var loaded = JsonSerializer.Deserialize<AppSettings>(json);
                    if (loaded != null)
                    {
                        if (loaded.MaxSlots < 1 || loaded.MaxSlots > 6)
                            loaded.MaxSlots = 3;
                        loaded.PinnedGames ??= new List<InstalledGame>();
                        loaded.IgnoredProcessNames ??= new AppSettings().IgnoredProcessNames;
                        return loaded;
                    }
                }
            }
            catch
            {
                // Fallback to default settings if corrupted.
            }

            return new AppSettings();
        }

        public void Save(string? path = null)
        {
            string targetPath = path ?? GetDefaultSettingsPath();
            string? dir = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            var options = new JsonSerializerOptions { WriteIndented = true };
            string json = JsonSerializer.Serialize(this, options);
            File.WriteAllText(targetPath, json);
        }
    }
}
