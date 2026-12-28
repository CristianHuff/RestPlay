using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using PcQuickResume.Interop;
using PcQuickResume.Models;

namespace PcQuickResume.Services
{
    public static class GameArtworkResolver
    {
        private static readonly string IconCacheDir =
            Path.Combine(AppSettings.GetDefaultDataDirectory(), "icon-cache");

        public static void PopulateArtwork(List<InstalledGame> games, AppSettings settings, string? steamPath)
        {
            var ludotecaIndex = LoadLudotecaIndex(settings.LudotecaPath);
            string steamCacheDir = !string.IsNullOrWhiteSpace(steamPath)
                ? Path.Combine(steamPath, "appcache", "librarycache")
                : string.Empty;

            foreach (var game in games)
            {
                try
                {
                    // 1. Ludoteca (melhor fonte: capas verticais curadas pelo usuário)
                    string? ludotecaCover = ludotecaIndex?.FindCover(game);
                    if (!string.IsNullOrWhiteSpace(ludotecaCover) && File.Exists(ludotecaCover))
                    {
                        game.CoverImagePath = ludotecaCover;
                        game.ArtworkSource = "Ludoteca";
                        continue;
                    }

                    // 2. Cache local da loja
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

                    // 3. Fallback: ícone do executável
                    string exePath = game.ExecutablePath;
                    if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
                    {
                        if (!string.IsNullOrWhiteSpace(game.LaunchTarget) &&
                            game.LaunchTarget.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                            File.Exists(game.LaunchTarget))
                        {
                            exePath = game.LaunchTarget;
                        }
                        else if (!string.IsNullOrWhiteSpace(game.InstallLocation) && Directory.Exists(game.InstallLocation))
                        {
                            exePath = StoreGameScanner.FindLikelyGameExecutable(game.InstallLocation);
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
                    {
                        string? iconPng = ExtractAndCacheExeIcon(exePath);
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

        internal static string NormalizeTitle(string title)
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

        private static string NormalizeStoreKey(string store)
        {
            if (string.IsNullOrWhiteSpace(store))
                return string.Empty;

            string lower = store.Trim().ToLowerInvariant();
            if (lower.Contains("steam")) return "steam";
            if (lower.Contains("epic")) return "epic";
            if (lower.Contains("gog")) return "gog";
            if (lower.Contains("xbox")) return "xbox";
            if (lower.Contains("ubisoft") || lower.Contains("uplay")) return "ubisoft";
            if (lower.Contains("ea") || lower.Contains("origin")) return "ea";
            if (lower.Contains("battle") || lower.Contains("blizzard")) return "battle.net";
            if (lower.Contains("amazon")) return "amazon";
            return lower;
        }

        private sealed class LudotecaIndex
        {
            private readonly Dictionary<string, string> _byStoreAndProduct = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            private readonly Dictionary<string, string> _byNormalizedTitle = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            public void Add(string fullCoverPath, string title, string dbNormalizedTitle, string store, string productId)
            {
                string storeKey = NormalizeStoreKey(store);
                if (!string.IsNullOrWhiteSpace(storeKey) && !string.IsNullOrWhiteSpace(productId))
                {
                    string key = $"{storeKey}:{productId.Trim()}";
                    _byStoreAndProduct.TryAdd(key, fullCoverPath);
                }

                string normDb = NormalizeTitle(dbNormalizedTitle);
                if (!string.IsNullOrWhiteSpace(normDb))
                    _byNormalizedTitle.TryAdd(normDb, fullCoverPath);

                string normTitle = NormalizeTitle(title);
                if (!string.IsNullOrWhiteSpace(normTitle))
                    _byNormalizedTitle.TryAdd(normTitle, fullCoverPath);
            }

            public string? FindCover(InstalledGame game)
            {
                string storeKey = NormalizeStoreKey(game.Store);
                if (!string.IsNullOrWhiteSpace(storeKey) && !string.IsNullOrWhiteSpace(game.ProductId))
                {
                    if (_byStoreAndProduct.TryGetValue($"{storeKey}:{game.ProductId.Trim()}", out string? byId))
                        return byId;
                }

                string normName = NormalizeTitle(game.Name);
                if (!string.IsNullOrWhiteSpace(normName) && _byNormalizedTitle.TryGetValue(normName, out string? byName))
                    return byName;

                return null;
            }
        }

        private static LudotecaIndex? LoadLudotecaIndex(string configuredPath)
        {
            string? ludotecaRoot = ResolveLudotecaRoot(configuredPath);
            if (ludotecaRoot == null)
                return null;

            string dbPath = Path.Combine(ludotecaRoot, "data", "ludoteca.db");
            string coversDir = Path.Combine(ludotecaRoot, "data", "covers");
            if (!File.Exists(dbPath) || !Directory.Exists(coversDir))
                return null;

            try
            {
                var index = new LudotecaIndex();
                const string sql = @"
SELECT g.title, g.normalized_title, g.cover_file, COALESCE(o.store, ''), COALESCE(o.product_id, '')
FROM games g
LEFT JOIN ownerships o ON o.game_id = g.id
WHERE g.cover_file <> ''";

                WinSqlite.QueryRows(dbPath, sql, row =>
                {
                    string title = row.GetString(0);
                    string normalized = row.GetString(1);
                    string coverFile = row.GetString(2);
                    string store = row.GetString(3);
                    string productId = row.GetString(4);

                    if (!string.IsNullOrWhiteSpace(coverFile))
                    {
                        string fullPath = Path.Combine(coversDir, coverFile);
                        if (File.Exists(fullPath))
                        {
                            index.Add(fullPath, title, normalized, store, productId);
                        }
                    }
                    return 0;
                });

                return index;
            }
            catch
            {
                return null;
            }
        }

        private static string? ResolveLudotecaRoot(string configuredPath)
        {
            if (!string.IsNullOrWhiteSpace(configuredPath) &&
                File.Exists(Path.Combine(configuredPath, "data", "ludoteca.db")))
            {
                return configuredPath;
            }

            // Fallback relativo a partir do diretório do executável.
            string probe = AppContext.BaseDirectory;
            for (int i = 0; i < 6; i++)
            {
                string candidate = Path.Combine(probe, "ludoteca");
                if (File.Exists(Path.Combine(candidate, "data", "ludoteca.db")))
                    return candidate;

                var parent = Directory.GetParent(probe);
                if (parent == null)
                    break;
                probe = parent.FullName;
            }

            return null;
        }

        private static string? FindSteamCachedCover(string steamCacheDir, string appId)
        {
            // Novo formato em subpasta: appcache/librarycache/<appid>/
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

            // Formato antigo na raiz de librarycache/
            string[] legacy =
            {
                Path.Combine(steamCacheDir, $"{appId}_library_600x900.jpg"),
                Path.Combine(steamCacheDir, $"{appId}_header.jpg")
            };
            return legacy.FirstOrDefault(File.Exists);
        }

        private static string? ExtractAndCacheExeIcon(string exePath)
        {
            Directory.CreateDirectory(IconCacheDir);
            byte[] hashBytes = SHA1.HashData(Encoding.UTF8.GetBytes(exePath.ToLowerInvariant()));
            string hash = Convert.ToHexString(hashBytes);
            string cachePath = Path.Combine(IconCacheDir, $"{hash}.png");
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
