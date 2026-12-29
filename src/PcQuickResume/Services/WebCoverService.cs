using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using PcQuickResume.Models;

namespace PcQuickResume.Services
{
    public static class WebCoverService
    {
        private static readonly HttpClient Client = CreateHttpClient();
        private static readonly SemaphoreSlim ConcurrencyGate = new SemaphoreSlim(3, 3);
        private static readonly TimeSpan MissExpiration = TimeSpan.FromDays(7);

        private static HttpClient CreateHttpClient()
        {
            var http = new HttpClient
            {
                Timeout = TimeSpan.FromSeconds(8)
            };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("PcQuickResume/0.6 (+https://github.com/CristianHuff/pc-quick-resume)");
            return http;
        }

        public static string CleanSearchTitle(string rawTitle)
        {
            if (string.IsNullOrWhiteSpace(rawTitle))
                return string.Empty;

            string cleaned = rawTitle
                .Replace("™", string.Empty)
                .Replace("®", string.Empty)
                .Replace("©", string.Empty)
                .Replace('_', ' ');

            // Remove tags técnicas comuns em executáveis/pastas portáteis.
            cleaned = Regex.Replace(cleaned, @"\((?:64-bit|32-bit|x64|x86|win|windows|amd64|portable)[^)]*\)", " ", RegexOptions.IgnoreCase);
            cleaned = Regex.Replace(cleaned, @"\b(?:win64|win32|amd64|x86_64|x64|x86|win|portable|repack|goty\s*iso)\b", " ", RegexOptions.IgnoreCase);
            // Remove versões numéricas isoladas no final (ex.: "reblue 1.3.1").
            cleaned = Regex.Replace(cleaned, @"\s+v?\d+(?:\.\d+){1,3}\s*$", string.Empty, RegexOptions.IgnoreCase);
            cleaned = Regex.Replace(cleaned, @"\s+", " ").Trim(' ', '-', ':');

            return cleaned;
        }

        public static async Task FetchMissingCoversAsync(
            IEnumerable<InstalledGame> games,
            AppSettings settings,
            Action<InstalledGame> onCoverDownloaded,
            CancellationToken ct = default)
        {
            if (!settings.FetchCoversFromWeb)
                return;

            var candidates = games
                .Where(g =>
                    !g.IsUtility &&
                    !string.Equals(g.Store, "Emuladores", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(g.ArtworkSource, "Personalizada", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(g.ArtworkSource, "Loja", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(g.ArtworkSource, "Web", StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (candidates.Count == 0)
                return;

            var tasks = candidates.Select(async game =>
            {
                await ConcurrencyGate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    if (ct.IsCancellationRequested)
                        return;

                    string? path = await FetchAndCacheCoverAsync(game, settings, forceRefresh: false, ct).ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(path))
                    {
                        game.CoverImagePath = path;
                        game.ArtworkSource = "Web";
                        onCoverDownloaded(game);
                    }
                }
                catch
                {
                    // Never disrupt the app on transient network errors.
                }
                finally
                {
                    ConcurrencyGate.Release();
                }
            });

            await Task.WhenAll(tasks).ConfigureAwait(false);
        }

        public static async Task<string?> FetchAndCacheCoverAsync(
            InstalledGame game,
            AppSettings settings,
            bool forceRefresh = false,
            CancellationToken ct = default)
        {
            string coversDir = AppPaths.CoversDirectory;
            Directory.CreateDirectory(coversDir);

            string baseName = GameArtworkResolver.BuildCoverCacheBaseName(game);
            string missPath = Path.Combine(coversDir, baseName + ".miss");

            if (!forceRefresh)
            {
                string? existing = GameArtworkResolver.FindCachedWebCover(game, coversDir);
                if (!string.IsNullOrWhiteSpace(existing))
                    return existing;

                if (File.Exists(missPath))
                {
                    DateTime lastWrite = File.GetLastWriteTimeUtc(missPath);
                    if (DateTime.UtcNow - lastWrite < MissExpiration)
                        return null;
                }
            }

            string searchTitle = CleanSearchTitle(game.Name);
            if (string.IsNullOrWhiteSpace(searchTitle))
                return null;

            string? savedPath = null;

            // 1. Se for jogo Steam com AppID conhecido, baixa direto da CDN oficial.
            if (string.Equals(game.Store, "Steam", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(game.ProductId) &&
                game.ProductId.All(char.IsDigit))
            {
                savedPath = await TryDownloadSteamCoverByAppIdAsync(game.ProductId, baseName, coversDir, ct).ConfigureAwait(false);
            }

            // 2. SteamGridDB (opcional, quando o usuário informa uma API Key nas opções)
            if (savedPath == null && !string.IsNullOrWhiteSpace(settings.SteamGridDbApiKey))
            {
                savedPath = await TryDownloadSteamGridDbCoverAsync(searchTitle, settings.SteamGridDbApiKey.Trim(), baseName, coversDir, ct).ConfigureAwait(false);
            }

            // 3. Busca pública sem chave na Steam Store API
            if (savedPath == null)
            {
                string? appId = await SearchSteamAppIdAsync(searchTitle, ct).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(appId))
                {
                    savedPath = await TryDownloadSteamCoverByAppIdAsync(appId, baseName, coversDir, ct).ConfigureAwait(false);
                }
            }

            // 4. Fallback público sem chave no catálogo da GOG (ótimo para clássicos fora da Steam)
            if (savedPath == null)
            {
                string? gogUrl = await SearchGogImageUrlAsync(searchTitle, ct).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(gogUrl))
                {
                    savedPath = await TryDownloadImageToCacheAsync(gogUrl, baseName, coversDir, ct).ConfigureAwait(false);
                }
            }

            if (savedPath != null)
            {
                try
                {
                    if (File.Exists(missPath))
                        File.Delete(missPath);
                }
                catch
                {
                }
                return savedPath;
            }

            if (!forceRefresh)
            {
                try
                {
                    File.WriteAllText(missPath, DateTime.UtcNow.ToString("O"));
                }
                catch
                {
                }
            }

            return null;
        }

        private static async Task<string?> SearchSteamAppIdAsync(string cleanTitle, CancellationToken ct)
        {
            string url = $"https://store.steampowered.com/api/storesearch/?term={Uri.EscapeDataString(cleanTitle)}&l=brazilian&cc=BR";
            string json = await Client.GetStringAsync(url, ct).ConfigureAwait(false);
            return ParseSteamStoreSearchBestAppId(json, cleanTitle);
        }

        internal static string? ParseSteamStoreSearchBestAppId(string json, string targetTitle)
        {
            if (string.IsNullOrWhiteSpace(json) || string.IsNullOrWhiteSpace(targetTitle))
                return null;

            try
            {
                using var doc = JsonDocument.Parse(json);
                if (!doc.RootElement.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
                    return null;

                string normTarget = GameArtworkResolver.NormalizeTitle(targetTitle);
                int bestScore = 0;
                string? bestAppId = null;

                foreach (var item in items.EnumerateArray())
                {
                    if (!item.TryGetProperty("id", out var idProp) || !item.TryGetProperty("name", out var nameProp))
                        continue;

                    string name = nameProp.GetString() ?? string.Empty;
                    string appId = idProp.ValueKind == JsonValueKind.Number
                        ? idProp.GetInt64().ToString()
                        : idProp.GetString() ?? string.Empty;

                    int score = ScoreTitleMatch(normTarget, GameArtworkResolver.NormalizeTitle(name));
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestAppId = appId;
                    }
                }

                return bestScore >= 60 ? bestAppId : null;
            }
            catch
            {
                return null;
            }
        }

        private static async Task<string?> TryDownloadSteamCoverByAppIdAsync(string appId, string baseName, string coversDir, CancellationToken ct)
        {
            string[] urls =
            {
                $"https://shared.fastly.steamstatic.com/store_item_assets/steam/apps/{appId}/library_600x900.jpg",
                $"https://cdn.cloudflare.steamstatic.com/steam/apps/{appId}/library_600x900.jpg",
                $"https://shared.fastly.steamstatic.com/store_item_assets/steam/apps/{appId}/header.jpg"
            };

            foreach (string url in urls)
            {
                string? saved = await TryDownloadImageToCacheAsync(url, baseName, coversDir, ct).ConfigureAwait(false);
                if (saved != null)
                    return saved;
            }

            return null;
        }

        private static async Task<string?> SearchGogImageUrlAsync(string cleanTitle, CancellationToken ct)
        {
            string url = $"https://embed.gog.com/games/ajax/filtered?mediaType=game&search={Uri.EscapeDataString(cleanTitle)}";
            string json = await Client.GetStringAsync(url, ct).ConfigureAwait(false);
            return ParseGogCatalogBestImageUrl(json, cleanTitle);
        }

        internal static string? ParseGogCatalogBestImageUrl(string json, string targetTitle)
        {
            if (string.IsNullOrWhiteSpace(json) || string.IsNullOrWhiteSpace(targetTitle))
                return null;

            try
            {
                using var doc = JsonDocument.Parse(json);
                if (!doc.RootElement.TryGetProperty("products", out var products) || products.ValueKind != JsonValueKind.Array)
                    return null;

                string normTarget = GameArtworkResolver.NormalizeTitle(targetTitle);
                int bestScore = 0;
                string? bestImage = null;

                foreach (var product in products.EnumerateArray())
                {
                    if (!product.TryGetProperty("title", out var titleProp) || !product.TryGetProperty("image", out var imgProp))
                        continue;

                    string title = titleProp.GetString() ?? string.Empty;
                    string image = imgProp.GetString() ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(image))
                        continue;

                    int score = ScoreTitleMatch(normTarget, GameArtworkResolver.NormalizeTitle(title));
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestImage = image;
                    }
                }

                if (bestScore < 60 || string.IsNullOrWhiteSpace(bestImage))
                    return null;

                string normalizedUrl = bestImage.StartsWith("//") ? "https:" + bestImage : bestImage;
                if (!normalizedUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                    normalizedUrl = "https://" + normalizedUrl.TrimStart('/');
                if (!normalizedUrl.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) &&
                    !normalizedUrl.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                {
                    normalizedUrl += "_product_tile_256.jpg";
                }
                return normalizedUrl;
            }
            catch
            {
                return null;
            }
        }

        private static async Task<string?> TryDownloadSteamGridDbCoverAsync(
            string cleanTitle,
            string apiKey,
            string baseName,
            string coversDir,
            CancellationToken ct)
        {
            try
            {
                using var searchReq = new HttpRequestMessage(
                    HttpMethod.Get,
                    $"https://www.steamgriddb.com/api/v2/search/autocomplete/{Uri.EscapeDataString(cleanTitle)}");
                searchReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

                using var searchResp = await Client.SendAsync(searchReq, ct).ConfigureAwait(false);
                if (!searchResp.IsSuccessStatusCode)
                    return null;

                string searchJson = await searchResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                string? gameId = ParseSteamGridDbAutocompleteBestId(searchJson, cleanTitle);
                if (string.IsNullOrWhiteSpace(gameId))
                    return null;

                using var gridReq = new HttpRequestMessage(
                    HttpMethod.Get,
                    $"https://www.steamgriddb.com/api/v2/grids/game/{gameId}?dimensions=600x900&types=static");
                gridReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

                using var gridResp = await Client.SendAsync(gridReq, ct).ConfigureAwait(false);
                if (!gridResp.IsSuccessStatusCode)
                    return null;

                string gridJson = await gridResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                string? gridUrl = ParseSteamGridDbGridUrl(gridJson);
                if (string.IsNullOrWhiteSpace(gridUrl))
                    return null;

                return await TryDownloadImageToCacheAsync(gridUrl, baseName, coversDir, ct).ConfigureAwait(false);
            }
            catch
            {
                return null;
            }
        }

        internal static string? ParseSteamGridDbAutocompleteBestId(string json, string targetTitle)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
                    return null;

                string normTarget = GameArtworkResolver.NormalizeTitle(targetTitle);
                int bestScore = 0;
                string? bestId = null;

                foreach (var item in data.EnumerateArray())
                {
                    if (!item.TryGetProperty("id", out var idProp) || !item.TryGetProperty("name", out var nameProp))
                        continue;

                    int score = ScoreTitleMatch(normTarget, GameArtworkResolver.NormalizeTitle(nameProp.GetString() ?? string.Empty));
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestId = idProp.GetInt64().ToString();
                    }
                }

                return bestScore >= 60 ? bestId : null;
            }
            catch
            {
                return null;
            }
        }

        internal static string? ParseSteamGridDbGridUrl(string json)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
                    return null;

                foreach (var item in data.EnumerateArray())
                {
                    if (item.TryGetProperty("url", out var urlProp) && urlProp.ValueKind == JsonValueKind.String)
                        return urlProp.GetString();
                }

                return null;
            }
            catch
            {
                return null;
            }
        }

        private static async Task<string?> TryDownloadImageToCacheAsync(string url, string baseName, string coversDir, CancellationToken ct)
        {
            try
            {
                using var response = await Client.GetAsync(url, ct).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                    return null;

                byte[] bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
                string? ext = DetectImageExtension(bytes);
                if (ext == null || bytes.Length < 1500)
                    return null;

                string finalPath = Path.Combine(coversDir, baseName + ext);
                string tempPath = finalPath + ".tmp";
                await File.WriteAllBytesAsync(tempPath, bytes, ct).ConfigureAwait(false);
                File.Move(tempPath, finalPath, overwrite: true);
                return finalPath;
            }
            catch
            {
                return null;
            }
        }

        internal static string? DetectImageExtension(byte[] bytes)
        {
            if (bytes == null || bytes.Length < 12)
                return null;

            // JPEG: FF D8 FF
            if (bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
                return ".jpg";

            // PNG: 89 50 4E 47
            if (bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47)
                return ".png";

            // WEBP: RIFF....WEBP
            if (bytes[0] == 'R' && bytes[1] == 'I' && bytes[2] == 'F' && bytes[3] == 'F' &&
                bytes[8] == 'W' && bytes[9] == 'E' && bytes[10] == 'B' && bytes[11] == 'P')
            {
                return ".webp";
            }

            return null;
        }

        internal static int ScoreTitleMatch(string normalizedTarget, string normalizedCandidate)
        {
            if (string.IsNullOrWhiteSpace(normalizedTarget) || string.IsNullOrWhiteSpace(normalizedCandidate))
                return 0;

            if (string.Equals(normalizedTarget, normalizedCandidate, StringComparison.OrdinalIgnoreCase))
                return 100;

            if (normalizedCandidate.StartsWith(normalizedTarget + " ", StringComparison.OrdinalIgnoreCase) ||
                normalizedTarget.StartsWith(normalizedCandidate + " ", StringComparison.OrdinalIgnoreCase))
            {
                return 80;
            }

            var targetTokens = normalizedTarget.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Where(t => t.Length >= 2)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var candidateTokens = normalizedCandidate.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Where(t => t.Length >= 2)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            if (targetTokens.Count == 0 || candidateTokens.Count == 0)
                return 0;

            int overlap = targetTokens.Intersect(candidateTokens, StringComparer.OrdinalIgnoreCase).Count();
            double coverage = (double)overlap / Math.Max(targetTokens.Count, candidateTokens.Count);
            if (coverage >= 0.75)
                return 75;
            if (coverage >= 0.5)
                return 60;

            return 0;
        }
    }
}
