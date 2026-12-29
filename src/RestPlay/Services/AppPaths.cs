using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace RestPlay.Services
{
    public static class AppPaths
    {
        private const int AppModelErrorNoPackage = 15700;
        private static readonly object Sync = new object();
        private static string? _resolvedDataDirectory;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetCurrentPackageFullName(ref int packageFullNameLength, StringBuilder? packageFullName);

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
        public static string LogsDirectory => Path.Combine(DataDirectory, "logs");

        public static bool IsRunningInMsixContainer()
        {
            try
            {
                int length = 0;
                int result = GetCurrentPackageFullName(ref length, null);
                if (result != AppModelErrorNoPackage)
                    return true;
            }
            catch
            {
                // Ignore on non-packaged environments.
            }

            string baseDir = AppContext.BaseDirectory ?? string.Empty;
            return baseDir.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase);
        }

        internal static string ResolveDataDirectory(
            string baseDirectory,
            string localAppDataRoot,
            bool migrateLegacy = true)
        {
            string normalizedBase = string.IsNullOrWhiteSpace(baseDirectory)
                ? AppContext.BaseDirectory
                : Path.GetFullPath(baseDirectory);

            string appDataDir = Path.Combine(localAppDataRoot, "RestPlay");
            string legacyOldNameDir = Path.Combine(localAppDataRoot, "PcQuickResume");
            string chosen;

            if (IsRunningInMsixContainer())
            {
                Directory.CreateDirectory(appDataDir);
                chosen = appDataDir;
            }
            else
            {
                string candidate = GetPortableCandidateDirectory(normalizedBase);
                if (IsDirectoryWritable(candidate))
                {
                    chosen = candidate;
                }
                else
                {
                    Directory.CreateDirectory(appDataDir);
                    chosen = appDataDir;
                }
            }

            if (migrateLegacy)
            {
                string normalizedChosen = Path.GetFullPath(chosen).TrimEnd('\\');
                foreach (string legacyDir in new[] { appDataDir, legacyOldNameDir })
                {
                    if (Directory.Exists(legacyDir) &&
                        !string.Equals(Path.GetFullPath(legacyDir).TrimEnd('\\'), normalizedChosen, StringComparison.OrdinalIgnoreCase))
                    {
                        MigrateLegacyDataIfMissing(legacyDir, chosen);
                    }
                }
            }

            return chosen;
        }

        internal static string GetPortableCandidateDirectory(string baseDirectory)
        {
            if (baseDirectory.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            {
                string probe = baseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                for (int i = 0; i < 8; i++)
                {
                    if (File.Exists(Path.Combine(probe, "RestPlay.sln")) ||
                        File.Exists(Path.Combine(probe, "PcQuickResume.sln")))
                    {
                        return Path.Combine(probe, "data");
                    }

                    DirectoryInfo? parent = Directory.GetParent(probe);
                    if (parent == null)
                        break;
                    probe = parent.FullName;
                }
            }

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
                }
            }

            try
            {
                string srcThumbnails = Path.Combine(legacyDir, "thumbnails");
                string dstThumbnails = Path.Combine(targetDir, "thumbnails");
                if (Directory.Exists(srcThumbnails))
                    CopyMissingFiles(srcThumbnails, dstThumbnails);
            }
            catch
            {
            }

            try
            {
                string srcShortcuts = Path.Combine(legacyDir, "Shortcuts");
                string dstShortcuts = Path.Combine(targetDir, "Shortcuts");
                if (Directory.Exists(srcShortcuts))
                {
                    bool dstEmpty = !Directory.Exists(dstShortcuts) || Directory.GetFiles(dstShortcuts).Length == 0;
                    if (dstEmpty)
                        CopyMissingFiles(srcShortcuts, dstShortcuts);
                }
            }
            catch
            {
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
