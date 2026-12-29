using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using PcQuickResume.Models;

namespace PcQuickResume.Services
{
    public static class GameArtworkResolver
    {
        public static void PopulateArtwork(
            List<InstalledGame> games,
            AppSettings settings,
            string? steamPath,
            string? customDataDirectory = null)
        {
            string dataDir = string.IsNullOrWhiteSpace(customDataDirectory)
                ? AppSettings.GetDefaultDataDirectory()
                : customDataDirectory;
            string coversDir = Path.Combine(dataDir, "covers");
            string iconsDir = Path.Combine(dataDir, "icon-cache");
            string steamCacheDir = !string.IsNullOrWhiteSpace(steamPath)
                ? Path.Combine(steamPath, "appcache", "librarycache")
                : string.Empty;

            foreach (var game in games)
            {
                try
                {
                    // 1. Capa personalizada escolhida manualmente pelo usuário
                    string? customCover = ResolveCustomCoverOverride(game, settings);
                    if (!string.IsNullOrWhiteSpace(customCover) && File.Exists(customCover))
                    {
                        game.CoverImagePath = customCover;
                        game.ArtworkSource = "Personalizada";
                        continue;
                    }

                    // 2. Cache local da loja (Steam librarycache ou Xbox MicrosoftGame.config)
                    if (string.Equals(game.Store, "Steam", StringComparison.OrdinalIgnoreCase) &&
                        !string.IsNullOrWhiteSpace(game.ProductId) &&
                        Directory.Exists(steamCacheDir))
                    {
                        string? steamCover = FindSteamCachedCover(steamCacheDir, game.ProductId);
                        if (!string.IsNullOrWhiteSpace(steamCover))
                        {
                            game.CoverImagePath = steamCover;
                            game.ArtworkSource = "Loja";
                            continue;
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(game.CoverImagePath) && File.Exists(game.CoverImagePath))
                    {
                        if (string.IsNullOrWhiteSpace(game.ArtworkSource))
                            game.ArtworkSource = "Loja";
                        continue;
                    }

                    // 3. Cache local de capas baixadas da Web (.\data\covers)
                    string? webCached = FindCachedWebCover(game, coversDir);
                    if (!string.IsNullOrWhiteSpace(webCached))
                    {
                        game.CoverImagePath = webCached;
                        game.ArtworkSource = "Web";
                        continue;
                    }

                    // 4. Fallback: ícone extraído do executável
                    string exePath = ResolveExecutableForIcon(game);
                    if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
                    {
                        string? iconPng = ExtractAndCacheExeIcon(exePath, iconsDir);
                        if (!string.IsNullOrWhiteSpace(iconPng))
                        {
                            game.IconImagePath = iconPng;
                            game.ArtworkSource = "Ícone";
                        }
                    }
                }
                catch
                {
                    // Never fail the library scan because of a single image/icon.
                }
            }
        }

        public static string BuildCoverCacheBaseName(InstalledGame game)
        {
            string key = PlaytimeTrackerService.BuildGameKey(game);
            if (string.IsNullOrWhiteSpace(key))
                key = !string.IsNullOrWhiteSpace(game.Id) ? game.Id : game.Name;

            byte[] hashBytes = SHA1.HashData(Encoding.UTF8.GetBytes(key.ToLowerInvariant()));
            return Convert.ToHexString(hashBytes).ToLowerInvariant();
        }

        public static string? FindCachedWebCover(InstalledGame game, string coversDir)
        {
            if (string.IsNullOrWhiteSpace(coversDir) || !Directory.Exists(coversDir))
                return null;

            string baseName = BuildCoverCacheBaseName(game);
            foreach (string ext in new[] { ".jpg", ".jpeg", ".png", ".webp" })
            {
                string candidate = Path.Combine(coversDir, baseName + ext);
                if (File.Exists(candidate))
                {
                    try
                    {
                        if (new FileInfo(candidate).Length > 1024)
                            return candidate;
                    }
                    catch
                    {
                        // Ignore unreadable file.
                    }
                }
            }

            return null;
        }

        public static string? ResolveCustomCoverOverride(InstalledGame game, AppSettings settings)
        {
            if (settings.CustomCoverOverrides == null || settings.CustomCoverOverrides.Count == 0)
                return null;

            string gameKey = PlaytimeTrackerService.BuildGameKey(game);
            if (!string.IsNullOrWhiteSpace(gameKey) &&
                settings.CustomCoverOverrides.TryGetValue(gameKey, out string? byKey) &&
                !string.IsNullOrWhiteSpace(byKey))
            {
                return byKey;
            }

            if (!string.IsNullOrWhiteSpace(game.Id) &&
                settings.CustomCoverOverrides.TryGetValue(game.Id, out string? byId) &&
                !string.IsNullOrWhiteSpace(byId))
            {
                return byId;
            }

            return null;
        }

        public static string NormalizeTitle(string title)
        {
            if (string.IsNullOrWhiteSpace(title))
                return string.Empty;

            string cleaned = title
                .Replace("™", string.Empty)
                .Replace("®", string.Empty)
                .Replace("©", string.Empty);

            string formD = cleaned.Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder(formD.Length);
            bool lastWasSpace = true;

            foreach (char ch in formD)
            {
                UnicodeCategory cat = CharUnicodeInfo.GetUnicodeCategory(ch);
                if (cat == UnicodeCategory.NonSpacingMark)
                    continue;

                if (char.IsLetterOrDigit(ch))
                {
                    sb.Append(char.ToLowerInvariant(ch));
                    lastWasSpace = false;
                }
                else if (!lastWasSpace)
                {
                    sb.Append(' ');
                    lastWasSpace = true;
                }
            }

            return sb.ToString().Trim();
        }

        private static string ResolveExecutableForIcon(InstalledGame game)
        {
            if (!string.IsNullOrWhiteSpace(game.ExecutablePath) && File.Exists(game.ExecutablePath))
                return game.ExecutablePath;

            if (!string.IsNullOrWhiteSpace(game.LaunchTarget) &&
                game.LaunchTarget.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                File.Exists(game.LaunchTarget))
            {
                return game.LaunchTarget;
            }

            if (!string.IsNullOrWhiteSpace(game.InstallLocation) && Directory.Exists(game.InstallLocation))
                return StoreGameScanner.FindLikelyGameExecutable(game.InstallLocation);

            return string.Empty;
        }

        private static string? FindSteamCachedCover(string steamCacheDir, string appId)
        {
            string appDir = Path.Combine(steamCacheDir, appId);
            if (Directory.Exists(appDir))
            {
                string[] preferred = { "library_600x900.jpg", "library_capsule.jpg", "header.jpg" };
                foreach (string name in preferred)
                {
                    string p = Path.Combine(appDir, name);
                    if (File.Exists(p))
                        return p;
                }

                var candidates = Directory.EnumerateFiles(appDir, "*.*", SearchOption.TopDirectoryOnly)
                    .Where(f =>
                    {
                        string ext = Path.GetExtension(f).ToLowerInvariant();
                        if (ext is not (".jpg" or ".jpeg" or ".png"))
                            return false;
                        string n = Path.GetFileNameWithoutExtension(f).ToLowerInvariant();
                        return !n.Contains("blur") && !n.Contains("hero") && !n.Contains("logo");
                    })
                    .OrderByDescending(f => new FileInfo(f).Length)
                    .ToList();

                if (candidates.Count > 0)
                    return candidates[0];

                string hero = Path.Combine(appDir, "library_hero.jpg");
                if (File.Exists(hero))
                    return hero;
            }

            string[] legacy =
            {
                Path.Combine(steamCacheDir, $"{appId}_library_600x900.jpg"),
                Path.Combine(steamCacheDir, $"{appId}_header.jpg")
            };
            return legacy.FirstOrDefault(File.Exists);
        }

        private static string? ExtractAndCacheExeIcon(string exePath, string iconsDir)
        {
            Directory.CreateDirectory(iconsDir);
            byte[] hashBytes = SHA1.HashData(Encoding.UTF8.GetBytes(exePath.ToLowerInvariant()));
            string hash = Convert.ToHexString(hashBytes);
            string cachePath = Path.Combine(iconsDir, $"{hash}.png");
            if (File.Exists(cachePath))
                return cachePath;

            using var icon = Icon.ExtractAssociatedIcon(exePath);
            if (icon == null)
                return null;

            using var bmp = icon.ToBitmap();
            bmp.Save(cachePath, ImageFormat.Png);
            return cachePath;
        }
    }
}
