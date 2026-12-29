using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Win32;
using RestPlay.Models;

namespace RestPlay.Services
{
    public static class SteamClientController
    {
        public static bool WasClosedByQuickResume { get; private set; }

        public static bool IsUtilityPath(string executablePath, IEnumerable<InstalledGame> knownGames)
        {
            if (string.IsNullOrWhiteSpace(executablePath))
                return false;

            string normalizedExe = executablePath.TrimEnd('\\');
            foreach (var game in knownGames)
            {
                if (!game.IsUtility || string.IsNullOrWhiteSpace(game.InstallLocation))
                    continue;

                string utilDir = game.InstallLocation.TrimEnd('\\') + "\\";
                if (normalizedExe.StartsWith(utilDir, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        public static bool HasOtherActiveSteamGame(
            IReadOnlyList<SuspendedSlot> pausedSlots,
            IEnumerable<InstalledGame> knownGames)
        {
            var pausedPids = new HashSet<int>(pausedSlots.Select(s => s.ProcessId));
            var gamesList = knownGames.ToList();

            foreach (var proc in Process.GetProcesses())
            {
                try
                {
                    if (pausedPids.Contains(proc.Id))
                        continue;

                    string path = proc.MainModule?.FileName ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(path))
                        continue;

                    if (!path.Contains(@"\steamapps\common\", StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (IsUtilityPath(path, gamesList))
                        continue;

                    return true;
                }
                catch
                {
                    // Skip inaccessible/system processes.
                }
                finally
                {
                    proc.Dispose();
                }
            }

            return false;
        }

        public static bool CloseSteamForPausedSlot(
            IReadOnlyList<SuspendedSlot> pausedSlots,
            IEnumerable<InstalledGame> knownGames,
            out string statusMsg)
        {
            var steamProcs = Process.GetProcessesByName("steam");
            if (steamProcs.Length == 0)
            {
                statusMsg = Loc.Pick("Steam já está fechada.", "Steam is already closed.");
                return false;
            }

            if (HasOtherActiveSteamGame(pausedSlots, knownGames))
            {
                foreach (var p in steamProcs) p.Dispose();
                statusMsg = Loc.Pick("Steam mantida aberta (há outro jogo Steam em execução).", "Steam kept open (another Steam game is running).");
                return false;
            }

            // CRÍTICO: NUNCA usar entireProcessTree: true, pois mataria o jogo congelado filho do steam.exe!
            int closed = 0;
            foreach (var proc in steamProcs)
            {
                try
                {
                    proc.Kill(entireProcessTree: false);
                    closed++;
                }
                catch
                {
                }
                finally
                {
                    proc.Dispose();
                }
            }

            foreach (var helper in Process.GetProcessesByName("steamwebhelper"))
            {
                try
                {
                    helper.Kill(entireProcessTree: false);
                }
                catch
                {
                }
                finally
                {
                    helper.Dispose();
                }
            }

            if (closed > 0)
            {
                WasClosedByQuickResume = true;
                statusMsg = Loc.Pick("Steam encerrada para pausar a contagem de horas.", "Steam closed to pause playtime tracking.");
                return true;
            }

            statusMsg = Loc.Pick("Não foi possível encerrar a Steam (verifique permissão de Admin).", "Could not close Steam (check Admin privileges).");
            return false;
        }

        public static async Task<bool> EnsureSteamRunningAsync()
        {
            var existing = Process.GetProcessesByName("steam");
            bool isRunning = existing.Length > 0;
            foreach (var p in existing) p.Dispose();

            if (isRunning)
                return true;

            string? steamExe = ResolveSteamExecutable();
            if (string.IsNullOrWhiteSpace(steamExe) || !File.Exists(steamExe))
                return false;

            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = steamExe,
                    Arguments = "-silent",
                    UseShellExecute = true
                });
                WasClosedByQuickResume = false;
                await Task.Delay(1500).ConfigureAwait(false);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static string? ResolveSteamExecutable()
        {
            string? path =
                Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string ??
                Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string ??
                @"C:\Program Files (x86)\Steam";

            if (string.IsNullOrWhiteSpace(path))
                return null;

            string exe = Path.Combine(path, "steam.exe");
            return File.Exists(exe) ? exe : null;
        }
    }
}
