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
        public const string ReleasesPageUrl = "https://github.com/CristianHuff/RestPlay/releases";
        public const string RepoPageUrl = "https://github.com/CristianHuff/RestPlay";
        public const string AuthorProfileUrl = "https://github.com/CristianHuff";

        public static bool IsSelfUpdateSupported => !AppPaths.IsRunningInMsixContainer();

        private static readonly HttpClient Client = CreateHttpClient();

        private static HttpClient CreateHttpClient()
        {
            var http = new HttpClient
            {
                Timeout = TimeSpan.FromSeconds(15)
            };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("RestPlay/0.7 (+https://github.com/CristianHuff/RestPlay)");
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            return http;
        }

        public static Version GetCurrentVersion()
        {
            Version? v = Assembly.GetExecutingAssembly().GetName().Version;
            if (v == null)
                return new Version(0, 6, 0);
            return new Version(Math.Max(0, v.Major), Math.Max(0, v.Minor), Math.Max(0, v.Build));
        }

        public static string GetCurrentVersionDisplay()
        {
            Version v = GetCurrentVersion();
            return $"v{v.Major}.{v.Minor}.{v.Build}";
        }

        public static async Task<UpdateCheckResult> CheckForLatestReleaseAsync(CancellationToken ct = default)
        {
            Version current = GetCurrentVersion();
            string currentDisplay = $"v{current.Major}.{current.Minor}.{current.Build}";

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
                using var resp = await Client.GetAsync(LatestReleaseApiUrl, ct).ConfigureAwait(false);
                if (resp.StatusCode == HttpStatusCode.NotFound)
                {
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

                string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                bool isSelfContained = DetectSelfContainedBuild();
                return ParseGitHubReleaseJson(json, current, isSelfContained);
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
            var result = new UpdateCheckResult
            {
                Success = true,
                CurrentVersion = currentDisplay
            };

            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            string tagName = root.TryGetProperty("tag_name", out var tagProp) ? tagProp.GetString() ?? string.Empty : string.Empty;
            result.LatestVersion = tagName;
            result.ReleasePageUrl = root.TryGetProperty("html_url", out var htmlProp) && !string.IsNullOrWhiteSpace(htmlProp.GetString())
                ? htmlProp.GetString()!
                : ReleasesPageUrl;
            result.ReleaseNotes = root.TryGetProperty("body", out var bodyProp) ? bodyProp.GetString() ?? string.Empty : string.Empty;

            if (!TryParseSemVer(tagName, out Version? latestVersion) || latestVersion == null)
            {
                result.IsUpdateAvailable = false;
                result.Message = $"Release encontrada ({tagName}), mas a tag não segue o padrão SemVer.";
                return result;
            }

            Version normalizedCurrent = new Version(
                Math.Max(0, currentVersion.Major),
                Math.Max(0, currentVersion.Minor),
                Math.Max(0, currentVersion.Build));

            result.IsUpdateAvailable = latestVersion > normalizedCurrent;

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
            string zipPath = Path.Combine(updatesDir, string.IsNullOrWhiteSpace(update.AssetName) ? "update.zip" : update.AssetName);
            string stagingDir = Path.Combine(updatesDir, "staging");
            string scriptPath = Path.Combine(updatesDir, "apply-update.ps1");

            try
            {
                Directory.CreateDirectory(updatesDir);
                if (Directory.Exists(stagingDir))
                    Directory.Delete(stagingDir, recursive: true);

                progressCallback?.Invoke($"Baixando {update.AssetName}...");
                using (var resp = await Client.GetAsync(update.DownloadUrl).ConfigureAwait(false))
                {
                    resp.EnsureSuccessStatusCode();
                    byte[] data = await resp.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                    await File.WriteAllBytesAsync(zipPath, data).ConfigureAwait(false);
                }

                progressCallback?.Invoke("Extraindo arquivos da atualização...");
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
                return (false, Loc.Format(
                    "Falha ao baixar/aplicar atualização: {0}",
                    "Failed to download/apply update: {0}",
                    ex.Message));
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
for ($i = 0; $i -lt 40; $i++) {{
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
    Copy-Item -Path $_.FullName -Destination $targetFile -Force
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

        private static bool TryParseSemVer(string raw, out Version? version)
        {
            version = null;
            if (string.IsNullOrWhiteSpace(raw))
                return false;

            string cleaned = raw.Trim().TrimStart('v', 'V');
            int dashIdx = cleaned.IndexOf('-');
            if (dashIdx > 0)
                cleaned = cleaned.Substring(0, dashIdx);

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
