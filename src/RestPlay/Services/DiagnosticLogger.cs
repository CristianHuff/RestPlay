using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using RestPlay.Models;

namespace RestPlay.Services
{
    public static class DiagnosticLogger
    {
        private const int RetentionDays = 7;
        private const int MaxBreadcrumbs = 80;
        private static readonly object Sync = new object();
        private static readonly Queue<string> Breadcrumbs = new Queue<string>(MaxBreadcrumbs + 1);
        private static string? _customLogDirectory;
        private static bool _initialized;

        public static string LogsDirectory =>
            !string.IsNullOrWhiteSpace(_customLogDirectory)
                ? _customLogDirectory
                : AppPaths.LogsDirectory;

        public static string CurrentLogFilePath =>
            Path.Combine(LogsDirectory, $"restplay-{DateTime.UtcNow:yyyy-MM-dd}.log");

        public static void Initialize(string? customLogDirectory = null)
        {
            lock (Sync)
            {
                if (!string.IsNullOrWhiteSpace(customLogDirectory))
                    _customLogDirectory = customLogDirectory;

                try
                {
                    Directory.CreateDirectory(LogsDirectory);
                    CleanupOldLogsLocked();
                    _initialized = true;
                }
                catch
                {
                    // Avoid crashing on restricted folders.
                }
            }

            Info("App", $"DiagnosticLogger initialized. Version={GetAppVersion()} OS={Environment.OSVersion.VersionString}");
        }

        public static void ResetForTests()
        {
            lock (Sync)
            {
                _customLogDirectory = null;
                _initialized = false;
                Breadcrumbs.Clear();
            }
        }

        public static void Info(string category, string message) => Write("INFO", category, message, null);
        public static void Warn(string category, string message) => Write("WARN", category, message, null);
        public static void Error(string category, string message, Exception? ex = null) => Write("ERROR", category, message, ex);

        public static void Write(string level, string category, string message, Exception? ex = null)
        {
            string safeCategory = string.IsNullOrWhiteSpace(category) ? "General" : category.Trim();
            string safeMessage = Sanitize(message ?? string.Empty);
            string timestamp = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss.fff");

            var sb = new StringBuilder();
            sb.Append('[').Append(timestamp).Append("Z] [").Append(level).Append("] [").Append(safeCategory).Append("] ").Append(safeMessage);
            if (ex != null)
            {
                sb.AppendLine();
                sb.Append(Sanitize(ex.ToString()));
            }

            string line = sb.ToString();

            lock (Sync)
            {
                Breadcrumbs.Enqueue(line);
                while (Breadcrumbs.Count > MaxBreadcrumbs)
                    Breadcrumbs.Dequeue();

                try
                {
                    if (!_initialized)
                    {
                        Directory.CreateDirectory(LogsDirectory);
                        _initialized = true;
                    }
                    File.AppendAllText(CurrentLogFilePath, line + Environment.NewLine, Encoding.UTF8);
                }
                catch
                {
                    // Ignore disk write failures during logging.
                }
            }
        }

        public static string Sanitize(string input)
        {
            if (string.IsNullOrEmpty(input))
                return string.Empty;

            string result = input;
            string userName = Environment.UserName;
            if (!string.IsNullOrWhiteSpace(userName) && userName.Length >= 2)
            {
                result = result.Replace(
                    $@"\Users\{userName}\",
                    @"\Users\<USER>\",
                    StringComparison.OrdinalIgnoreCase);
                result = result.Replace(
                    $"/Users/{userName}/",
                    "/Users/<USER>/",
                    StringComparison.OrdinalIgnoreCase);
                result = result.Replace(
                    userName,
                    "<USER>",
                    StringComparison.OrdinalIgnoreCase);
            }

            return result;
        }

        public static IReadOnlyList<string> GetRecentBreadcrumbs()
        {
            lock (Sync)
            {
                return Breadcrumbs.ToArray();
            }
        }

        public static string GetRecentLogTail(int maxChars = 24000)
        {
            lock (Sync)
            {
                try
                {
                    string path = CurrentLogFilePath;
                    if (!File.Exists(path))
                        return string.Join(Environment.NewLine, Breadcrumbs);

                    string content = File.ReadAllText(path, Encoding.UTF8);
                    if (content.Length > maxChars)
                        return content.Substring(content.Length - maxChars);
                    return content;
                }
                catch
                {
                    return string.Join(Environment.NewLine, Breadcrumbs);
                }
            }
        }

        public static string CreateDiagnosticZip(AppSettings settings, string controllerHardwareDumpJson, string? outputDirectory = null)
        {
            string targetDir = !string.IsNullOrWhiteSpace(outputDirectory)
                ? outputDirectory
                : Path.Combine(LogsDirectory, "exports");
            Directory.CreateDirectory(targetDir);

            string zipPath = Path.Combine(targetDir, $"RestPlay-Diagnostic-{DateTime.UtcNow:yyyyMMdd-HHmmss}.zip");

            var sanitizedSettings = new
            {
                settings.MaxSlots,
                settings.ControlProfile,
                settings.Language,
                settings.SwapConfirmCancelButtons,
                settings.CloseSteamWhenPaused,
                settings.AutoPauseOnRdpConnect,
                settings.AutoRestoreKeyboardLayout,
                settings.HideSteamUtilities,
                settings.FetchCoversFromWeb,
                settings.CheckUpdatesOnStartup,
                settings.SendCrashReports,
                HasCustomSentryDsn = !string.IsNullOrWhiteSpace(settings.SentryDsn),
                HasSteamGridDbKey = !string.IsNullOrWhiteSpace(settings.SteamGridDbApiKey),
                settings.LibrarySortMode,
                settings.LibraryViewMode,
                CustomFolderCount = settings.CustomGameFolders?.Count ?? 0,
                HiddenGameCount = settings.HiddenGameIds?.Count ?? 0,
                AppVersion = GetAppVersion(),
                OsVersion = Environment.OSVersion.VersionString,
                Is64BitOs = Environment.Is64BitOperatingSystem,
                IsMsix = AppPaths.IsRunningInMsixContainer(),
                GeneratedAtUtc = DateTime.UtcNow.ToString("O")
            };

            string settingsJson = JsonSerializer.Serialize(sanitizedSettings, new JsonSerializerOptions { WriteIndented = true });
            string controllersJson = string.IsNullOrWhiteSpace(controllerHardwareDumpJson) ? "{}" : Sanitize(controllerHardwareDumpJson);

            using (var zipStream = new FileStream(zipPath, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var archive = new ZipArchive(zipStream, ZipArchiveMode.Create))
            {
                AddTextEntry(archive, "settings-sanitized.json", settingsJson);
                AddTextEntry(archive, "controllers.json", controllersJson);
                AddTextEntry(archive, "breadcrumbs.txt", string.Join(Environment.NewLine, GetRecentBreadcrumbs()));

                lock (Sync)
                {
                    if (Directory.Exists(LogsDirectory))
                    {
                        var recentLogs = new DirectoryInfo(LogsDirectory)
                            .GetFiles("restplay-*.log")
                            .OrderByDescending(f => f.LastWriteTimeUtc)
                            .Take(7);

                        foreach (var file in recentLogs)
                        {
                            try
                            {
                                string text = Sanitize(File.ReadAllText(file.FullName, Encoding.UTF8));
                                AddTextEntry(archive, $"logs/{file.Name}", text);
                            }
                            catch
                            {
                                // Skip locked log file.
                            }
                        }
                    }
                }
            }

            Info("Diagnostics", $"Diagnostic zip created: {Path.GetFileName(zipPath)}");
            return zipPath;
        }

        public static string GetAppVersion()
        {
            var asm = Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly();
            var info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (!string.IsNullOrWhiteSpace(info))
            {
                int plusIdx = info.IndexOf('+');
                return plusIdx > 0 ? info.Substring(0, plusIdx) : info;
            }
            return asm.GetName().Version?.ToString(3) ?? "0.9.0-beta.2";
        }

        private static void AddTextEntry(ZipArchive archive, string entryName, string content)
        {
            var entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
            using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
            writer.Write(content);
        }

        private static void CleanupOldLogsLocked()
        {
            if (!Directory.Exists(LogsDirectory))
                return;

            DateTime cutoff = DateTime.UtcNow.AddDays(-RetentionDays);
            foreach (string file in Directory.EnumerateFiles(LogsDirectory, "restplay-*.log"))
            {
                try
                {
                    if (File.GetLastWriteTimeUtc(file) < cutoff)
                        File.Delete(file);
                }
                catch
                {
                    // Ignore cleanup failures.
                }
            }
        }
    }
}
