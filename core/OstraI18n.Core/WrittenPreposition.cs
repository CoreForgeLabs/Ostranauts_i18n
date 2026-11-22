using System;

namespace OstraI18n.Core
{
    /// Падеж от предлога, который уже стоит в тексте СЛОВОМ перед токеном.
    ///
    /// Так устроен живой русский текст перевода: предлог пишут словом, а токен
    /// остаётся без категории ("о [them]", "к [us]", "для [them]"). До этого
    /// класса такой токен уходил в именительный, и получалось "о он", "для они",
    /// "с они" -- самая массовая ошибка во всём корпусе (см. tools/grammar_audit.py,
    /// находка D6).
    ///
    /// Логика нарочно вынесена в Core: Patches лишь передаёт хвост буфера, а
    /// правила (какой предлог какой падеж требует, как разрешать двоякие) живут
    /// в PrepositionCase и тестируются без BepInEx.
    public static class WrittenPreposition
    {
        /// Последнее слово в тексте. null, если текста нет, он пуст или
        /// заканчивается не буквой (значит предлога там быть не может).
        public static string LastWord(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            var i = text.Length - 1;
            while (i >= 0 && text[i] == ' ') i--;
            var wordEnd = i + 1;
            if (wordEnd <= 0) return null;
            while (i >= 0 && (char.IsLetter(text[i]) || text[i] == '-')) i--;
            var wordStart = i + 1;
            if (wordStart >= wordEnd) return null;
            return text.Substring(wordStart, wordEnd - wordStart);
        }

        /// Падеж, который требует предлог из хвоста текста.
        /// </summary>
        /// <param name="direction">Направление (true), место (false) или
        /// неизвестно (null) -- нужно только двояким предлогам в/на/за/под.</param>
        public static bool TryResolve(string trailingText, bool? direction,
            PrepositionCase table, out string caseCode)
        {
            caseCode = null;
            if (table == null) return false;
            var preposition = LastWord(trailingText);
            if (string.IsNullOrEmpty(preposition)) return false;
            string resolved;
            if (!table.TryResolve(preposition, direction, out resolved)) return false;
            if (string.IsNullOrEmpty(resolved)) return false;
            caseCode = resolved;
            return true;
        }
    }
}
