using System;
using System.IO;
using OstraI18n.Core;

namespace OstraI18n
{
    /// Единственная точка входа рантайма. Транспайлер подставляет вызов Get(ключ)
    /// вместо литерала, поэтому Get обязан быть безотказным: любая проблема
    /// возвращает осмысленный текст, а не бросает исключение внутрь кода игры.
    public static class I18n
    {
        private static LanguagePack _pack;
        public static string Language { get; private set; } = "en";
        public static int Applied;
        public static int Drifted;
        public static bool QaMode;
        // true = писать untranslated_dump.txt (диагностика; по умолчанию выключено,
        // чтобы у игрока в папке плагина не появлялись служебные файлы).
        public static bool Diagnostics;

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _untranslatedDump =
            new System.Collections.Concurrent.ConcurrentDictionary<string, bool>();
        private static string _dumpFilePath;

        private static string Wrap(string value) => QaMode ? "[[" + value + "]]" : value;

        internal static void Init(string pluginDir, string languageCode)
        {
            Language = languageCode;
            if (Diagnostics) _dumpFilePath = Path.Combine(pluginDir, "untranslated_dump.txt");
            try
            {
                // Дамп перезаписывается на каждом запуске: раньше заголовок писался
                // только если файла нет, и в отчёте копились строки прошлых запусков --
                // по такому файлу нельзя понять, что осталось непереведённым сейчас.
                if (Diagnostics)
                {
                    _untranslatedDump.Clear();
                    File.WriteAllText(_dumpFilePath, "# OstraI18n Live Untranslated Dump\n# Format: [TYPE] Text (context)\n\n");
                }
            }
            catch { }

            try
            {
                _pack = PackLoader.Load(Path.Combine(pluginDir, "langs"), languageCode);
                foreach (var e in PackLoader.Errors) Plugin.Log.LogWarning("[i18n] pack: " + e);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[i18n] загрузка пакета не удалась: " + ex);
                _pack = null;
            }
        }

        public static void RecordUntranslated(string type, string text, string context = "")
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(_dumpFilePath)) return;
            var clean = text.Trim();
            if (clean.Length < 2) return;

            bool hasLatin = false;
            bool hasCyrillic = false;
            foreach (var c in clean)
            {
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z')) hasLatin = true;
                else if (c >= '\u0400' && c <= '\u04FF') { hasCyrillic = true; break; }
            }
            if (!hasLatin || hasCyrillic) return;

            var key = type + "\t" + clean;
            if (_untranslatedDump.TryAdd(key, true))
            {
                try
                {
                    var line = "[" + type + "] " + clean + (string.IsNullOrEmpty(context) ? "" : " (in " + context + ")");
                    File.AppendAllText(_dumpFilePath, line + "\n");
                }
                catch { }
            }
        }

        /// Записывает в дамп строку, которая осталась СМЕШАННОЙ: русский текст с
        /// английским словом внутри. RecordUntranslated такие отбрасывает (в них есть
        /// кириллица), а именно они и выдают утечки вроде «Вен Фан gains стимулятор».
        public static void RecordMixed(string type, string text)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(_dumpFilePath)) return;
            var clean = text.Trim();
            if (clean.Length < 3 || !HasLatinWord(clean)) return;

            var key = type + "\t" + clean;
            if (!_untranslatedDump.TryAdd(key, true)) return;
            try { File.AppendAllText(_dumpFilePath, "[" + type + "] " + clean + "\n"); } catch { }
        }

        private static bool HasLatinWord(string s)
        {
            int run = 0;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z'))
                {
                    if (++run >= 3) return true;
                }
                else run = 0;
            }
            return false;
        }

        /// Вызывается из подменённого IL. Никогда не бросает исключений.
        public static string Get(string key)
        {
            try
            {
                var v = _pack?.Get(key);
                if (v == null)
                {
                    RecordUntranslated("MISSING_KEY", key);
                    return Wrap(key);
                }
                return Wrap(v);
            }
            catch { return key; }
        }

        public static string Plural(string key, long count)
        {
            try
            {
                var v = _pack?.Plural(key, count);
                if (v == null)
                {
                    RecordUntranslated("MISSING_KEY_PLURAL", key);
                    return Wrap(key);
                }
                return Wrap(v);
            }
            catch { return key; }
        }
    }
}
