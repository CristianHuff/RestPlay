using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Win32;
using PcQuickResume.Models;

namespace PcQuickResume.Services
{
    public sealed class StoreGameScanner
    {
        public static string GetShortcutsDirectory()
        {
            return Path.Combine(AppSettings.GetDefaultDataDirectory(), "Shortcuts");
        }

        public List<InstalledGame> ScanAll(AppSettings settings)
        {
            var results = new List<InstalledGame>();

            TryRun(() => results.AddRange(settings.PinnedGames.Select(CloneAsPinned)));
            TryRun(() => results.AddRange(ScanShortcutsFolder()));
            TryRun(() => results.AddRange(ScanSteam()));
            TryRun(() => results.AddRange(ScanEpic()));
            TryRun(() => results.AddRange(ScanGog()));
            TryRun(() => results.AddRange(ScanXboxGamePass()));
            TryRun(() => results.AddRange(ScanUbisoft()));
            TryRun(() => results.AddRange(ScanEaApp()));
            TryRun(() => results.AddRange(ScanBattleNet()));

            // Deduplica mantendo prioridade para itens fixados.
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var deduped = new List<InstalledGame>();
            foreach (var game in results)
            {
                if (string.IsNullOrWhiteSpace(game.Name))
                    continue;

                string key = $"{game.Store}:{game.Name.Trim()}";
                string launchKey = !string.IsNullOrWhiteSpace(game.LaunchTarget)
                    ? game.LaunchTarget.Trim()
                    : key;

                if (seen.Add(key) && (game.IsPinned || seen.Add(launchKey)))
                {
                    deduped.Add(game);
                }
            }

            return deduped
                .OrderByDescending(g => g.IsPinned)
                .ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public static bool LaunchGame(InstalledGame game, out string error)
        {
            error = string.Empty;
            if (game == null || string.IsNullOrWhiteSpace(game.LaunchTarget))
            {
                error = "Alvo de inicialização vazio.";
                return false;
            }

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = game.LaunchTarget,
                    Arguments = game.Arguments ?? string.Empty,
                    UseShellExecute = true
                };

                if (!string.IsNullOrWhiteSpace(game.WorkingDirectory) && Directory.Exists(game.WorkingDirectory))
                {
                    psi.WorkingDirectory = game.WorkingDirectory;
                }

                Process.Start(psi);
                return true;
            }
            catch (Exception ex)
            {
                error = $"Falha ao abrir '{game.Name}': {ex.Message}";
                return false;
            }
        }

        private static InstalledGame CloneAsPinned(InstalledGame g) => new InstalledGame
        {
            Id = g.Id,
            Name = g.Name,
            Store = string.IsNullOrWhiteSpace(g.Store) ? "Fixado" : g.Store,
            LaunchTarget = g.LaunchTarget,
            Arguments = g.Arguments,
            WorkingDirectory = g.WorkingDirectory,
            InstallLocation = g.InstallLocation,
            ExecutablePath = g.ExecutablePath,
            IsPinned = true
        };

        private static IEnumerable<InstalledGame> ScanShortcutsFolder()
        {
            string dir = GetShortcutsDirectory();
            Directory.CreateDirectory(dir);
            var list = new List<InstalledGame>();

            foreach (var file in Directory.EnumerateFiles(dir))
            {
                string ext = Path.GetExtension(file).ToLowerInvariant();
                if (ext is ".lnk" or ".exe" or ".url" or ".bat")
                {
                    list.Add(new InstalledGame
                    {
                        Id = $"local:{file}",
                        Name = Path.GetFileNameWithoutExtension(file),
                        Store = "Local",
                        LaunchTarget = file,
                        WorkingDirectory = dir,
                        ExecutablePath = ext == ".exe" ? file : string.Empty
                    });
                }
            }

            return list;
        }

        private static IEnumerable<InstalledGame> ScanSteam()
        {
            var list = new List<InstalledGame>();
            string? steamPath =
                Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string ??
                Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string ??
                (Directory.Exists(@"C:\Program Files (x86)\Steam") ? @"C:\Program Files (x86)\Steam" : null);

            if (string.IsNullOrWhiteSpace(steamPath) || !Directory.Exists(steamPath))
                return list;

            var libraries = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { steamPath };
            string libraryVdf = Path.Combine(steamPath, "steamapps", "libraryfolders.vdf");
            if (File.Exists(libraryVdf))
            {
                foreach (string extraPath in ParseSteamLibraryFolders(File.ReadAllText(libraryVdf)))
                {
                    if (Directory.Exists(extraPath))
                        libraries.Add(extraPath);
                }
            }

            foreach (string lib in libraries)
            {
                string steamAppsDir = Path.Combine(lib, "steamapps");
                if (!Directory.Exists(steamAppsDir))
                    continue;

                foreach (string acfPath in Directory.EnumerateFiles(steamAppsDir, "appmanifest_*.acf"))
                {
                    var game = ParseSteamAcf(File.ReadAllText(acfPath), steamAppsDir);
                    if (game != null)
                        list.Add(game);
                }
            }

            return list;
        }

        internal static List<string> ParseSteamLibraryFolders(string vdfContent)
        {
            var paths = new List<string>();
            if (string.IsNullOrWhiteSpace(vdfContent))
                return paths;

            foreach (Match match in Regex.Matches(vdfContent, "\"path\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase))
            {
                string raw = match.Groups[1].Value.Replace("\\\\", "\\");
                if (!string.IsNullOrWhiteSpace(raw))
                    paths.Add(raw);
            }

            return paths;
        }

        internal static InstalledGame? ParseSteamAcf(string acfContent, string steamAppsDir = "")
        {
            if (string.IsNullOrWhiteSpace(acfContent))
                return null;

            string appId = ExtractVdfValue(acfContent, "appid");
            string name = ExtractVdfValue(acfContent, "name");
            string installDir = ExtractVdfValue(acfContent, "installdir");

            if (string.IsNullOrWhiteSpace(appId) || string.IsNullOrWhiteSpace(name))
                return null;

            // Ignora redistributables e runtimes.
            if (appId == "228980" ||
                name.Contains("Steamworks Common Redistributables", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("Proton ", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("Steam Linux Runtime", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            string fullInstall = !string.IsNullOrWhiteSpace(steamAppsDir) && !string.IsNullOrWhiteSpace(installDir)
                ? Path.Combine(steamAppsDir, "common", installDir)
                : installDir;

            return new InstalledGame
            {
                Id = $"steam:{appId}",
                Name = name,
                Store = "Steam",
                LaunchTarget = $"steam://rungameid/{appId}",
                InstallLocation = fullInstall
            };
        }

        private static string ExtractVdfValue(string content, string key)
        {
            var match = Regex.Match(
                content,
                $"\"{Regex.Escape(key)}\"\\s+\"([^\"]*)\"",
                RegexOptions.IgnoreCase);
            return match.Success ? match.Groups[1].Value.Replace("\\\\", "\\") : string.Empty;
        }

        private static IEnumerable<InstalledGame> ScanEpic()
        {
            var list = new List<InstalledGame>();
            string manifestsDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "Epic", "EpicGamesLauncher", "Data", "Manifests");

            if (!Directory.Exists(manifestsDir))
                return list;

            foreach (string itemFile in Directory.EnumerateFiles(manifestsDir, "*.item"))
            {
                try
                {
                    var game = ParseEpicManifestJson(File.ReadAllText(itemFile));
                    if (game != null)
                        list.Add(game);
                }
                catch
                {
                    // Skip broken manifest.
                }
            }

            return list;
        }

        internal static InstalledGame? ParseEpicManifestJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return null;

            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (root.TryGetProperty("bIsIncompleteInstall", out var incomplete) &&
                incomplete.ValueKind == JsonValueKind.True)
            {
                return null;
            }

            string displayName = GetJsonString(root, "DisplayName");
            string launchExe = GetJsonString(root, "LaunchExecutable");
            string installLoc = GetJsonString(root, "InstallLocation");
            string catalogNamespace = GetJsonString(root, "CatalogNamespace");
            string catalogItemId = GetJsonString(root, "CatalogItemId");
            string appName = GetJsonString(root, "AppName");

            if (string.IsNullOrWhiteSpace(displayName) || string.IsNullOrWhiteSpace(launchExe))
                return null;

            string fullExe = !string.IsNullOrWhiteSpace(installLoc)
                ? Path.Combine(installLoc, launchExe.Replace('/', '\\'))
                : string.Empty;

            string launchTarget;
            if (!string.IsNullOrWhiteSpace(catalogNamespace) &&
                !string.IsNullOrWhiteSpace(catalogItemId) &&
                !string.IsNullOrWhiteSpace(appName))
            {
                string id = Uri.EscapeDataString($"{catalogNamespace}:{catalogItemId}:{appName}");
                launchTarget = $"com.epicgames.launcher://apps/{id}?action=launch&silent=true";
            }
            else if (!string.IsNullOrWhiteSpace(fullExe))
            {
                launchTarget = fullExe;
            }
            else
            {
                return null;
            }

            return new InstalledGame
            {
                Id = $"epic:{appName}",
                Name = displayName,
                Store = "Epic",
                LaunchTarget = launchTarget,
                InstallLocation = installLoc,
                ExecutablePath = fullExe,
                WorkingDirectory = !string.IsNullOrWhiteSpace(fullExe) ? Path.GetDirectoryName(fullExe) ?? installLoc : installLoc
            };
        }

        private static string GetJsonString(JsonElement root, string name)
        {
            return root.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String
                ? prop.GetString() ?? string.Empty
                : string.Empty;
        }

        private static IEnumerable<InstalledGame> ScanGog()
        {
            var list = new List<InstalledGame>();
            using var rootKey = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\GOG.com\Games");
            if (rootKey == null)
                return list;

            foreach (string subName in rootKey.GetSubKeyNames())
            {
                using var gameKey = rootKey.OpenSubKey(subName);
                if (gameKey == null)
                    continue;

                string name = gameKey.GetValue("gameName") as string ?? string.Empty;
                string exe = gameKey.GetValue("exe") as string ?? string.Empty;
                string path = gameKey.GetValue("path") as string ?? string.Empty;
                string workingDir = gameKey.GetValue("workingDir") as string ?? path;
                string launchParam = gameKey.GetValue("launchParam") as string ?? string.Empty;

                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
                    continue;

                list.Add(new InstalledGame
                {
                    Id = $"gog:{subName}",
                    Name = name,
                    Store = "GOG",
                    LaunchTarget = exe,
                    Arguments = launchParam,
                    WorkingDirectory = workingDir,
                    InstallLocation = path,
                    ExecutablePath = exe
                });
            }

            return list;
        }

        private static IEnumerable<InstalledGame> ScanXboxGamePass()
        {
            var list = new List<InstalledGame>();
            foreach (var drive in DriveInfo.GetDrives())
            {
                if (drive.DriveType != DriveType.Fixed || !drive.IsReady)
                    continue;

                string xboxDir = Path.Combine(drive.RootDirectory.FullName, "XboxGames");
                if (!Directory.Exists(xboxDir))
                    continue;

                foreach (string gameDir in Directory.EnumerateDirectories(xboxDir))
                {
                    string[] candidates =
                    {
                        Path.Combine(gameDir, "Content", "MicrosoftGame.config"),
                        Path.Combine(gameDir, "MicrosoftGame.config")
                    };

                    string? configPath = candidates.FirstOrDefault(File.Exists);
                    if (configPath == null)
                        continue;

                    try
                    {
                        string contentDir = Path.GetDirectoryName(configPath) ?? gameDir;
                        var game = ParseXboxGameConfigXml(File.ReadAllText(configPath), contentDir);
                        if (game != null)
                            list.Add(game);
                    }
                    catch
                    {
                        // Skip malformed XML.
                    }
                }
            }

            return list;
        }

        internal static InstalledGame? ParseXboxGameConfigXml(string xml, string contentDirectory)
        {
            if (string.IsNullOrWhiteSpace(xml))
                return null;

            var doc = XDocument.Parse(xml);
            var shellVisuals = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "ShellVisuals");
            string displayName = shellVisuals?.Attribute("DefaultDisplayName")?.Value ?? string.Empty;
            if (string.IsNullOrWhiteSpace(displayName))
                return null;

            var executableNode = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "Executable");
            string exeName = executableNode?.Attribute("Name")?.Value ?? string.Empty;
            string fullExe = !string.IsNullOrWhiteSpace(exeName) && !string.IsNullOrWhiteSpace(contentDirectory)
                ? Path.Combine(contentDirectory, exeName)
                : string.Empty;

            string helperPath = !string.IsNullOrWhiteSpace(contentDirectory)
                ? Path.Combine(contentDirectory, "gamelaunchhelper.exe")
                : string.Empty;

            string launchTarget = File.Exists(helperPath)
                ? helperPath
                : fullExe;

            if (string.IsNullOrWhiteSpace(launchTarget))
                return null;

            return new InstalledGame
            {
                Id = $"xbox:{displayName}",
                Name = displayName,
                Store = "Xbox",
                LaunchTarget = launchTarget,
                InstallLocation = contentDirectory,
                ExecutablePath = fullExe,
                WorkingDirectory = contentDirectory
            };
        }

        private static IEnumerable<InstalledGame> ScanUbisoft()
        {
            var list = new List<InstalledGame>();
            using var installsKey = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs");
            if (installsKey == null)
                return list;

            foreach (string id in installsKey.GetSubKeyNames())
            {
                using var gameKey = installsKey.OpenSubKey(id);
                string installDir = gameKey?.GetValue("InstallDir") as string ?? string.Empty;
                if (string.IsNullOrWhiteSpace(installDir) || !Directory.Exists(installDir))
                    continue;

                string displayName = Registry.GetValue(
                    $@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Uplay Install {id}",
                    "DisplayName",
                    null) as string ?? new DirectoryInfo(installDir).Name;

                list.Add(new InstalledGame
                {
                    Id = $"ubisoft:{id}",
                    Name = displayName,
                    Store = "Ubisoft",
                    LaunchTarget = $"uplay://launch/{id}/0",
                    InstallLocation = installDir
                });
            }

            return list;
        }

        private static IEnumerable<InstalledGame> ScanEaApp()
        {
            var list = new List<InstalledGame>();
            string[] keys =
            {
                @"SOFTWARE\EA Games",
                @"SOFTWARE\WOW6432Node\EA Games"
            };

            foreach (string keyPath in keys)
            {
                using var eaKey = Registry.LocalMachine.OpenSubKey(keyPath);
                if (eaKey == null)
                    continue;

                foreach (string subName in eaKey.GetSubKeyNames())
                {
                    using var gameKey = eaKey.OpenSubKey(subName);
                    if (gameKey == null)
                        continue;

                    string displayName = gameKey.GetValue("DisplayName") as string ?? string.Empty;
                    string installDir = gameKey.GetValue("Install Dir") as string ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(displayName) || string.IsNullOrWhiteSpace(installDir) || !Directory.Exists(installDir))
                        continue;

                    string exe = FindLikelyGameExecutable(installDir);
                    if (string.IsNullOrWhiteSpace(exe))
                        continue;

                    list.Add(new InstalledGame
                    {
                        Id = $"ea:{displayName}",
                        Name = displayName,
                        Store = "EA",
                        LaunchTarget = exe,
                        InstallLocation = installDir,
                        ExecutablePath = exe,
                        WorkingDirectory = Path.GetDirectoryName(exe) ?? installDir
                    });
                }
            }

            return list;
        }

        private static IEnumerable<InstalledGame> ScanBattleNet()
        {
            var list = new List<InstalledGame>();
            using var uninstallKey = Registry.LocalMachine.OpenSubKey(
                @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall");
            if (uninstallKey == null)
                return list;

            foreach (string subName in uninstallKey.GetSubKeyNames())
            {
                using var appKey = uninstallKey.OpenSubKey(subName);
                if (appKey == null)
                    continue;

                string publisher = appKey.GetValue("Publisher") as string ?? string.Empty;
                string displayName = appKey.GetValue("DisplayName") as string ?? string.Empty;
                string installLoc = appKey.GetValue("InstallLocation") as string ?? string.Empty;

                if (!publisher.Contains("Blizzard", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (string.IsNullOrWhiteSpace(displayName) ||
                    string.Equals(displayName, "Battle.net", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (string.IsNullOrWhiteSpace(installLoc) || !Directory.Exists(installLoc))
                    continue;

                string exe = FindLikelyGameExecutable(installLoc);
                if (string.IsNullOrWhiteSpace(exe))
                    continue;

                list.Add(new InstalledGame
                {
                    Id = $"bnet:{displayName}",
                    Name = displayName,
                    Store = "Battle.net",
                    LaunchTarget = exe,
                    InstallLocation = installLoc,
                    ExecutablePath = exe,
                    WorkingDirectory = Path.GetDirectoryName(exe) ?? installLoc
                });
            }

            return list;
        }

        private static string FindLikelyGameExecutable(string directory)
        {
            try
            {
                string[] blockedTerms =
                {
                    "unins", "setup", "touchup", "cleanup", "redist", "eacoreserver",
                    "crash", "report", "launcher", "update", "vcredist", "dxsetup"
                };

                var candidates = Directory.EnumerateFiles(directory, "*.exe", SearchOption.TopDirectoryOnly)
                    .Where(path =>
                    {
                        string name = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
                        return !blockedTerms.Any(term => name.Contains(term));
                    })
                    .OrderByDescending(path => new FileInfo(path).Length)
                    .ToList();

                return candidates.FirstOrDefault() ?? string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }

        private static void TryRun(Action action)
        {
            try
            {
                action();
            }
            catch
            {
                // Keep scanning other stores even if one fails.
            }
        }
    }
}
