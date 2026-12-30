using System;
using System.Globalization;

namespace RestPlay.Services
{
    public static class Loc
    {
        private static string _currentCode = "pt-BR";

        public static string CurrentCode => _currentCode;
        public static bool IsPtBr => string.Equals(_currentCode, "pt-BR", StringComparison.OrdinalIgnoreCase);
        public static bool IsEnglish => !IsPtBr;

        public static event Action? LanguageChanged;

        public static string ResolveLanguageCode(string? settingValue)
        {
            if (string.IsNullOrWhiteSpace(settingValue) ||
                string.Equals(settingValue, "Auto", StringComparison.OrdinalIgnoreCase))
            {
                string iso = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
                return string.Equals(iso, "pt", StringComparison.OrdinalIgnoreCase) ? "pt-BR" : "en-US";
            }

            if (settingValue.StartsWith("pt", StringComparison.OrdinalIgnoreCase))
                return "pt-BR";

            return "en-US";
        }

        public static void SetLanguage(string? settingValue)
        {
            string resolved = ResolveLanguageCode(settingValue);
            bool changed = !string.Equals(_currentCode, resolved, StringComparison.OrdinalIgnoreCase);
            _currentCode = resolved;
            if (changed)
            {
                LanguageChanged?.Invoke();
            }
        }

        public static string Pick(string ptBr, string enUs)
        {
            return IsPtBr ? ptBr : enUs;
        }

        public static string Format(string ptTemplate, string enTemplate, params object[] args)
        {
            return string.Format(CultureInfo.InvariantCulture, IsPtBr ? ptTemplate : enTemplate, args);
        }

        public static string FormatSessions(int count) =>
            count == 1
                ? Pick("1 sessão", "1 session")
                : Format("{0} sessões", "{0} sessions", count);

        public static string FormatShortSessionsRemoved(int count) =>
            count == 1
                ? Pick("1 sessão curta (< 5 min) removida.", "1 short session (< 5 min) removed.")
                : Format("{0} sessões curtas (< 5 min) removidas.", "{0} short sessions (< 5 min) removed.", count);

        public static string TranslateArtworkSource(string source)
        {
            if (string.IsNullOrWhiteSpace(source))
                return Pick("Sem arte", "No artwork");

            return source.ToLowerInvariant() switch
            {
                "personalizada" or "custom" => Pick("Personalizada", "Custom"),
                "loja" or "store" => Pick("Loja", "Store"),
                "ícone" or "icone" or "icon" => Pick("Ícone", "Icon"),
                "web" => "Web",
                _ => source
            };
        }

        public static string TranslateStoreLabel(string storeKey)
        {
            return storeKey.ToLowerInvariant() switch
            {
                "todos" or "all" => Pick("Todos", "All"),
                "fixados" or "pinned" => Pick("Fixados", "Pinned"),
                "emuladores" or "emulators" => Pick("Emuladores", "Emulators"),
                "ocultos" or "hidden" => Pick("Ocultos", "Hidden"),
                _ => storeKey
            };
        }
    }
}
