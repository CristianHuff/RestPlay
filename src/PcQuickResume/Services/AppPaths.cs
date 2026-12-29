using System;
using System.IO;

namespace PcQuickResume.Services
{
    public static class AppPaths
    {
        private static readonly object Sync = new object();
        private static string? _resolvedDataDirectory;

        public static string DataDirectory
        {
            get
            {
                lock (Sync)
                {
                    if (string.IsNullOrEmpty(_resolvedDataDirectory))
                    {
                        _resolvedDataDirectory = ResolveDataDirectory(
                            AppContext.BaseDirectory,
                            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                            migrateLegacy: true);
                    }
                    return _resolvedDataDirectory;
                }
            }
        }

        public static string SettingsFilePath => Path.Combine(DataDirectory, "settings.json");
        public static string PlaytimeFilePath => Path.Combine(DataDirectory, "playtime.json");
        public static string SlotsFilePath => Path.Combine(DataDirectory, "active-slots.json");
        public static string CoversDirectory => Path.Combine(DataDirectory, "covers");
        public static string IconsDirectory => Path.Combine(DataDirectory, "icon-cache");
        public static string ThumbnailsDirectory => Path.Combine(DataDirectory, "thumbnails");
        public static string ShortcutsDirectory => Path.Combine(DataDirectory, "Shortcuts");
        public static string UpdatesDirectory => Path.Combine(DataDirectory, "updates");

        internal static string ResolveDataDirectory(
            string baseDirectory,
            string localAppDataRoot,
            bool migrateLegacy = true)
        {
            string normalizedBase = string.IsNullOrWhiteSpace(baseDirectory)
                ? AppContext.BaseDirectory
                : Path.GetFullPath(baseDirectory);

            string legacyDir = Path.Combine(localAppDataRoot, "PcQuickResume");
            string candidate = GetPortableCandidateDirectory(normalizedBase);

            string chosen;
            if (IsDirectoryWritable(candidate))
            {
                chosen = candidate;
            }
            else
            {
                Directory.CreateDirectory(legacyDir);
                chosen = legacyDir;
            }

            if (migrateLegacy &&
                Directory.Exists(legacyDir) &&
                !string.Equals(Path.GetFullPath(legacyDir).TrimEnd('\\'), Path.GetFullPath(chosen).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            {
                MigrateLegacyDataIfMissing(legacyDir, chosen);
            }

            return chosen;
        }

        internal static string GetPortableCandidateDirectory(string baseDirectory)
        {
            // Em checkout de desenvolvimento (...\bin\x64\Release\net9.0-windows\), centraliza em <repoRoot>\data.
            if (baseDirectory.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            {
                string probe = baseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                for (int i = 0; i < 8; i++)
                {
                    if (File.Exists(Path.Combine(probe, "PcQuickResume.sln")))
                    {
                        return Path.Combine(probe, "data");
                    }

                    DirectoryInfo? parent = Directory.GetParent(probe);
                    if (parent == null)
                        break;
                    probe = parent.FullName;
                }
            }

            // Em release portátil extraída em qualquer pasta, usa .\data ao lado do executável.
            return Path.Combine(baseDirectory, "data");
        }

        private static bool IsDirectoryWritable(string directoryPath)
        {
            try
            {
                Directory.CreateDirectory(directoryPath);
                string probeFile = Path.Combine(directoryPath, $".write_probe_{Guid.NewGuid():N}");
                File.WriteAllText(probeFile, "ok");
                File.Delete(probeFile);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static void MigrateLegacyDataIfMissing(string legacyDir, string targetDir)
        {
            string[] filesToCopy = { "settings.json", "playtime.json", "active-slots.json" };
            foreach (string fileName in filesToCopy)
            {
                try
                {
                    string src = Path.Combine(legacyDir, fileName);
                    string dst = Path.Combine(targetDir, fileName);
                    if (File.Exists(src) && !File.Exists(dst))
                    {
                        Directory.CreateDirectory(targetDir);
                        File.Copy(src, dst, overwrite: false);
                    }
                }
                catch
                {
                    // Best-effort migration.
                }
            }

            try
            {
                string srcThumbnails = Path.Combine(legacyDir, "thumbnails");
                string dstThumbnails = Path.Combine(targetDir, "thumbnails");
                if (Directory.Exists(srcThumbnails))
                {
                    CopyMissingFiles(srcThumbnails, dstThumbnails);
                }
            }
            catch
            {
                // Best-effort migration.
            }

            try
            {
                string srcShortcuts = Path.Combine(legacyDir, "Shortcuts");
                string dstShortcuts = Path.Combine(targetDir, "Shortcuts");
                if (Directory.Exists(srcShortcuts))
                {
                    bool dstEmpty = !Directory.Exists(dstShortcuts) || Directory.GetFiles(dstShortcuts).Length == 0;
                    if (dstEmpty)
                    {
                        CopyMissingFiles(srcShortcuts, dstShortcuts);
                    }
                }
            }
            catch
            {
                // Best-effort migration.
            }
        }

        private static void CopyMissingFiles(string srcDir, string dstDir)
        {
            Directory.CreateDirectory(dstDir);
            foreach (string srcFile in Directory.EnumerateFiles(srcDir))
            {
                string fileName = Path.GetFileName(srcFile);
                string dstFile = Path.Combine(dstDir, fileName);
                if (!File.Exists(dstFile))
                {
                    File.Copy(srcFile, dstFile, overwrite: false);
                }
            }
        }
    }
}
