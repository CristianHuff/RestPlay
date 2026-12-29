using System;
using System.Text.Json.Serialization;

namespace PcQuickResume.Models
{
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
                ? $"Liberou {FormatBytes(Math.Max(0, RamBeforeBytes - RamAfterBytes))}"
                : FormatBytes(RamAfterBytes);

        [JsonIgnore]
        public string PausedDurationDisplay
        {
            get
            {
                TimeSpan elapsed = DateTime.UtcNow - PausedAtUtc;
                if (elapsed.TotalSeconds < 60)
                    return $"Pausado há {(int)Math.Max(1, elapsed.TotalSeconds)} s";
                if (elapsed.TotalMinutes < 60)
                    return $"Pausado há {(int)elapsed.TotalMinutes} min";
                if (elapsed.TotalHours < 24)
                    return $"Pausado há {(int)elapsed.TotalHours} h {elapsed.Minutes} min";
                return $"Pausado há {(int)elapsed.TotalDays} d {elapsed.Hours} h";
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
