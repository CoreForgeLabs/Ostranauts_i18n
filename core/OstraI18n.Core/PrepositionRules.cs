using System;
using System.Collections.Generic;

namespace OstraI18n.Core
{
    /// Одно правило выбора «длинной» формы предлога: «об» перед гласной,
    /// «обо» перед «мн»/«вс». Порядок правил в списке -- приоритет: первое
    /// совпадение выигрывает, поэтому «обо» обязано проверяться раньше «об».
    public sealed class VariantRule
    {
        public string Form;
        /// Литеральные начала следующего слова строчными: "а", "мн", "вс".
        public string[] Before;
    }

    /// Предлог с фонетическими вариантами: короткая форма по умолчанию
    /// («о»/«с»/«к»/«в») и упорядоченный список вариантов («об»/«обо»).
    ///
    /// Русский требует выбора по началу следующего слова: «о нём», но
    /// «об этом» и «обо мне»; «с тобой», но «со мной» и «со стола». Правило
    /// живёт данными (pack.json -> prepVariants), здесь только алгоритм:
    /// снять с начала слова кавычки/скобки, привести к нижнему регистру,
    /// вернуть первую подошедшую форму.
    public sealed class PrepositionVariant
    {
        public string Default;
        public readonly List<VariantRule> Rules = new List<VariantRule>();

        public string Pick(string nextWord)
        {
            var word = Normalize(nextWord);
            if (word.Length == 0) return Default;
            for (int i = 0; i < Rules.Count; i++)
            {
                var rule = Rules[i];
                if (rule == null || rule.Before == null) continue;
                if (string.IsNullOrEmpty(rule.Form)) continue;
                for (int j = 0; j < rule.Before.Length; j++)
                {
                    var prefix = rule.Before[j];
                    if (string.IsNullOrEmpty(prefix)) continue;
                    if (word.StartsWith(prefix, StringComparison.Ordinal)) return rule.Form;
                }
            }
            return Default;
        }

        /// Слово может прийти в кавычках, со скобкой или с заглавной буквы --
        /// фонетика от этого не меняется.
        internal static string Normalize(string word)
        {
            if (string.IsNullOrEmpty(word)) return string.Empty;
            int start = 0;
            while (start < word.Length && !char.IsLetterOrDigit(word[start])) start++;
            if (start >= word.Length) return string.Empty;
            return word.Substring(start, word.Length - start).ToLowerInvariant();
        }
    }

    /// Двоякий предлог: место («в корабле») против направления («в корабль»).
    /// Падежи приходят данными: у «в»/«на» это prep/acc, у «за»/«под» --
    /// ins/acc. DirectionDefault решает, что делать, когда в строке нет
    /// глагола-подсказки: у «в»/«на» по умолчанию место, у «за»/«под» тоже
    /// место. Пак может это переопределить.
    public sealed class PrepositionDualCase
    {
        public string Location;
        public string Direction;
        public bool DirectionDefault;

        public bool IsValid
        {
            get { return !string.IsNullOrEmpty(Location) && !string.IsNullOrEmpty(Direction); }
        }

        public string Pick(bool? direction)
        {
            if (!direction.HasValue) return DirectionDefault ? Direction : Location;
            return direction.Value ? Direction : Location;
        }
    }

    /// Таблица фонетических вариантов предлогов (pack.json -> prepVariants).
    /// Пустая таблица -- прежнее поведение: текст перевода не переписывается.
    public sealed class PrepositionVariants
    {
        public static readonly PrepositionVariants Empty =
            new PrepositionVariants(null);

        private readonly Dictionary<string, PrepositionVariant> _map;

        private PrepositionVariants(Dictionary<string, PrepositionVariant> map)
        {
            _map = map ?? new Dictionary<string, PrepositionVariant>(StringComparer.Ordinal);
        }

        public int Count
        {
            get { return _map.Count; }
        }

        public static PrepositionVariants FromPack(GrammarPackResult pack)
        {
            if (pack == null || pack.PrepVariants.Count == 0) return Empty;
            return new PrepositionVariants(pack.PrepVariants);
        }

        /// Подбирает форму предлога под следующее слово. false означает
        /// «писать как написано»: предлога нет в таблице или подходящей
        /// формы не нашлось (тогда Default).
        public bool TryPick(string preposition, string nextWord, out string form)
        {
            form = null;
            if (preposition == null) return false;
            var key = preposition.Trim().ToLowerInvariant();
            if (key.Length == 0) return false;
            PrepositionVariant variant;
            if (!_map.TryGetValue(key, out variant) || variant == null) return false;
            form = variant.Pick(nextWord);
            return !string.IsNullOrEmpty(form);
        }
    }
}
