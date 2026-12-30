using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace RestPlay.Services
{
    public sealed class UpdateCheckResult
    {
        public bool Success { get; set; }
        public bool IsUpdateAvailable { get; set; }
        public string CurrentVersion { get; set; } = string.Empty;
        public string LatestVersion { get; set; } = string.Empty;
        public string ReleasePageUrl { get; set; } = UpdateService.ReleasesPageUrl;
        public string DownloadUrl { get; set; } = string.Empty;
        public string AssetName { get; set; } = string.Empty;
        public string ReleaseNotes { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
    }

    public static class UpdateService
    {
        public const string RepoOwner = "CristianHuff";
        public const string RepoName = "RestPlay";
        public const string LatestReleaseApiUrl = "https://api.github.com/repos/CristianHuff/RestPlay/releases/latest";
        public const string ReleasesListApiUrl = "https://api.github.com/repos/CristianHuff/RestPlay/releases?per_page=5";
        public const string ReleasesPageUrl = "https://github.com/CristianHuff/RestPlay/releases";
        public const string RepoPageUrl = "https://github.com/CristianHuff/RestPlay";
        public const string AuthorProfileUrl = "https://github.com/CristianHuff";
        public const string BuyMeACoffeeUrl = "https://buymeacoffee.com/cristianhuff";

        public static bool IsSelfUpdateSupported => !AppPaths.IsRunningInMsixContainer();

        internal static readonly TimeSpan ApiCheckTimeout = TimeSpan.FromSeconds(15);
        internal static readonly TimeSpan DownloadTotalTimeout = TimeSpan.FromMinutes(15);
        internal static readonly TimeSpan DownloadStallTimeout = TimeSpan.FromSeconds(45);

        private static readonly HttpClient Client = CreateHttpClient();

        private static HttpClient CreateHttpClient()
        {
            var http = new HttpClient
            {
                Timeout = Timeout.InfiniteTimeSpan
            };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("RestPlay/0.9 (+https://github.com/CristianHuff/RestPlay)");
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            return http;
        }

        public static Version GetCurrentVersion()
        {
            Version? v = Assembly.GetExecutingAssembly().GetName().Version;
            if (v == null)
                return new Version(0, 9, 0);
            return new Version(Math.Max(0, v.Major), Math.Max(0, v.Minor), Math.Max(0, v.Build));
        }

        public static string GetCurrentVersionDisplay()
        {
            string? infoVer = Assembly.GetExecutingAssembly()
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
                .InformationalVersion;

            if (!string.IsNullOrWhiteSpace(infoVer))
            {
                int plusIdx = infoVer.IndexOf('+');
                string clean = (plusIdx > 0 ? infoVer.Substring(0, plusIdx) : infoVer).Trim();
                if (!string.IsNullOrEmpty(clean))
                    return clean.StartsWith("v", StringComparison.OrdinalIgnoreCase) ? clean : $"v{clean}";
            }

            Version v = GetCurrentVersion();
            return $"v{v.Major}.{v.Minor}.{v.Build}";
        }

        public static async Task<UpdateCheckResult> CheckForLatestReleaseAsync(CancellationToken ct = default)
        {
            string currentDisplay = GetCurrentVersionDisplay();

            if (!IsSelfUpdateSupported)
            {
                return new UpdateCheckResult
                {
                    Success = true,
                    IsUpdateAvailable = false,
                    CurrentVersion = currentDisplay,
                    Message = Loc.Pick(
                        "As atualizações desta versão são gerenciadas pela Microsoft Store.",
                        "Updates for this build are managed by the Microsoft Store.")
                };
            }

            try
            {
                using var apiCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                apiCts.CancelAfter(ApiCheckTimeout);

                using var resp = await Client.GetAsync(LatestReleaseApiUrl, apiCts.Token).ConfigureAwait(false);
                if (resp.StatusCode == HttpStatusCode.NotFound)
                {
                    // Repositório ainda só possui pre-releases (betas): consulta a lista geral.
                    using var listResp = await Client.GetAsync(ReleasesListApiUrl, apiCts.Token).ConfigureAwait(false);
                    if (listResp.IsSuccessStatusCode)
                    {
                        string listJson = await listResp.Content.ReadAsStringAsync(apiCts.Token).ConfigureAwait(false);
                        return ParseGitHubReleaseJson(listJson, currentDisplay, DetectSelfContainedBuild());
                    }

                    return new UpdateCheckResult
                    {
                        Success = true,
                        IsUpdateAvailable = false,
                        CurrentVersion = currentDisplay,
                        Message = Loc.Pick(
                            "Nenhuma release pública publicada no GitHub ainda.",
                            "No public release has been published on GitHub yet.")
                    };
                }

                if (!resp.IsSuccessStatusCode)
                {
                    return new UpdateCheckResult
                    {
                        Success = false,
                        CurrentVersion = currentDisplay,
                        Message = Loc.Format(
                            "Não foi possível consultar o GitHub (HTTP {0}).",
                            "Could not check GitHub (HTTP {0}).",
                            (int)resp.StatusCode)
                    };
                }

                string json = await resp.Content.ReadAsStringAsync(apiCts.Token).ConfigureAwait(false);
                bool isSelfContained = DetectSelfContainedBuild();
                return ParseGitHubReleaseJson(json, currentDisplay, isSelfContained);
            }
            catch (Exception ex)
            {
                return new UpdateCheckResult
                {
                    Success = false,
                    CurrentVersion = currentDisplay,
                    Message = Loc.Format(
                        "Falha ao verificar atualizações: {0}",
                        "Failed to check for updates: {0}",
                        ex.Message)
                };
            }
        }

        internal static UpdateCheckResult ParseGitHubReleaseJson(string json, Version currentVersion, bool isSelfContainedBuild)
        {
            string currentDisplay = $"v{currentVersion.Major}.{currentVersion.Minor}.{currentVersion.Build}";
            return ParseGitHubReleaseJson(json, currentDisplay, isSelfContainedBuild);
        }

        internal static UpdateCheckResult ParseGitHubReleaseJson(string json, string currentDisplay, bool isSelfContainedBuild)
        {
            var result = new UpdateCheckResult
            {
                Success = true,
                CurrentVersion = currentDisplay
            };

            using var doc = JsonDocument.Parse(json);
            JsonElement root = default;
            bool found = false;

            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in doc.RootElement.EnumerateArray())
                {
                    bool isDraft = item.TryGetProperty("draft", out var draftProp) && draftProp.ValueKind == JsonValueKind.True;
                    if (!isDraft)
                    {
                        root = item;
                        found = true;
                        break;
                    }
                }
            }
            else if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                root = doc.RootElement;
                found = true;
            }

            if (!found)
            {
                result.IsUpdateAvailable = false;
                result.Message = Loc.Pick(
                    "Nenhuma release pública publicada no GitHub ainda.",
                    "No public release has been published on GitHub yet.");
                return result;
            }

            string tagName = root.TryGetProperty("tag_name", out var tagProp) ? tagProp.GetString() ?? string.Empty : string.Empty;
            result.LatestVersion = tagName;
            result.ReleasePageUrl = root.TryGetProperty("html_url", out var htmlProp) && !string.IsNullOrWhiteSpace(htmlProp.GetString())
                ? htmlProp.GetString()!
                : ReleasesPageUrl;
            result.ReleaseNotes = root.TryGetProperty("body", out var bodyProp) ? bodyProp.GetString() ?? string.Empty : string.Empty;

            if (!TryParseSemVerWithPreRelease(tagName, out _, out _))
            {
                result.IsUpdateAvailable = false;
                result.Message = Loc.Format(
                    "Release encontrada ({0}), mas a tag não segue o padrão SemVer.",
                    "Release found ({0}), but the tag does not follow SemVer.",
                    tagName);
                return result;
            }

            result.IsUpdateAvailable = CompareSemVerStrings(tagName, currentDisplay) > 0;

            string preferredSuffix = isSelfContainedBuild ? "standalone" : "light";
            string fallbackZipUrl = string.Empty;
            string fallbackZipName = string.Empty;

            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assets.EnumerateArray())
                {
                    string name = asset.TryGetProperty("name", out var nameProp) ? nameProp.GetString() ?? string.Empty : string.Empty;
                    string url = asset.TryGetProperty("browser_download_url", out var urlProp) ? urlProp.GetString() ?? string.Empty : string.Empty;
                    if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(url))
                        continue;
                    if (!name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (string.IsNullOrEmpty(fallbackZipUrl))
                    {
                        fallbackZipUrl = url;
                        fallbackZipName = name;
                    }

                    if (name.Contains(preferredSuffix, StringComparison.OrdinalIgnoreCase))
                    {
                        result.DownloadUrl = url;
                        result.AssetName = name;
                        break;
                    }
                }
            }

            if (string.IsNullOrEmpty(result.DownloadUrl))
            {
                result.DownloadUrl = fallbackZipUrl;
                result.AssetName = fallbackZipName;
            }

            result.Message = result.IsUpdateAvailable
                ? Loc.Format("Nova versão disponível: {0} (atual: {1}).", "New version available: {0} (current: {1}).", tagName, currentDisplay)
                : Loc.Format("Você já está na versão mais recente ({0}).", "You are already on the latest version ({0}).", currentDisplay);

            return result;
        }

        public static async Task<(bool Success, string Message)> DownloadAndLaunchUpdaterAsync(
            UpdateCheckResult update,
            int activePausedSlotsCount,
            Action<string>? progressCallback = null)
        {
            if (activePausedSlotsCount > 0)
            {
                return (false, Loc.Format(
                    "Retome ou encerre os {0} jogo(s) pausado(s) nos slots antes de atualizar.",
                    "Resume or close the {0} paused game(s) in slots before updating.",
                    activePausedSlotsCount));
            }

            if (update == null || !update.IsUpdateAvailable || string.IsNullOrWhiteSpace(update.DownloadUrl))
            {
                return (false, Loc.Pick(
                    "Nenhum pacote .zip de atualização encontrado nesta release.",
                    "No .zip update package found in this release."));
            }

            string targetDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string exePath = Environment.ProcessPath ?? Path.Combine(targetDir, "RestPlay.exe");
            string updatesDir = AppPaths.UpdatesDirectory;
            string assetFileName = string.IsNullOrWhiteSpace(update.AssetName) ? "update.zip" : update.AssetName;
            string zipPath = Path.Combine(updatesDir, assetFileName);
            string stagingDir = Path.Combine(updatesDir, "staging");
            string scriptPath = Path.Combine(updatesDir, "apply-update.ps1");

            try
            {
                Directory.CreateDirectory(updatesDir);
                if (Directory.Exists(stagingDir))
                    Directory.Delete(stagingDir, recursive: true);

                DiagnosticLogger.Info("update", $"Iniciando download de atualização: {assetFileName} ({update.LatestVersion})");
                await DownloadToFileWithProgressAsync(Client, update.DownloadUrl, zipPath, assetFileName, progressCallback).ConfigureAwait(false);
                DiagnosticLogger.Info("update", $"Download da atualização concluído: {assetFileName}");

                progressCallback?.Invoke(Loc.Pick("Extraindo arquivos da atualização...", "Extracting update files..."));
                ZipFile.ExtractToDirectory(zipPath, stagingDir, overwriteFiles: true);

                string psScript = BuildUpdaterPowerShellScript(
                    Environment.ProcessId,
                    stagingDir,
                    targetDir,
                    exePath);
                await File.WriteAllTextAsync(scriptPath, psScript).ConfigureAwait(false);

                Process.Start(new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\"",
                    UseShellExecute = false,
                    CreateNoWindow = true
                });

                progressCallback?.Invoke(Loc.Pick("Reiniciando para concluir a atualização...", "Restarting to finish updating..."));
                return (true, Loc.Pick(
                    "Atualizador iniciado. O RestPlay será reiniciado em instantes.",
                    "Updater started. RestPlay will restart shortly."));
            }
            catch (Exception ex)
            {
                DiagnosticLogger.Warn("update", $"Falha ao baixar/aplicar atualização ({assetFileName}): {ex.Message}");
                return (false, Loc.Format(
                    "Falha ao baixar/aplicar atualização: {0}",
                    "Failed to download/apply update: {0}",
                    ex.Message));
            }
        }

        internal static string FormatDownloadProgress(string assetDisplayName, long bytesRead, long? totalBytes)
        {
            double mbRead = bytesRead / (1024d * 1024d);
            if (totalBytes.HasValue && totalBytes.Value > 0)
            {
                double mbTotal = totalBytes.Value / (1024d * 1024d);
                int pct = (int)Math.Clamp(Math.Round((bytesRead * 100d) / totalBytes.Value), 0, 100);
                return Loc.Format(
                    "Baixando {0} ({1:0.0} MB / {2:0.0} MB — {3}%)...",
                    "Downloading {0} ({1:0.0} MB / {2:0.0} MB — {3}%)...",
                    assetDisplayName,
                    mbRead,
                    mbTotal,
                    pct);
            }

            return Loc.Format(
                "Baixando {0} ({1:0.0} MB)...",
                "Downloading {0} ({1:0.0} MB)...",
                assetDisplayName,
                mbRead);
        }

        internal static async Task DownloadToFileWithProgressAsync(
            HttpClient httpClient,
            string downloadUrl,
            string destinationPath,
            string assetDisplayName,
            Action<string>? progressCallback = null,
            CancellationToken ct = default)
        {
            string? dir = Path.GetDirectoryName(destinationPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            string partPath = destinationPath + ".part";
            if (File.Exists(partPath))
            {
                try { File.Delete(partPath); } catch { }
            }

            using var totalCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            totalCts.CancelAfter(DownloadTotalTimeout);

            try
            {
                progressCallback?.Invoke(Loc.Format("Baixando {0}...", "Downloading {0}...", assetDisplayName));

                using var resp = await httpClient.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, totalCts.Token).ConfigureAwait(false);
                resp.EnsureSuccessStatusCode();

                long? totalBytes = resp.Content.Headers.ContentLength;
                using var netStream = await resp.Content.ReadAsStreamAsync(totalCts.Token).ConfigureAwait(false);

                byte[] buffer = new byte[81920];
                long bytesRead = 0;
                long lastReportTick = 0;

                using (var fileStream = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize: 81920, useAsync: true))
                {
                    while (true)
                    {
                        using var stallCts = CancellationTokenSource.CreateLinkedTokenSource(totalCts.Token);
                        stallCts.CancelAfter(DownloadStallTimeout);

                        int read = await netStream.ReadAsync(buffer.AsMemory(0, buffer.Length), stallCts.Token).ConfigureAwait(false);
                        if (read <= 0)
                            break;

                        await fileStream.WriteAsync(buffer.AsMemory(0, read), totalCts.Token).ConfigureAwait(false);
                        bytesRead += read;

                        long nowTick = Environment.TickCount64;
                        if (nowTick - lastReportTick >= 150)
                        {
                            lastReportTick = nowTick;
                            progressCallback?.Invoke(FormatDownloadProgress(assetDisplayName, bytesRead, totalBytes));
                        }
                    }

                    await fileStream.FlushAsync(totalCts.Token).ConfigureAwait(false);
                }

                progressCallback?.Invoke(FormatDownloadProgress(assetDisplayName, bytesRead, totalBytes ?? bytesRead));
                File.Move(partPath, destinationPath, overwrite: true);
            }
            catch
            {
                try
                {
                    if (File.Exists(partPath))
                        File.Delete(partPath);
                }
                catch
                {
                }
                throw;
            }
        }

        private static string BuildUpdaterPowerShellScript(int pid, string stagingDir, string targetDir, string exePath)
        {
            string sStage = stagingDir.Replace("'", "''");
            string sTarget = targetDir.Replace("'", "''");
            string sExe = exePath.Replace("'", "''");
            return $@"
$ErrorActionPreference = 'SilentlyContinue'
$pidToWait = {pid}
for ($i = 0; $i -lt 80; $i++) {{
    $proc = Get-Process -Id $pidToWait -ErrorAction SilentlyContinue
    if (-not $proc) {{ break }}
    Start-Sleep -Milliseconds 250
}}
Start-Sleep -Milliseconds 400
$source = '{sStage}'
$dest = '{sTarget}'
Get-ChildItem -Path $source -Recurse -File | ForEach-Object {{
    $rel = $_.FullName.Substring($source.Length).TrimStart('\', '/')
    if ($rel -match '^(data)[\\/]') {{ return }}
    $targetFile = Join-Path $dest $rel
    $parent = Split-Path $targetFile -Parent
    if (-not (Test-Path $parent)) {{ New-Item -ItemType Directory -Path $parent -Force | Out-Null }}
    for ($try = 0; $try -lt 3; $try++) {{
        try {{
            Copy-Item -Path $_.FullName -Destination $targetFile -Force -ErrorAction Stop
            break
        }} catch {{
            Start-Sleep -Milliseconds 300
        }}
    }}
}}
if (Test-Path '{sExe}') {{
    Start-Process -FilePath '{sExe}' -ArgumentList '--show-overlay' -WorkingDirectory $dest
}}
";
        }

        private static bool DetectSelfContainedBuild()
        {
            string runtimeDir = System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory();
            return !string.IsNullOrWhiteSpace(runtimeDir) &&
                   runtimeDir.StartsWith(AppContext.BaseDirectory, StringComparison.OrdinalIgnoreCase);
        }

        internal static int CompareSemVerStrings(string leftRaw, string rightRaw)
        {
            if (!TryParseSemVerWithPreRelease(leftRaw, out Version? leftVer, out string leftPre) || leftVer == null)
                return -1;
            if (!TryParseSemVerWithPreRelease(rightRaw, out Version? rightVer, out string rightPre) || rightVer == null)
                return 1;

            int cmp = leftVer.CompareTo(rightVer);
            if (cmp != 0)
                return cmp;

            bool leftStable = string.IsNullOrEmpty(leftPre);
            bool rightStable = string.IsNullOrEmpty(rightPre);
            if (leftStable && rightStable)
                return 0;
            if (leftStable)
                return 1;
            if (rightStable)
                return -1;

            string[] leftIdentifiers = leftPre.Split('.');
            string[] rightIdentifiers = rightPre.Split('.');
            int sharedLength = Math.Min(leftIdentifiers.Length, rightIdentifiers.Length);
            for (int i = 0; i < sharedLength; i++)
            {
                string leftIdentifier = leftIdentifiers[i];
                string rightIdentifier = rightIdentifiers[i];
                bool leftNumeric = IsNumericPreReleaseIdentifier(leftIdentifier);
                bool rightNumeric = IsNumericPreReleaseIdentifier(rightIdentifier);

                if (leftNumeric && rightNumeric)
                {
                    // Comparing digit counts first avoids integer overflow for long SemVer identifiers.
                    cmp = leftIdentifier.Length.CompareTo(rightIdentifier.Length);
                    if (cmp == 0)
                        cmp = string.Compare(leftIdentifier, rightIdentifier, StringComparison.Ordinal);
                }
                else if (leftNumeric != rightNumeric)
                {
                    // SemVer gives numeric identifiers lower precedence than non-numeric identifiers.
                    cmp = leftNumeric ? -1 : 1;
                }
                else
                {
                    cmp = string.Compare(leftIdentifier, rightIdentifier, StringComparison.OrdinalIgnoreCase);
                }

                if (cmp != 0)
                    return cmp;
            }

            return leftIdentifiers.Length.CompareTo(rightIdentifiers.Length);
        }

        private static bool IsNumericPreReleaseIdentifier(string identifier)
        {
            if (string.IsNullOrEmpty(identifier))
                return false;

            foreach (char c in identifier)
            {
                if (c < '0' || c > '9')
                    return false;
            }

            return true;
        }

        private static bool TryParseSemVerWithPreRelease(string raw, out Version? version, out string preRelease)
        {
            version = null;
            preRelease = string.Empty;
            if (string.IsNullOrWhiteSpace(raw))
                return false;

            string cleaned = raw.Trim().TrimStart('v', 'V');
            int plusIdx = cleaned.IndexOf('+');
            if (plusIdx > 0)
                cleaned = cleaned.Substring(0, plusIdx);

            int dashIdx = cleaned.IndexOf('-');
            if (dashIdx > 0)
            {
                preRelease = cleaned.Substring(dashIdx + 1).Trim();
                cleaned = cleaned.Substring(0, dashIdx);
            }

            if (!Version.TryParse(cleaned, out Version? parsed) || parsed == null)
                return false;

            version = new Version(
                Math.Max(0, parsed.Major),
                Math.Max(0, parsed.Minor),
                Math.Max(0, parsed.Build));
            return true;
        }
    }
}
