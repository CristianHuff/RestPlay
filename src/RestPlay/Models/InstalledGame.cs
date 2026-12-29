using System;
using System.Text.Json.Serialization;

namespace RestPlay.Models
{
    public sealed class InstalledGame
    {
        public string Id { get; set; } = string.Empty;
        public string ProductId { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Store { get; set; } = "Local";
        public string LaunchTarget { get; set; } = string.Empty;
        public string Arguments { get; set; } = string.Empty;
        public string WorkingDirectory { get; set; } = string.Empty;
        public string InstallLocation { get; set; } = string.Empty;
        public string ExecutablePath { get; set; } = string.Empty;
        public string CoverImagePath { get; set; } = string.Empty;
        public string IconImagePath { get; set; } = string.Empty;
        public string ArtworkSource { get; set; } = string.Empty;
        public bool IsUtility { get; set; }
        public bool IsPinned { get; set; }

        [JsonIgnore]
        public long TotalPlayedSeconds { get; set; }

        [JsonIgnore]
        public int SessionCount { get; set; }

        [JsonIgnore]
        public DateTime? LastPlayedUtc { get; set; }

        [JsonIgnore]
        public string PlaytimeBadge => TotalPlayedSeconds > 0 ? PlaySessionRecord.FormatDuration(TotalPlayedSeconds) : string.Empty;

        [JsonIgnore]
        public string StoreBadge => Store.ToUpperInvariant();
    }
}
