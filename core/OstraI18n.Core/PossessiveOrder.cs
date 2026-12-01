using System;
using System.Text;

namespace OstraI18n.Core
{
    /// Порядок слов притяжательного падежа.
    ///
    /// Английский шаблон ставит притяжательное ПЕРЕД существительным
    /// ("[them-pos] семье"), по-русски имя собственное идёт ПОСЛЕ
    /// ("семье Кассандры Коста"). Токен переставить нельзя -- шаблон это
    /// данные игры, поэтому имя помечается маркерами, а на готовой строке
    /// переносится за ближайшее следующее слово.
    ///
    /// Местоимения не помечаются вызывающим кодом: "о её семье" -- верный
    /// порядок, и трогать его нельзя. Здесь об этом знать не нужно.
    public static class PossessiveOrder
    {
        public const char Open = '\uE000';
        public const char Close = '\uE001';

        public static string Wrap(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            return Open + text + Close;
        }

        /// Переносит каждую помеченную вставку за следующее слово.
        /// Если следующего слова нет (знак препинания, конец строки),
        /// вставка остаётся на месте -- лучше редкий обратный порядок,
        /// чем потерянный смысл. Маркеры в результат не попадают никогда.
        public static string Fix(string text)
        {
            if (string.IsNullOrEmpty(text) || text.IndexOf(Open) < 0) return text;

            var sb = new StringBuilder(text);
            int guard = 0;
            while (guard++ < 64)
            {
                int open = sb.ToString().IndexOf(Open);
                if (open < 0) break;
                int close = sb.ToString().IndexOf(Close, open + 1);
                if (close < 0)
                {
                    sb.Remove(open, 1);
                    continue;
                }

                string piece = sb.ToString(open + 1, close - open - 1);
                sb.Remove(open, close - open + 1);
                // Маркер стоял между пробелами: убираем один, иначе в тексте
                // появится двойной пробел.
                if (open > 0 && open < sb.Length && sb[open - 1] == ' ' && sb[open] == ' ' && piece.Length > 0)
                    sb.Remove(open, 1);

                int i = open;
                int wordStart = -1, wordEnd = -1;
                // Служебные слова якорем быть не могут: притяжательное относится к
                // существительному, а не к союзу или предлогу между ними.
                while (i < sb.Length)
                {
                    while (i < sb.Length && !IsWordChar(sb[i])) i++;
                    int start = i;
                    while (i < sb.Length && IsWordChar(sb[i])) i++;
                    if (i == start) break;
                    var word = sb.ToString(start, i - start);
                    if (IsFunctionWord(word) && wordStart >= 0)
                    {
                        // "Х и Y": продолжаем искать существительное после союза.
                        wordStart = start; wordEnd = i;
                        continue;
                    }
                    if (IsFunctionWord(word) && wordStart < 0)
                    {
                        // Пока существительного не было, служебное слово тоже не якорь:
                        // идём дальше, но запоминаем, что вставку девать некуда.
                        continue;
                    }
                    wordStart = start; wordEnd = i;
                    break;
                }

                if (wordEnd <= wordStart)
                {
                    sb.Insert(open, piece);
                    continue;
                }

                sb.Insert(wordEnd, " " + piece);
            }

            return sb.Replace(Open.ToString(), string.Empty)
                     .Replace(Close.ToString(), string.Empty)
                     .ToString();
        }

        private static readonly string[] FunctionWords =
        {
            "и", "а", "но", "или", "же", "ли", "бы", "не",
            "в", "во", "на", "с", "со", "к", "ко", "о", "об", "обо", "у", "за", "по",
            "от", "ото", "до", "из", "изо", "для", "при", "над", "под", "про", "без",
        };

        private static bool IsFunctionWord(string word)
        {
            if (string.IsNullOrEmpty(word)) return false;
            var lower = word.ToLowerInvariant();
            for (int i = 0; i < FunctionWords.Length; i++)
                if (FunctionWords[i] == lower) return true;
            return false;
        }

        private static bool IsWordChar(char c)
        {
            if (c == '-' || c == '\'') return true;
            return char.IsLetterOrDigit(c);
        }
    }
}
