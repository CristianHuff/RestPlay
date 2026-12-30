using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using RestPlay.Models;

namespace RestPlay.Services
{
    public sealed record ParsedSentryDsn(
        string PublicKey,
        string Host,
        string ProjectId,
        string PathPrefix,
        string EnvelopeEndpoint);

    public sealed record SentrySendResult(bool Sent, string Message);

    public static class SentryReporter
    {
        // Public client DSN for the official RestPlay Sentry project (ingestion-only key).
        public const string BuiltInSentryDsn = "https://519ca8c0b28791c5d06e4594cbcc779d@o4512686474199040.ingest.us.sentry.io/4512686558609408";

        private static readonly HttpClient Http = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(8)
        };

        public static string ResolveDsn(AppSettings? settings)
        {
            if (!string.IsNullOrWhiteSpace(settings?.SentryDsn))
                return settings.SentryDsn.Trim();

            string? envDsn = Environment.GetEnvironmentVariable("RESTPLAY_SENTRY_DSN");
            if (!string.IsNullOrWhiteSpace(envDsn))
                return envDsn.Trim();

            return BuiltInSentryDsn.Trim();
        }

        public static bool TryParseDsn(string? dsn, out ParsedSentryDsn? parsed)
        {
            parsed = null;
            if (string.IsNullOrWhiteSpace(dsn))
                return false;

            if (!Uri.TryCreate(dsn.Trim(), UriKind.Absolute, out Uri? uri))
                return false;

            if (uri.Scheme is not ("https" or "http"))
                return false;

            string publicKey = uri.UserInfo;
            if (publicKey.Contains(':'))
                publicKey = publicKey.Split(':')[0];

            if (string.IsNullOrWhiteSpace(publicKey) || string.IsNullOrWhiteSpace(uri.Host))
                return false;

            string[] segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length == 0)
                return false;

            string projectId = segments[^1];
            if (string.IsNullOrWhiteSpace(projectId))
                return false;

            string pathPrefix = segments.Length > 1
                ? "/" + string.Join("/", segments, 0, segments.Length - 1)
                : string.Empty;

            string portPart = uri.IsDefaultPort ? string.Empty : $":{uri.Port}";
            string endpoint = $"{uri.Scheme}://{uri.Host}{portPart}{pathPrefix}/api/{projectId}/envelope/";

            parsed = new ParsedSentryDsn(publicKey, uri.Host, projectId, pathPrefix, endpoint);
            return true;
        }

        public static string GetAnonymousDeviceId()
        {
            string raw = "RestPlay:" + (Environment.MachineName ?? "pc").ToUpperInvariant();
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
            return Convert.ToHexString(hash).Substring(0, 8).ToLowerInvariant();
        }

        public static byte[] BuildSentryEnvelopeBytes(
            ParsedSentryDsn dsn,
            string message,
            string level,
            Exception? exception,
            string? attachmentText,
            string? extraNote,
            string? controllersJson,
            out string eventId)
        {
            eventId = Guid.NewGuid().ToString("N");
            string safeMessage = DiagnosticLogger.Sanitize(message ?? "RestPlay diagnostic event");

            var envelopeHeader = new
            {
                event_id = eventId,
                sent_at = DateTime.UtcNow.ToString("O"),
                dsn = $"https://{dsn.PublicKey}@{dsn.Host}{dsn.PathPrefix}/{dsn.ProjectId}"
            };

            object? exceptionObj = null;
            if (exception != null)
            {
                var chain = new List<Exception>();
                Exception? current = exception;
                while (current != null)
                {
                    chain.Add(current);
                    current = current.InnerException;
                }
                chain.Reverse(); // Sentry expects inner-most first, outer-most last.

                var values = chain.Select(ex => new
                {
                    type = ex.GetType().FullName ?? ex.GetType().Name,
                    value = DiagnosticLogger.Sanitize(ex.Message),
                    stacktrace = BuildSentryStackTrace(ex)
                }).ToArray();

                exceptionObj = new { values };
            }

            var tags = new Dictionary<string, string>
            {
                ["app"] = "RestPlay",
                ["device_id"] = GetAnonymousDeviceId(),
                ["os"] = Environment.OSVersion.Platform.ToString(),
                ["is_msix"] = AppPaths.IsRunningInMsixContainer().ToString()
            };

            if (!string.IsNullOrWhiteSpace(controllersJson))
            {
                try
                {
                    using var doc = JsonDocument.Parse(controllersJson);
                    if (doc.RootElement.TryGetProperty("ActiveLabel", out var labelProp))
                    {
                        string? activeLabel = labelProp.GetString();
                        if (!string.IsNullOrWhiteSpace(activeLabel))
                            tags["controller"] = DiagnosticLogger.Sanitize(activeLabel);
                    }
                }
                catch
                {
                    // Ignore malformed controller dump.
                }
            }

            var extra = new Dictionary<string, string>
            {
                ["os_version"] = Environment.OSVersion.VersionString,
                ["note"] = DiagnosticLogger.Sanitize(extraNote ?? string.Empty),
                ["controllers"] = DiagnosticLogger.Sanitize(controllersJson ?? string.Empty),
                ["stack_trace"] = exception != null ? DiagnosticLogger.Sanitize(exception.ToString()) : string.Empty
            };

            var breadcrumbs = DiagnosticLogger.GetRecentBreadcrumbs()
                .Select(b => new { message = b, level = "info" })
                .ToArray();

            var eventPayload = new Dictionary<string, object?>
            {
                ["event_id"] = eventId,
                ["timestamp"] = DateTime.UtcNow.ToString("O"),
                ["platform"] = "csharp",
                ["level"] = string.IsNullOrWhiteSpace(level) ? "error" : level.ToLowerInvariant(),
                ["release"] = $"restplay@{DiagnosticLogger.GetAppVersion()}",
                ["environment"] = DiagnosticLogger.GetAppVersion().Contains("beta", StringComparison.OrdinalIgnoreCase) ? "beta" : "production",
                ["sdk"] = new { name = "sentry.dotnet.restplay", version = DiagnosticLogger.GetAppVersion() },
                ["message"] = safeMessage,
                ["tags"] = tags,
                ["extra"] = extra,
                ["breadcrumbs"] = new { values = breadcrumbs }
            };
            if (exceptionObj != null)
                eventPayload["exception"] = exceptionObj;

            byte[] eventBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(eventPayload));
            byte[] headerBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(envelopeHeader));
            byte[] itemHeaderBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
            {
                type = "event",
                length = eventBytes.Length
            }));

            var sb = new StringBuilder();
            sb.Append(Encoding.UTF8.GetString(headerBytes)).Append('\n');
            sb.Append(Encoding.UTF8.GetString(itemHeaderBytes)).Append('\n');
            sb.Append(Encoding.UTF8.GetString(eventBytes)).Append('\n');

            if (!string.IsNullOrWhiteSpace(attachmentText))
            {
                string safeAttachment = DiagnosticLogger.Sanitize(attachmentText);
                byte[] attachBytes = Encoding.UTF8.GetBytes(safeAttachment);
                string attachHeader = JsonSerializer.Serialize(new
                {
                    type = "attachment",
                    length = attachBytes.Length,
                    filename = "restplay-diagnostic.log",
                    content_type = "text/plain; charset=utf-8"
                });
                sb.Append(attachHeader).Append('\n');
                sb.Append(safeAttachment).Append('\n');
            }

            return Encoding.UTF8.GetBytes(sb.ToString());
        }

        public static async Task<SentrySendResult> CaptureAndSendAsync(
            AppSettings? settings,
            string message,
            string level = "error",
            Exception? exception = null,
            string? extraNote = null,
            string? controllersJson = null,
            bool bypassEnabledCheck = false)
        {
            if (!bypassEnabledCheck && settings != null && !settings.SendCrashReports)
                return new SentrySendResult(false, "Crash reporting is disabled in settings.");

            string dsnText = ResolveDsn(settings);
            if (!TryParseDsn(dsnText, out var parsed) || parsed == null)
                return new SentrySendResult(false, "No valid Sentry DSN configured.");

            try
            {
                string tail = DiagnosticLogger.GetRecentLogTail(24000);
                byte[] body = BuildSentryEnvelopeBytes(
                    parsed,
                    message,
                    level,
                    exception,
                    tail,
                    extraNote,
                    controllersJson,
                    out string eventId);

                using var req = new HttpRequestMessage(HttpMethod.Post, parsed.EnvelopeEndpoint);
                req.Headers.Add("X-Sentry-Auth", $"Sentry sentry_version=7, sentry_client=restplay/{DiagnosticLogger.GetAppVersion()}, sentry_key={parsed.PublicKey}");
                req.Content = new ByteArrayContent(body);
                req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/x-sentry-envelope");

                using var resp = await Http.SendAsync(req).ConfigureAwait(false);
                if (resp.IsSuccessStatusCode)
                {
                    DiagnosticLogger.Info("Sentry", $"Event sent: {eventId} (HTTP {(int)resp.StatusCode})");
                    return new SentrySendResult(true, eventId);
                }

                DiagnosticLogger.Warn("Sentry", $"Failed to send event: HTTP {(int)resp.StatusCode}");
                return new SentrySendResult(false, $"HTTP {(int)resp.StatusCode}");
            }
            catch (Exception ex)
            {
                DiagnosticLogger.Warn("Sentry", $"Send exception: {ex.Message}");
                return new SentrySendResult(false, ex.Message);
            }
        }

        private static object? BuildSentryStackTrace(Exception ex)
        {
            var st = new StackTrace(ex, fNeedFileInfo: true);
            var rawFrames = st.GetFrames();
            if (rawFrames == null || rawFrames.Length == 0)
                return null;

            var frames = new List<Dictionary<string, object?>>(rawFrames.Length);
            for (int i = rawFrames.Length - 1; i >= 0; i--)
            {
                var frame = rawFrames[i];
                var method = frame.GetMethod();
                string module = method?.DeclaringType?.FullName ?? string.Empty;
                string function = method?.Name ?? "unknown";
                string? fileName = frame.GetFileName();
                int lineNo = frame.GetFileLineNumber();

                var dict = new Dictionary<string, object?>
                {
                    ["function"] = function,
                    ["module"] = module,
                    ["in_app"] = module.StartsWith("RestPlay", StringComparison.Ordinal)
                };

                if (!string.IsNullOrWhiteSpace(fileName))
                    dict["filename"] = DiagnosticLogger.Sanitize(fileName);
                if (lineNo > 0)
                    dict["lineno"] = lineNo;

                frames.Add(dict);
            }

            return new { frames };
        }
    }
}
