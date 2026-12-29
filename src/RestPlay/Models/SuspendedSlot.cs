using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace RestPlay.Models
{
    public sealed class CompanionWindowState
    {
        public long WindowHandle { get; set; }
        public bool WasTopMost { get; set; }
    }

    public sealed class SuspendedSlot
    {
        public int SlotNumber { get; set; }
        public int ProcessId { get; set; }
        public string ProcessName { get; set; } = string.Empty;
        public string ExecutablePath { get; set; } = string.Empty;
        public long WindowHandle { get; set; }
        public string WindowTitle { get; set; } = string.Empty;
        public bool WasTopMost { get; set; }
        public bool WasHidden { get; set; }
        public List<CompanionWindowState> CompanionWindows { get; set; } = new List<CompanionWindowState>();
        public string ThumbnailPath { get; set; } = string.Empty;
        public DateTime PausedAtUtc { get; set; } = DateTime.UtcNow;
        public long RamBeforeBytes { get; set; }
        public long RamAfterBytes { get; set; }
        public string StoreName { get; set; } = "PC";
        public string GameKey { get; set; } = string.Empty;

        [JsonIgnore]
        public string DisplayTitle =>
            !string.IsNullOrWhiteSpace(WindowTitle) ? WindowTitle : ProcessName;

        [JsonIgnore]
        public string RamSavedDisplay =>
            RamBeforeBytes > 0
                ? RestPlay.Services.Loc.Format("Liberou {0}", "Freed {0}", FormatBytes(Math.Max(0, RamBeforeBytes - RamAfterBytes)))
                : FormatBytes(RamAfterBytes);

        [JsonIgnore]
        public string PausedDurationDisplay
        {
            get
            {
                TimeSpan elapsed = DateTime.UtcNow - PausedAtUtc;
                if (elapsed.TotalSeconds < 60)
                    return RestPlay.Services.Loc.Format("Pausado há {0} s", "Paused {0}s ago", (int)Math.Max(1, elapsed.TotalSeconds));
                if (elapsed.TotalMinutes < 60)
                    return RestPlay.Services.Loc.Format("Pausado há {0} min", "Paused {0}m ago", (int)elapsed.TotalMinutes);
                if (elapsed.TotalHours < 24)
                    return RestPlay.Services.Loc.Format("Pausado há {0} h {1} min", "Paused {0}h {1}m ago", (int)elapsed.TotalHours, elapsed.Minutes);
                return RestPlay.Services.Loc.Format("Pausado há {0} d {1} h", "Paused {0}d {1}h ago", (int)elapsed.TotalDays, elapsed.Hours);
            }
        }

        public static string FormatBytes(long bytes)
        {
            if (bytes <= 0)
                return "0 MB";
            const double mb = 1024.0 * 1024.0;
            const double gb = mb * 1024.0;
            if (bytes >= gb)
                return $"{bytes / gb:0.0} GB";
            return $"{bytes / mb:0} MB";
        }
    }
}
