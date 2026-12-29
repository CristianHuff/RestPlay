using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Win32;
using RestPlay.Interop;
using RestPlay.Models;

namespace RestPlay.Services
{
    public sealed class StoreGameScanner
    {
        private static readonly HashSet<string> KnownSteamUtilities = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "SteamVR",
            "fpsVR",
            "OVR Advanced Settings",
            "PlayStation®VR2 App",
            "Steam 360 Video Player",
            "Lossless Scaling",
            "DSX",
            "Wallpaper Engine",
            "Desktop+",
            "Virtual Desktop Streamer",
            "Driver4VR"
        };

        private static readonly string[] StoreTabOrder =
        {
            "Steam", "Xbox", "Epic", "GOG", "Battle.net", "Ubisoft", "EA", "Amazon", "Emuladores", "Local"
        };

        private static readonly (string Pattern, string DisplayName)[] KnownEmulators =
        {
            ("retroarch", "RetroArch"),
            ("pcsx2", "PCSX2"),
            ("rpcs3", "RPCS3"),
            ("dolphin", "Dolphin"),
            ("duckstation", "DuckStation"),
            ("ppsspp", "PPSSPP"),
            ("cemu", "Cemu"),
            ("ryujinx", "Ryujinx"),
            ("yuzu", "Yuzu"),
            ("suyu", "Suyu"),
            ("sudachi", "Sudachi"),
            ("fritchii", "Fritchii"),
            ("citron", "Citron"),
            ("eden", "Eden"),
            ("azahar", "Azahar"),
            ("citra", "Citra"),
            ("melonds", "melonDS"),
            ("mgba", "mGBA"),
            ("xemu", "xemu"),
            ("xenia", "Xenia"),
            ("shadps4", "shadPS4"),
            ("vita3k", "Vita3K"),
            ("flycast", "Flycast"),
            ("mame", "MAME"),
            ("dosbox", "DOSBox"),
            ("scummvm", "ScummVM")
        };

        public static string GetShortcutsDirectory(string? dataDirectory = null)
        {
            string baseDir = string.IsNullOrWhiteSpace(dataDirectory)
                ? AppSettings.GetDefaultDataDirectory()
                : dataDirectory;
            return Path.Combine(baseDir, "Shortcuts");
        }

        public List<InstalledGame> ScanAll(AppSettings settings, string? dataDirectory = null)
        {
            var results = new List<InstalledGame>();
            string? steamPath = ResolveSteamPath();

            TryRun(() => results.AddRange(settings.PinnedGames.Select(CloneAsPinned)));
            TryRun(() => results.AddRange(ScanShortcutsFolder(dataDirectory)));
            TryRun(() => results.AddRange(ScanSteam(steamPath)));
            TryRun(() => results.AddRange(ScanEpic()));
            TryRun(() => results.AddRange(ScanGog()));
            TryRun(() => results.AddRange(ScanXboxGamePass()));
            TryRun(() => results.AddRange(ScanUbisoft()));
            TryRun(() => results.AddRange(ScanEaApp()));
            TryRun(() => results.AddRange(ScanBattleNet()));
            TryRun(() => results.AddRange(ScanAmazonGames()));
            TryRun(() => results.AddRange(ScanCustomFolders(settings.CustomGameFolders)));

            // Deduplica mantendo prioridade para itens fixados.
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var deduped = new List<InstalledGame>();
            foreach (var game in results)
            {
                if (string.IsNullOrWhiteSpace(game.Name))
                    continue;

                string key = $"{game.Store}:{GameArtworkResolver.NormalizeTitle(game.Name)}";
                string launchKey = !string.IsNullOrWhiteSpace(game.LaunchTarget)
                    ? game.LaunchTarget.Trim()
                    : key;

                if (seen.Add(key) && (game.IsPinned || seen.Add(launchKey)))
                {
                    deduped.Add(game);
                }
            }

            // Sincroniza capas: Personalizada -> cache local da loja -> cache Web -> ícone .exe
            GameArtworkResolver.PopulateArtwork(deduped, settings, steamPath, dataDirectory);

            return deduped
                .OrderByDescending(g => g.IsPinned)
                .ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        internal static bool TryClassifyEmulatorExecutable(string executablePath, out string emulatorDisplayName)
        {
            emulatorDisplayName = string.Empty;
            if (string.IsNullOrWhiteSpace(executablePath))
                return false;

            string fileName = Path.GetFileNameWithoutExtension(executablePath).ToLowerInvariant();
            foreach (var (pattern, displayName) in KnownEmulators)
            {
                if (fileName == pattern ||
                    fileName.StartsWith(pattern + "-", StringComparison.OrdinalIgnoreCase) ||
                    fileName.StartsWith(pattern + "_", StringComparison.OrdinalIgnoreCase) ||
                    fileName.StartsWith(pattern + " ", StringComparison.OrdinalIgnoreCase) ||
                    (pattern.Length >= 5 && fileName.Contains(pattern, StringComparison.OrdinalIgnoreCase)))
                {
                    emulatorDisplayName = displayName;
                    return true;
                }
            }

            return false;
        }

        public static List<(string Key, string Label)> BuildVisibleStoreTabs(
            IEnumerable<InstalledGame> allGames,
            AppSettings settings)
        {
            var hiddenSet = new HashSet<string>(settings.HiddenGameIds ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
            var list = (allGames ?? Enumerable.Empty<InstalledGame>()).ToList();

            var hiddenItems = list.Where(g => hiddenSet.Contains(g.Id)).ToList();
            var visiblePool = list
                .Where(g => !hiddenSet.Contains(g.Id))
                .Where(g => !settings.HideSteamUtilities || !g.IsUtility || g.IsPinned)
                .ToList();

            var tabs = new List<(string Key, string Label)>
            {
                ("Todos", $"{Loc.TranslateStoreLabel("Todos")} ({visiblePool.Count})")
            };

            int pinnedCount = visiblePool.Count(g => g.IsPinned);
            if (pinnedCount > 0)
            {
                tabs.Add(("Fixados", $"{Loc.TranslateStoreLabel("Fixados")} ({pinnedCount})"));
            }

            foreach (string store in StoreTabOrder)
            {
                int count = visiblePool.Count(g => string.Equals(g.Store, store, StringComparison.OrdinalIgnoreCase));
                if (count > 0)
                {
                    tabs.Add((store, $"{Loc.TranslateStoreLabel(store)} ({count})"));
                }
            }

            if (hiddenItems.Count > 0)
            {
                tabs.Add(("Ocultos", $"{Loc.TranslateStoreLabel("Ocultos")} ({hiddenItems.Count})"));
            }

            return tabs;
        }

        public static List<string> DiscoverCommonFoldersOnDrives()
        {
            string[] commonNames =
            {
                "Games", "Jogos", "Emuladores", "Emulators",
                "Recompilados", "Abandonware", "Abandoware", "ROMs"
            };

            var found = new List<string>();
            foreach (var drive in DriveInfo.GetDrives())
            {
                if (drive.DriveType != DriveType.Fixed || !drive.IsReady)
                    continue;

                foreach (string name in commonNames)
                {
                    string candidate = Path.Combine(drive.RootDirectory.FullName, name);
                    if (Directory.Exists(candidate))
                        found.Add(candidate);
                }
            }

            return found
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public static bool LaunchGame(InstalledGame game, out string error)
        {
            error = string.Empty;
            if (game == null || string.IsNullOrWhiteSpace(game.LaunchTarget))
            {
                error = Loc.Pick("Alvo de inicialização vazio.", "Empty launch target.");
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
                error = Loc.Format("Falha ao abrir '{0}': {1}", "Failed to launch '{0}': {1}", game.Name, ex.Message);
                return false;
            }
        }

        private static InstalledGame CloneAsPinned(InstalledGame g) => new InstalledGame
        {
            Id = g.Id,
            ProductId = g.ProductId,
            Name = g.Name,
            Store = string.IsNullOrWhiteSpace(g.Store) ? "Fixado" : g.Store,
            LaunchTarget = g.LaunchTarget,
            Arguments = g.Arguments,
            WorkingDirectory = g.WorkingDirectory,
            InstallLocation = g.InstallLocation,
            ExecutablePath = g.ExecutablePath,
            CoverImagePath = g.CoverImagePath,
            IconImagePath = g.IconImagePath,
            ArtworkSource = g.ArtworkSource,
            IsUtility = g.IsUtility,
            IsPinned = true
        };

        private static string? ResolveSteamPath()
        {
            string? path =
                Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string ??
                Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string ??
                (Directory.Exists(@"C:\Program Files (x86)\Steam") ? @"C:\Program Files (x86)\Steam" : null);

            return !string.IsNullOrWhiteSpace(path) && Directory.Exists(path) ? path : null;
        }

        private static IEnumerable<InstalledGame> ScanShortcutsFolder(string? dataDirectory = null)
        {
            string dir = GetShortcutsDirectory(dataDirectory);
            Directory.CreateDirectory(dir);
            var list = new List<InstalledGame>();

            foreach (var file in Directory.EnumerateFiles(dir))
            {
                string ext = Path.GetExtension(file).ToLowerInvariant();
                if (ext is ".lnk" or ".exe" or ".url" or ".bat")
                {
                    bool isEmu = ext == ".exe" && TryClassifyEmulatorExecutable(file, out string emuName);
                    list.Add(new InstalledGame
                    {
                        Id = $"local:{file}",
                        Name = isEmu ? Path.GetFileNameWithoutExtension(file) : Path.GetFileNameWithoutExtension(file),
                        Store = isEmu ? "Emuladores" : "Local",
                        LaunchTarget = file,
                        WorkingDirectory = dir,
                        ExecutablePath = ext == ".exe" ? file : string.Empty
                    });
                }
            }

            return list;
        }

        private static IEnumerable<InstalledGame> ScanSteam(string? steamPath)
        {
            var list = new List<InstalledGame>();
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
                ProductId = appId,
                Name = name,
                Store = "Steam",
                LaunchTarget = $"steam://rungameid/{appId}",
                InstallLocation = fullInstall,
                IsUtility = KnownSteamUtilities.Contains(name.Trim())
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
                ProductId = appName,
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
            using (var rootKey = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\GOG.com\Games"))
            {
                if (rootKey != null)
                {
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
                            ProductId = subName,
                            Name = name,
                            Store = "GOG",
                            LaunchTarget = exe,
                            Arguments = launchParam,
                            WorkingDirectory = workingDir,
                            InstallLocation = path,
                            ExecutablePath = exe
                        });
                    }
                }
            }

            // Fallback: varre goggame-*.info em pastas GOG Games / GOG Galaxy
            foreach (var drive in DriveInfo.GetDrives())
            {
                if (drive.DriveType != DriveType.Fixed || !drive.IsReady)
                    continue;

                string[] gogRoots =
                {
                    Path.Combine(drive.RootDirectory.FullName, "GOG Games"),
                    Path.Combine(drive.RootDirectory.FullName, "GOG Galaxy")
                };

                foreach (string gogRoot in gogRoots)
                {
                    if (!Directory.Exists(gogRoot))
                        continue;

                    foreach (string gameDir in Directory.EnumerateDirectories(gogRoot))
                    {
                        foreach (string infoPath in Directory.EnumerateFiles(gameDir, "goggame-*.info", SearchOption.TopDirectoryOnly))
                        {
                            try
                            {
                                using var doc = JsonDocument.Parse(File.ReadAllText(infoPath));
                                var root = doc.RootElement;
                                string name = GetJsonString(root, "name");
                                string gameId = GetJsonString(root, "gameId");
                                if (string.IsNullOrWhiteSpace(name))
                                    continue;

                                string exe = string.Empty;
                                string args = string.Empty;
                                if (root.TryGetProperty("playTasks", out var tasks) && tasks.ValueKind == JsonValueKind.Array)
                                {
                                    foreach (var task in tasks.EnumerateArray())
                                    {
                                        bool isPrimary = task.TryGetProperty("isPrimary", out var p) && p.ValueKind == JsonValueKind.True;
                                        string relPath = GetJsonString(task, "path");
                                        if (!string.IsNullOrWhiteSpace(relPath))
                                        {
                                            string candidate = Path.Combine(gameDir, relPath.Replace('/', '\\'));
                                            if (File.Exists(candidate) && (isPrimary || string.IsNullOrWhiteSpace(exe)))
                                            {
                                                exe = candidate;
                                                args = GetJsonString(task, "arguments");
                                                if (isPrimary)
                                                    break;
                                            }
                                        }
                                    }
                                }

                                if (string.IsNullOrWhiteSpace(exe))
                                    exe = FindLikelyGameExecutable(gameDir);

                                if (string.IsNullOrWhiteSpace(exe))
                                    continue;

                                list.Add(new InstalledGame
                                {
                                    Id = $"gog:{gameId}",
                                    ProductId = gameId,
                                    Name = name,
                                    Store = "GOG",
                                    LaunchTarget = exe,
                                    Arguments = args,
                                    WorkingDirectory = Path.GetDirectoryName(exe) ?? gameDir,
                                    InstallLocation = gameDir,
                                    ExecutablePath = exe
                                });
                            }
                            catch
                            {
                                // Skip broken goggame info.
                            }
                        }
                    }
                }
            }

            return list;
        }

        private static IEnumerable<InstalledGame> ScanXboxGamePass()
        {
            var list = new List<InstalledGame>();
            var rootsToCheck = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var drive in DriveInfo.GetDrives())
            {
                if (drive.DriveType != DriveType.Fixed || !drive.IsReady)
                    continue;

                string root = drive.RootDirectory.FullName;
                string gamingRootFile = Path.Combine(root, ".GamingRoot");
                if (File.Exists(gamingRootFile))
                {
                    try
                    {
                        string? relativeFolder = ParseGamingRootFile(File.ReadAllBytes(gamingRootFile));
                        if (!string.IsNullOrWhiteSpace(relativeFolder))
                        {
                            string combined = Path.Combine(root, relativeFolder.TrimStart('\\', '/'));
                            if (Directory.Exists(combined))
                                rootsToCheck.Add(combined);
                        }
                    }
                    catch
                    {
                        // Ignore unreadable .GamingRoot.
                    }
                }

                string defaultXboxGames = Path.Combine(root, "XboxGames");
                if (Directory.Exists(defaultXboxGames))
                    rootsToCheck.Add(defaultXboxGames);

                string altXbox = Path.Combine(root, "Xbox");
                if (Directory.Exists(altXbox))
                    rootsToCheck.Add(altXbox);
            }

            foreach (string xboxDir in rootsToCheck)
            {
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

        internal static string? ParseGamingRootFile(byte[] bytes)
        {
            if (bytes == null || bytes.Length < 4)
                return null;

            // Formato binário RGBX + uint32 + string UTF-16LE terminada em nulo.
            int offset = 0;
            if (bytes.Length >= 8 &&
                bytes[0] == (byte)'R' &&
                bytes[1] == (byte)'G' &&
                bytes[2] == (byte)'B' &&
                bytes[3] == (byte)'X')
            {
                offset = 8;
            }

            string decoded = Encoding.Unicode.GetString(bytes, offset, bytes.Length - offset);
            string cleaned = new string(decoded.TakeWhile(c => c != '\0').ToArray())
                .Trim()
                .Trim('\\', '/');

            return string.IsNullOrWhiteSpace(cleaned) ? null : cleaned;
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

            // Tenta extrair imagem de capa/splash do MicrosoftGame.config
            string coverPath = string.Empty;
            if (shellVisuals != null && !string.IsNullOrWhiteSpace(contentDirectory))
            {
                string[] imgAttrs = { "SplashScreenImage", "Square480x480Logo", "Square150x150Logo", "Logo", "StoreLogo" };
                foreach (string attr in imgAttrs)
                {
                    string relImg = shellVisuals.Attribute(attr)?.Value ?? string.Empty;
                    if (!string.IsNullOrWhiteSpace(relImg))
                    {
                        string candidate = Path.Combine(contentDirectory, relImg.Replace('/', '\\'));
                        if (File.Exists(candidate))
                        {
                            coverPath = candidate;
                            break;
                        }
                    }
                }
            }

            return new InstalledGame
            {
                Id = $"xbox:{displayName}",
                Name = displayName,
                Store = "Xbox",
                LaunchTarget = launchTarget,
                InstallLocation = contentDirectory,
                ExecutablePath = fullExe,
                WorkingDirectory = contentDirectory,
                CoverImagePath = coverPath,
                ArtworkSource = !string.IsNullOrWhiteSpace(coverPath) ? "Loja" : string.Empty
            };
        }

        private static IEnumerable<InstalledGame> ScanUbisoft()
        {
            var list = new List<InstalledGame>();
            using (var installsKey = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs"))
            {
                if (installsKey != null)
                {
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
                            ProductId = id,
                            Name = displayName,
                            Store = "Ubisoft",
                            LaunchTarget = $"uplay://launch/{id}/0",
                            InstallLocation = installDir
                        });
                    }
                }
            }

            // Fallback: settings.yaml
            string settingsYaml = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Ubisoft Game Launcher", "settings.yaml");
            if (File.Exists(settingsYaml))
            {
                string text = File.ReadAllText(settingsYaml);
                var match = Regex.Match(text, @"game_installation_path:\s*(.+)", RegexOptions.IgnoreCase);
                if (match.Success)
                {
                    string gamesPath = match.Groups[1].Value.Trim().Trim('"', '\'');
                    if (Directory.Exists(gamesPath))
                    {
                        foreach (string dir in Directory.EnumerateDirectories(gamesPath))
                        {
                            string exe = FindLikelyGameExecutable(dir);
                            if (string.IsNullOrWhiteSpace(exe))
                                continue;

                            list.Add(new InstalledGame
                            {
                                Id = $"ubisoft-dir:{dir}",
                                Name = new DirectoryInfo(dir).Name,
                                Store = "Ubisoft",
                                LaunchTarget = exe,
                                ExecutablePath = exe,
                                InstallLocation = dir,
                                WorkingDirectory = Path.GetDirectoryName(exe) ?? dir
                            });
                        }
                    }
                }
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

                    // Evita duplicar jogos da EA instalados via Steam.
                    if (installDir.Contains(@"\steamapps\common\", StringComparison.OrdinalIgnoreCase))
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
            var uninstallRoots = new (RegistryKey Hive, string Path)[]
            {
                (Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
                (Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
                (Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall")
            };

            foreach (var (hive, subPath) in uninstallRoots)
            {
                using var uninstallKey = hive.OpenSubKey(subPath);
                if (uninstallKey == null)
                    continue;

                foreach (string subName in uninstallKey.GetSubKeyNames())
                {
                    using var appKey = uninstallKey.OpenSubKey(subName);
                    if (appKey == null)
                        continue;

                    string publisher = appKey.GetValue("Publisher") as string ?? string.Empty;
                    string displayName = appKey.GetValue("DisplayName") as string ?? string.Empty;
                    string installLoc = appKey.GetValue("InstallLocation") as string ?? string.Empty;

                    bool isBlizzard =
                        publisher.Contains("Blizzard", StringComparison.OrdinalIgnoreCase) ||
                        installLoc.Contains(@"\Blizzard\", StringComparison.OrdinalIgnoreCase);

                    if (!isBlizzard)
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
            }

            // Fallback: pastas <Drive>:\Blizzard\*
            foreach (var drive in DriveInfo.GetDrives())
            {
                if (drive.DriveType != DriveType.Fixed || !drive.IsReady)
                    continue;

                string blizzDir = Path.Combine(drive.RootDirectory.FullName, "Blizzard");
                if (!Directory.Exists(blizzDir))
                    continue;

                foreach (string dir in Directory.EnumerateDirectories(blizzDir))
                {
                    string name = new DirectoryInfo(dir).Name;
                    if (string.Equals(name, "Battle.net", StringComparison.OrdinalIgnoreCase))
                        continue;

                    string exe = FindLikelyGameExecutable(dir);
                    if (string.IsNullOrWhiteSpace(exe))
                        continue;

                    list.Add(new InstalledGame
                    {
                        Id = $"bnet-dir:{dir}",
                        Name = name,
                        Store = "Battle.net",
                        LaunchTarget = exe,
                        InstallLocation = dir,
                        ExecutablePath = exe,
                        WorkingDirectory = Path.GetDirectoryName(exe) ?? dir
                    });
                }
            }

            return list;
        }

        private static IEnumerable<InstalledGame> ScanAmazonGames()
        {
            var list = new List<InstalledGame>();
            string dbPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Amazon Games", "Data", "Games", "Sql", "GameInstallInfo.sqlite");
            if (!File.Exists(dbPath))
                return list;

            const string sql = "SELECT Id, ProductTitle, InstallDirectory FROM DbSet WHERE Installed = 1";
            var rows = WinSqlite.QueryRows(dbPath, sql, row => (
                Id: row.GetString(0),
                Title: row.GetString(1),
                Dir: row.GetString(2)
            ));

            foreach (var row in rows)
            {
                if (string.IsNullOrWhiteSpace(row.Title) || string.IsNullOrWhiteSpace(row.Dir) || !Directory.Exists(row.Dir))
                    continue;

                string exe = FindLikelyGameExecutable(row.Dir);
                if (string.IsNullOrWhiteSpace(exe))
                    continue;

                list.Add(new InstalledGame
                {
                    Id = $"amazon:{row.Id}",
                    ProductId = row.Id,
                    Name = row.Title,
                    Store = "Amazon",
                    LaunchTarget = exe,
                    InstallLocation = row.Dir,
                    ExecutablePath = exe,
                    WorkingDirectory = Path.GetDirectoryName(exe) ?? row.Dir
                });
            }

            return list;
        }

        private static IEnumerable<InstalledGame> ScanCustomFolders(IEnumerable<string> customFolders)
        {
            var list = new List<InstalledGame>();
            if (customFolders == null)
                return list;

            foreach (string folder in customFolders.Where(f => !string.IsNullOrWhiteSpace(f) && Directory.Exists(f)))
            {
                foreach (string sub in Directory.EnumerateDirectories(folder))
                {
                    string rootExeInSub = FindLikelyGameExecutable(sub, maxDepth: 0);
                    if (!string.IsNullOrWhiteSpace(rootExeInSub))
                    {
                        list.Add(CreateLocalOrEmulatorItem(sub, rootExeInSub));
                        continue;
                    }

                    string deepExe = FindLikelyGameExecutable(sub, maxDepth: 2);
                    if (!string.IsNullOrWhiteSpace(deepExe))
                    {
                        list.Add(CreateLocalOrEmulatorItem(sub, deepExe));
                        continue;
                    }

                    // Se for pasta agrupadora (ex.: Emuladores\Sony\PCSX2), verifica subpastas de 2º nível.
                    try
                    {
                        foreach (string nested in Directory.EnumerateDirectories(sub))
                        {
                            string nestedExe = FindLikelyGameExecutable(nested, maxDepth: 1);
                            if (!string.IsNullOrWhiteSpace(nestedExe))
                            {
                                list.Add(CreateLocalOrEmulatorItem(nested, nestedExe));
                            }
                        }
                    }
                    catch
                    {
                        // Skip inaccessible folder.
                    }
                }

                // Se a própria pasta tiver um .exe na raiz, adiciona também.
                string rootExe = FindLikelyGameExecutable(folder, maxDepth: 0);
                if (!string.IsNullOrWhiteSpace(rootExe))
                {
                    list.Add(CreateLocalOrEmulatorItem(folder, rootExe));
                }
            }

            return list;
        }

        private static InstalledGame CreateLocalOrEmulatorItem(string installDir, string exePath)
        {
            string folderName = CleanLocalFolderName(new DirectoryInfo(installDir).Name);
            bool isEmu = TryClassifyEmulatorExecutable(exePath, out string emuDisplayName);
            string displayName = isEmu && folderName.Length <= 3 ? emuDisplayName : folderName;

            return new InstalledGame
            {
                Id = isEmu ? $"emu-dir:{installDir}" : $"local-dir:{installDir}",
                Name = isEmu && !string.IsNullOrWhiteSpace(emuDisplayName) &&
                       !folderName.Contains(emuDisplayName, StringComparison.OrdinalIgnoreCase)
                    ? emuDisplayName
                    : displayName,
                Store = isEmu ? "Emuladores" : "Local",
                LaunchTarget = exePath,
                InstallLocation = installDir,
                ExecutablePath = exePath,
                WorkingDirectory = Path.GetDirectoryName(exePath) ?? installDir
            };
        }

        private static string CleanLocalFolderName(string folderName)
        {
            return folderName.Replace('-', ' ').Replace('_', ' ').Trim();
        }

        internal static string FindLikelyGameExecutable(string directory, int maxDepth = 2)
        {
            if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
                return string.Empty;

            string[] blockedTerms =
            {
                "unins", "setup", "touchup", "cleanup", "redist", "eacoreserver",
                "crash", "report", "update", "vcredist", "dxsetup", "blizzarderror",
                "texcompress", "error", "helper"
            };

            try
            {
                // Prioriza executáveis válidos na raiz (evita pegar runtime interno quando há launcher do próprio jogo na raiz).
                for (int depth = 0; depth <= maxDepth; depth++)
                {
                    var dirs = GetDirectoriesAtDepth(directory, depth);
                    var candidates = new List<string>();
                    foreach (string d in dirs)
                    {
                        try
                        {
                            foreach (string path in Directory.EnumerateFiles(d, "*.exe", SearchOption.TopDirectoryOnly))
                            {
                                string name = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
                                if (!blockedTerms.Any(term => name.Contains(term)))
                                    candidates.Add(path);
                            }
                        }
                        catch
                        {
                            // Skip inaccessible subdir.
                        }
                    }

                    if (candidates.Count > 0)
                    {
                        return candidates
                            .OrderByDescending(path => new FileInfo(path).Length)
                            .First();
                    }
                }
            }
            catch
            {
                return string.Empty;
            }

            return string.Empty;
        }

        private static List<string> GetDirectoriesAtDepth(string root, int depth)
        {
            var current = new List<string> { root };
            for (int i = 0; i < depth; i++)
            {
                var next = new List<string>();
                foreach (string d in current)
                {
                    try
                    {
                        next.AddRange(Directory.EnumerateDirectories(d));
                    }
                    catch
                    {
                        // Skip inaccessible folder.
                    }
                }
                current = next;
                if (current.Count == 0)
                    break;
            }
            return current;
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
