using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace PcQuickResume.Models
{
    public sealed class AppSettings
    {
        public int MaxSlots { get; set; } = 3;
        public string ToggleOverlayHotkey { get; set; } = "Ctrl+Shift+Q / Ctrl+F9";
        public string QuickPauseHotkey { get; set; } = "Ctrl+Shift+P / Ctrl+F10";
        public string EmergencyResumeAllHotkey { get; set; } = "Ctrl+Alt+Shift+R";
        public string GamepadCombo { get; set; } = "Back+RightThumb";
        public int ComboHoldMs { get; set; } = 450;
        public bool HideFromTaskbarWhenPaused { get; set; } = true;
        public bool TrimRamToSsdOnPause { get; set; } = true;
        public bool AutoPauseOnRdpConnect { get; set; } = true;
        public string LudotecaPath { get; set; } = @"E:\Games e Consoles\ludoteca";
        public bool HideSteamUtilities { get; set; } = true;
        public bool SwapConfirmCancelButtons { get; set; } = false;
        public bool CloseSteamWhenPaused { get; set; } = false;
        public bool AutoRestoreKeyboardLayout { get; set; } = true;
        public string LibrarySortMode { get; set; } = "Recent";
        public string ControlProfile { get; set; } = "Auto";
        public List<string> CustomGameFolders { get; set; } = GetDefaultCustomGameFolders();
        public List<InstalledGame> PinnedGames { get; set; } = new List<InstalledGame>();
        public List<string> IgnoredProcessNames { get; set; } = new List<string>
        {
            "explorer",
            "PcQuickResume",
            "Antigravity",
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

        public static List<string> GetDefaultCustomGameFolders()
        {
            var candidates = new[]
            {
                @"D:\Recompilados",
                @"E:\Games e Consoles\Recompilados",
                @"D:\Abandoware",
                @"D:\wow"
            };
            var list = new List<string>();
            foreach (var dir in candidates)
            {
                if (Directory.Exists(dir))
                    list.Add(dir);
            }
            return list;
        }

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
                        loaded.CustomGameFolders ??= GetDefaultCustomGameFolders();
                        loaded.IgnoredProcessNames ??= new AppSettings().IgnoredProcessNames;
                        if (!loaded.IgnoredProcessNames.Contains("Antigravity", StringComparer.OrdinalIgnoreCase))
                            loaded.IgnoredProcessNames.Add("Antigravity");
                        if (string.IsNullOrWhiteSpace(loaded.LudotecaPath))
                            loaded.LudotecaPath = @"E:\Games e Consoles\ludoteca";
                        if (string.IsNullOrWhiteSpace(loaded.LibrarySortMode))
                            loaded.LibrarySortMode = "Recent";
                        if (string.IsNullOrWhiteSpace(loaded.ControlProfile))
                            loaded.ControlProfile = "Auto";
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
