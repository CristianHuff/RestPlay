using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using RestPlay.Services;

namespace RestPlay.Models
{
    public sealed class AppSettings
    {
        public int MaxSlots { get; set; } = 3;

        [System.Text.Json.Serialization.JsonIgnore]
        public bool IsUnlimitedSlots => MaxSlots == 0;
        public string ToggleOverlayHotkey { get; set; } = "Ctrl+Shift+Q / Ctrl+F9";
        public string QuickPauseHotkey { get; set; } = "Ctrl+Shift+P / Ctrl+F10";
        public string EmergencyResumeAllHotkey { get; set; } = "Ctrl+Alt+Shift+R";
        public string GamepadCombo { get; set; } = "Back+RightThumb";
        public int ComboHoldMs { get; set; } = 450;
        public bool HideFromTaskbarWhenPaused { get; set; } = true;
        public bool TrimRamToSsdOnPause { get; set; } = true;
        public bool AutoPauseOnRdpConnect { get; set; } = true;
        public bool HideSteamUtilities { get; set; } = true;
        public bool SwapConfirmCancelButtons { get; set; } = false;
        public bool CloseSteamWhenPaused { get; set; } = false;
        public bool AutoRestoreKeyboardLayout { get; set; } = true;
        public bool FetchCoversFromWeb { get; set; } = true;
        public string SteamGridDbApiKey { get; set; } = string.Empty;
        public bool CheckUpdatesOnStartup { get; set; } = true;
        public bool SendCrashReports { get; set; } = true;
        public string SentryDsn { get; set; } = string.Empty;
        public string LibrarySortMode { get; set; } = "Recent";
        public string LibraryViewMode { get; set; } = "Grid";
        public string ControlProfile { get; set; } = "Auto";
        public string Language { get; set; } = "Auto";
        public List<string> CustomGameFolders { get; set; } = new List<string>();
        public List<string> HiddenGameIds { get; set; } = new List<string>();
        public List<string> NeverCloseSteamGameKeys { get; set; } = new List<string>();
        public Dictionary<string, string> CustomCoverOverrides { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public List<InstalledGame> PinnedGames { get; set; } = new List<InstalledGame>();
        private static readonly string[] BuiltInDesktopExclusions =
        {
            "RestPlay",
            "PcQuickResume",
            "Antigravity",
            "olk",
            "OUTLOOK",
            "Teams",
            "ms-teams",
            "Slack",
            "Discord",
            "Spotify",
            "Telegram",
            "WhatsApp",
            "WhatsApp.Root",
            "ChatGPT",
            "Claude",
            "Copilot",
            "Gemini",
            "PhoneExperienceHost",
            "WidgetService",
            "Widgets",
            "GameBar",
            "GameBarFTServer",
            "XboxGameBar",
            "AutoRewarder",
            "DisplayMagician",
            "Netflix",
            "Paint",
            "mspaint",
            "Photos",
            "WindowsCamera",
            "SoundRecorder",
            "Thunderbird",
            "WINWORD",
            "EXCEL",
            "POWERPNT",
            "ONENOTE",
            "Acrobat",
            "AcroRd32",
            "Notepad",
            "notepad++",
            "obs64",
            "AnyDesk",
            "TeamViewer",
            "mmc",
            "regedit",
            "SnippingTool",
            "ScreenClippingHost",
            "SystemSettings",
            "LockApp",
            "CalculatorApp",
            "sentry"
        };

        public List<string> IgnoredProcessNames { get; set; } = new List<string>
        {
            "explorer",
            "RestPlay",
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
            "firefox",
            "olk",
            "OUTLOOK",
            "Teams",
            "ms-teams",
            "Slack",
            "Discord",
            "Spotify",
            "Telegram",
            "WhatsApp",
            "WhatsApp.Root",
            "ChatGPT",
            "Claude",
            "Copilot",
            "Gemini",
            "PhoneExperienceHost",
            "WidgetService",
            "Widgets",
            "GameBar",
            "GameBarFTServer",
            "XboxGameBar",
            "AutoRewarder",
            "DisplayMagician",
            "Netflix",
            "Paint",
            "mspaint",
            "Photos",
            "WindowsCamera",
            "SoundRecorder",
            "Thunderbird",
            "WINWORD",
            "EXCEL",
            "POWERPNT",
            "ONENOTE",
            "Acrobat",
            "AcroRd32",
            "Notepad",
            "notepad++",
            "obs64",
            "AnyDesk",
            "TeamViewer",
            "mmc",
            "regedit",
            "SnippingTool",
            "ScreenClippingHost",
            "SystemSettings",
            "LockApp",
            "CalculatorApp",
            "sentry"
        };

        public static string GetDefaultDataDirectory()
        {
            return AppPaths.DataDirectory;
        }

        public static string GetDefaultSettingsPath()
        {
            return AppPaths.SettingsFilePath;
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
                        if (loaded.MaxSlots < 0 || loaded.MaxSlots > 20)
                            loaded.MaxSlots = 3;
                        loaded.PinnedGames ??= new List<InstalledGame>();
                        loaded.CustomGameFolders ??= new List<string>();
                        loaded.HiddenGameIds ??= new List<string>();
                        loaded.NeverCloseSteamGameKeys ??= new List<string>();
                        loaded.CustomCoverOverrides = loaded.CustomCoverOverrides != null
                            ? new Dictionary<string, string>(loaded.CustomCoverOverrides, StringComparer.OrdinalIgnoreCase)
                            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        loaded.IgnoredProcessNames ??= new AppSettings().IgnoredProcessNames;
                        foreach (string excluded in BuiltInDesktopExclusions)
                        {
                            if (!loaded.IgnoredProcessNames.Contains(excluded, StringComparer.OrdinalIgnoreCase))
                                loaded.IgnoredProcessNames.Add(excluded);
                        }
                        loaded.SteamGridDbApiKey ??= string.Empty;
                        loaded.SentryDsn ??= string.Empty;
                        if (string.IsNullOrWhiteSpace(loaded.LibrarySortMode))
                            loaded.LibrarySortMode = "Recent";
                        if (loaded.LibraryViewMode is not ("Grid" or "Compact" or "List"))
                            loaded.LibraryViewMode = "Grid";
                        if (string.IsNullOrWhiteSpace(loaded.ControlProfile))
                            loaded.ControlProfile = "Auto";
                        if (string.IsNullOrWhiteSpace(loaded.Language))
                            loaded.Language = "Auto";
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
