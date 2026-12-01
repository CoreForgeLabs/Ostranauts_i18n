using System;

namespace OstraI18n.Core
{
    /// Регистр в середине фразы ставит игровой `GrammarUtils.SetCase`: он опускает
    /// первую букву безусловно, поэтому короткое имя предмета-аббревиатуры
    /// («ТВ», «КПК», «ПРО») превращалось в «тВ», «кПК», «пРО». Правило «это слово
    /// из одних заглавных» -- язык, а не данные, поэтому живёт в Core и покрыто
    /// тестами; движок только спрашивает его перед вызовом игрового SetCase.
    public static class TextCase
    {
        /// Первое слово строки состоит минимум из двух букв, и все они заглавные.
        /// Всё, что не буква (дефис, цифра, точка, скобка), на решение не влияет:
        /// «ТВ-1», «КПК» и «РИТЭГ» -- аббревиатуры, «ТВ Renbao» тоже (первое слово
        /// аббревиатурой остаётся). Одиночная буква («Я») аббревиатурой не считается.
        public static bool IsAcronymWord(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            var letters = 0;
            var inFirstWord = false;
            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if (char.IsWhiteSpace(c))
                {
                    // Ведущие пробелы/табы распознавание не глушат: сборка строки
                    // токенами легко даёт " ТВ", и раньше такая строка переставала
                    // считаться аббревиатурой -- игровой SetCase выдавал "тВ".
                    if (!inFirstWord) continue;
                    break;
                }
                inFirstWord = true;
                if (!char.IsLetter(c)) continue;
                letters++;
                if (!char.IsUpper(c)) return false;
            }
            return letters >= 2;
        }

        /// Починка уже испорченного регистра в ГОТОВОЙ строке: игровой SetCase
        /// опускает первую букву слова в середине фразы, и аббревиатура из данных
        /// («ТВ», «КПК», «РИТЭГ») превращается в «тВ», «кПК», «рИТЭГ». Меняем
        /// регистр только там, где ошибка доказуема: первая буква строчная, а ВСЕ
        /// остальные буквы слова — заглавные. «iPhone», «eBay» и обычные слова под
        /// правило не попадают, поэтому текст не портится.
        public static string RestoreAcronymCase(string text)
        {
            if (string.IsNullOrEmpty(text) || text.Length < 2) return text;
            char[] buf = null;
            var i = 0;
            while (i < text.Length)
            {
                if (!char.IsLetter(text[i])) { i++; continue; }
                var start = i;
                while (i < text.Length && (char.IsLetter(text[i]) || text[i] == '-' || text[i] == '.')) i++;
                var end = i;
                if (end - start < 2) continue;
                if (!char.IsLower(text[start])) continue;
                var upper = 0;
                var letters = 0;
                var bad = false;
                for (var k = start + 1; k < end; k++)
                {
                    var c = text[k];
                    if (!char.IsLetter(c)) continue;
                    letters++;
                    if (char.IsUpper(c)) upper++;
                    else { bad = true; break; }
                }
                if (bad || letters == 0 || upper != letters) continue;
                if (buf == null) buf = text.ToCharArray();
                buf[start] = char.ToUpperInvariant(text[start]);
            }
            return buf == null ? text : new string(buf);
        }
    }
}
