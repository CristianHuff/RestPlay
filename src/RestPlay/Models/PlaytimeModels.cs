using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace RestPlay.Models
{
    public sealed class PlaySessionRecord
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string GameKey { get; set; } = string.Empty;
        public string GameTitle { get; set; } = string.Empty;
        public string StoreName { get; set; } = "PC";
        public string ExecutablePath { get; set; } = string.Empty;
        public DateTime StartedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime EndedAtUtc { get; set; } = DateTime.UtcNow;
        public long ActiveSeconds { get; set; }
        public string Note { get; set; } = string.Empty;

        [JsonIgnore]
        public bool IsLiveSession { get; set; }

        [JsonIgnore]
        public string DurationDisplay => FormatDuration(ActiveSeconds);

        [JsonIgnore]
        public string TimeRangeDisplay
        {
            get
            {
                DateTime startLocal = StartedAtUtc.ToLocalTime();
                DateTime endLocal = EndedAtUtc.ToLocalTime();
                if (IsLiveSession)
                    return $"{startLocal:dd/MM/yyyy HH:mm} -> {RestPlay.Services.Loc.Pick("Agora", "Now")}";
                return $"{startLocal:dd/MM/yyyy HH:mm} - {endLocal:HH:mm}";
            }
        }

        public static string FormatDuration(long totalSeconds)
        {
            if (totalSeconds <= 0)
                return "0 min";
            if (totalSeconds < 60)
                return "< 1 min";

            long totalMinutes = totalSeconds / 60;
            if (totalMinutes < 60)
                return $"{totalMinutes} min";

            long hours = totalMinutes / 60;
            long minutes = totalMinutes % 60;
            return minutes > 0 ? $"{hours}h {minutes:D2}m" : $"{hours}h";
        }
    }

    public sealed class PlaytimeDatabase
    {
        public List<PlaySessionRecord> Sessions { get; set; } = new List<PlaySessionRecord>();
    }
}
