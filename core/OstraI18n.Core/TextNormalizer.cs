using System;
using System.Collections.Generic;
using System.Text;

namespace OstraI18n.Core
{
    /// Числительное + существительное по-русски: «1 скрип», «2 скрипа»,
    /// «5 скрипов», но «11 скрипов» и «21 скрип». Правило языка, поэтому
    /// живёт в Core и покрыто тестами; какие именно слова склонять --
    /// данные пака (pack.json -> numeralNouns).
    public static class NumeralAgreement
    {
        /// 0 = форма для одного (1, 21, 101), 1 = для двух-четырёх (2-4,
        /// 22-24), 2 = для остальных (0, 5-20, 11-14, 25+).
        public static int FormIndex(long n)
        {
            if (n < 0) n = -n;
            var mod100 = n % 100;
            if (mod100 >= 11 && mod100 <= 14) return 2;
            var mod10 = n % 10;
            if (mod10 == 1) return 0;
            if (mod10 >= 2 && mod10 <= 4) return 1;
            return 2;
        }

        /// Согласование числительного прямо в готовой строке: «3 скрипов» ->
        /// «3 скрипа», «1 скрипов» -> «1 скрип», «5 скрипов» -> «5 скрипов».
        /// Работает без токена: слово берётся из таблицы пака, поэтому
        /// переводчик пишет обычную фразу, а движок сам ставит нужную форму.
        /// Уже правильную форму («3 скрипа») таблица не знает -- не трогаем.
        public static string Agree(string text, IReadOnlyDictionary<string, string[]> table)
        {
            if (string.IsNullOrEmpty(text) || table == null || table.Count == 0) return text ?? string.Empty;
            System.Text.StringBuilder sb = null;
            var last = 0;
            var i = 0;
            while (i < text.Length)
            {
                if (!char.IsDigit(text[i])) { i++; continue; }
                var numStart = i;
                while (i < text.Length && char.IsDigit(text[i])) i++;
                var numEnd = i;
                long number;
                if (!long.TryParse(text.Substring(numStart, numEnd - numStart), out number) || number > 999999999L) continue;

                // Между числом и словом -- хотя бы один пробел, иначе это не пара
                // («3скрипов» пишут как идентификатор, а не как существительное).
                var j = numEnd;
                while (j < text.Length && text[j] == ' ') j++;
                if (j == numEnd) continue;
                var wordStart = j;
                while (j < text.Length && (char.IsLetter(text[j]) || text[j] == '-')) j++;
                if (wordStart >= j) continue;
                var word = text.Substring(wordStart, j - wordStart);
                string form;
                var forced = IsRangeContext(text, numStart) ? RangeFormIndex(number) : -1;
                if (!TryPick(table, number, word, out form, forced) || string.IsNullOrEmpty(form) || form == word)
                {
                    i = numEnd;
                    continue;
                }
                if (char.IsUpper(word[0])) form = char.ToUpperInvariant(form[0]) + form.Substring(1);

                if (sb == null) sb = new System.Text.StringBuilder(text.Length + 16);
                sb.Append(text, last, wordStart - last);
                sb.Append(form);
                last = j;
                i = j;
            }
            if (sb == null) return text;
            sb.Append(text, last, text.Length - last);
            return sb.ToString();
        }

        /// Подбирает форму слова по числу. Таблица -- «любая известная форма
        /// -> три формы по порядку [одно, два-четыре, много]», поэтому в
        /// паке ключом может быть та форма, которую удобнее писать в
        /// шаблоне («скрипов», «предмет», «часа»).
        /// Предлоги, после которых число стоит в родительном падеже: «от 1 до 2
        /// миллионов», «около 5 минут». Без них форма бралась по последней цифре
        /// и выходило «от 1 до 2 миллиона».
        private static readonly string[] RangePrepositions =
        {
            "до", "от", "с", "со", "около", "более", "менее", "свыше", "порядка", "между", "вплоть"
        };

        /// Форма слова для числа в родительном контексте: для 1 -- родительный
        /// единственного («до 1 миллиона»), для остальных -- родительный
        /// множественного («до 2 миллионов»).
        public static int RangeFormIndex(long n)
        {
            return FormIndex(n) == 0 ? 1 : 2;
        }

        /// Стоит ли перед числом предлог диапазона. Смотрим слово слева от
        /// числа (пропуская пробелы), сравниваем целиком.
        public static bool IsRangeContext(string text, int numStart)
        {
            if (text == null || numStart <= 0 || numStart > text.Length) return false;
            var i = numStart - 1;
            while (i >= 0 && (text[i] == ' ' || text[i] == '\u00A0')) i--;
            var end = i + 1;
            while (i >= 0 && (char.IsLetter(text[i]) || text[i] == '-')) i--;
            var start = i + 1;
            if (end <= start) return false;
            var word = text.Substring(start, end - start).ToLowerInvariant();
            foreach (var p in RangePrepositions)
                if (word == p) return true;
            return false;
        }

        public static bool TryPick(
            IReadOnlyDictionary<string, string[]> table, long n, string word, out string form, int forcedIndex = -1)
        {
            form = null;
            if (table == null || string.IsNullOrEmpty(word)) return false;
            string[] forms;
            if (!table.TryGetValue(word, out forms) || forms == null || forms.Length < 3) return false;
            var idx = forcedIndex >= 0 && forcedIndex < forms.Length ? forcedIndex : FormIndex(n);
            var picked = forms[idx];
            if (string.IsNullOrEmpty(picked)) return false;
            form = picked;
            return true;
        }
    }

    /// Текстовые правила русского, которые не зависят от токенов и потому
    /// применяются к ГОТОВОЙ строке: фонетические варианты предлогов («о
    /// этом» -> «об этом», «с мной» -> «со мной») и пунктуационная гигиена.
    ///
    /// Отдельный класс нужен из-за того, как устроен движок: предлог --
    /// обычный текст перевода, а не токен, поэтому ни один Harmony-патч
    /// подстановки его не видит. Готовая строка -- единственное место, где
    /// предлог и следующее за ним слово стоят рядом.
    public static class TextNormalizer
    {
        /// Полная нормализация готовой строки: сначала предлоги (они смотрят
        /// на следующее слово), потом пунктуация.
        public static string Normalize(string text, PrepositionVariants variants)
        {
            if (string.IsNullOrEmpty(text)) return text;
            var result = ApplyEuphony(text, variants);
            return CleanPunctuation(result);
        }

        /// «о этом» -> «об этом», «с мной» -> «со мной». Меняет только то
        /// слово, которое есть в таблице пака и стоит ПЕРЕД пробелом:
        /// «об» внутри «обломок» и «о» в «остров» не трогаются, потому что
        /// ищется слово целиком.
        public static string ApplyEuphony(string text, PrepositionVariants variants)
        {
            if (string.IsNullOrEmpty(text) || variants == null || variants.Count == 0) return text;
            var sb = new StringBuilder(text.Length + 4);
            int i = 0;
            while (i < text.Length)
            {
                if (!IsWordChar(text[i]))
                {
                    sb.Append(text[i]);
                    i++;
                    continue;
                }
                int start = i;
                while (i < text.Length && IsWordChar(text[i])) i++;
                var end = i;
                var word = text.Substring(start, end - start);
                var replacement = word;
                // Предлог -- это слово, за которым сразу пробел: «о/об» в
                // тексте или слово в конце фразы предлогом не считаются.
                if (end < text.Length && (text[end] == ' ' || text[end] == '\u00A0'))
                {
                    var next = PeekNextWord(text, end + 1);
                    string form;
                    if (next != null && variants.TryPick(word.ToLowerInvariant(), next, out form)
                        && !string.IsNullOrEmpty(form)
                        && !string.Equals(form, word, StringComparison.Ordinal))
                    {
                        if (char.IsUpper(word[0])) form = char.ToUpperInvariant(form[0]) + form.Substring(1);
                        replacement = form;
                    }
                }
                sb.Append(replacement);
            }
            return sb.ToString();
        }

        /// Гигиена: двойные пробелы, пробел перед знаком препинания, пробел
        /// после открывающей скобки. Разметка (<color=...>) и переводы строк
        /// не затрагиваются.
        public static string CleanPunctuation(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            var sb = new StringBuilder(text.Length);
            var lastWasSpace = false;
            for (int i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if (c == ' ')
                {
                    if (lastWasSpace) continue;
                    // Пробел перед запятой/точкой/двоеточием -- ошибка набора.
                    int j = i + 1;
                    while (j < text.Length && text[j] == ' ') j++;
                    if (j < text.Length && (text[j] == ',' || text[j] == '.' || text[j] == '!' ||
                        text[j] == '?' || text[j] == ';' || text[j] == ':'))
                    {
                        lastWasSpace = false;
                        continue;
                    }
                    lastWasSpace = true;
                    sb.Append(c);
                    continue;
                }
                if (c == '\n')
                {
                    // перевод строки: пробел перед ним не нужен
                    while (sb.Length > 0 && sb[sb.Length - 1] == ' ') sb.Length--;
                    lastWasSpace = false;
                    sb.Append(c);
                    continue;
                }
                lastWasSpace = false;
                sb.Append(c);
            }
            return sb.ToString();
        }

        private static bool IsWordChar(char c)
        {
            return char.IsLetter(c) || c == '-';
        }

        /// Следующее слово, пропуская пробелы и разметку <color=...>. null,
        /// если строка закончилась или начался знак препинания.
        private static string PeekNextWord(string text, int i)
        {
            while (i < text.Length)
            {
                var c = text[i];
                // Неразрывный пробел -- тоже разделитель: "о<NBSP>этом" требует "об",
                // иначе euphony молча не срабатывает на тексте из игры.
                if (c == ' ' || c == '\u00A0') { i++; continue; }
                if (c == '<')
                {
                    var close = text.IndexOf('>', i + 1);
                    if (close < 0) return null;
                    i = close + 1;
                    continue;
                }
                if (c == '\n' || c == '\r' || c == '\t') return null;
                if (!IsWordChar(c)) return null;
                int start = i;
                while (i < text.Length && IsWordChar(text[i])) i++;
                return text.Substring(start, i - start);
            }
            return null;
        }
    }
}
