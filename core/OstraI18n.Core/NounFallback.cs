using System;

namespace OstraI18n.Core
{
    /// Последний шанс склонения: слово, которого нет ни в named_forms.json,
    /// ни в суффиксных правилах morph_rules.json. До этого движок отдавал
    /// именительный падеж без изменений и считал промах (TokenResolver,
    /// слой C), то есть в тексте появлялось «взять Стеллаж» вместо «взять
    /// Стеллажа».
    ///
    /// Здесь работает не словарь, а продуктивные окончания: короткие основы
    /// (стол, карта, поле, корабль) склоняются так же, как тысячи слов своих
    /// классов. Это ЛУЧШЕ, чем именительный, и ХУЖЕ, чем таблица: результат
    /// помечается отдельным счётчиком (TokenResolver.FallbackCount), чтобы
    /// частые слова можно было увести в named_forms.json.
    ///
    /// Что заведомо НЕ склоняется (возвращается false -> честный промах):
    /// латиница и цифры в слове, множественное число (-ы/-и/-у/-ю), слова
    /// на -ый/-ая/-ое/-ые (это прилагательные, их ведёт другой механизм),
    /// слова на -э, неизменяемые заимствования на -и/-о/-у/-ю.
    public static class NounFallback
    {
        // После этих букв пишется -и, а не -ы (карта -> карты, но книга -> книги).
        private const string VelarLike = "гкхжчшщ";
        private const string HushLike = "жчшщц";
        private const string Consonants = "бвгджзйклмнпрстфхцчшщ";

        /// <summary>
        /// Склоняет слово эвристикой по окончанию.
        /// </summary>
        /// <param name="word">Текст в именительном падеже.</param>
        /// <param name="caseCode">"gen"/"dat"/"acc"/"ins"/"prep" (nom отсекает вызывающий).</param>
        /// <param name="animate">Одушевлённое: у мужского рода acc = gen.</param>
        /// <param name="gender">"m"/"f"/null -- подсказка от сущности, если есть.</param>
        /// <param name="form">Результат; при false равен исходному слову.</param>
        public static bool TryDecline(string word, string caseCode, bool animate, string gender, out string form)
        {
            form = word;
            if (string.IsNullOrEmpty(word) || string.IsNullOrEmpty(caseCode)) return false;
            if (!IsCyrillicWord(word)) return false;
            if (gender == "f" && !(word.EndsWith("а") || word.EndsWith("я"))) return false;   // D-09

            // Отсекаем то, что продуктивными окончаниями не описать.
            if (word.EndsWith("ые") || word.EndsWith("ие") || word.EndsWith("э")) return false;

            // Прилагательные в роли существительных: игра так называет условия
            // отношений ("знакомый", "друг", "враг") и свойства предметов
            // ("ржавый"). Падеж им нужен тот же, что существительным, иначе в
            // логе появляется "считает Ортегу знакомый".
            if (TryAdjective(word, caseCode, animate, out form)) return true;
            if (!word.EndsWith("а") && !word.EndsWith("я") && !word.EndsWith("о") && !word.EndsWith("е")
                && !word.EndsWith("ь") && !word.EndsWith("й") && !IsConsonant(word[word.Length - 1])) return false;

            var last = word[word.Length - 1];
            string stem, result;

            if (last == 'а' || last == 'я')
            {
                // Женский и мужской на -а/-я (карта, неделя, дядя).
                stem = word.Substring(0, word.Length - 1);
                return Feminine(stem, last == 'я', caseCode, out form);
            }
            if (last == 'о' || last == 'е')
            {
                stem = word.Substring(0, word.Length - 1);
                return Neuter(stem, last == 'е', caseCode, out form);
            }
            if (last == 'ь' || last == 'й' || IsConsonant(last))
            {
                // -ь после шипящей -- женский род (ночь), иначе мужской (корабль).
                var declClass = last == 'ь'
                    ? (word.Length >= 2 && HushLike.IndexOf(word[word.Length - 2]) >= 0 ? "f" : "m")
                    : "m";
                if (declClass == "f") return SoftFeminine(word, caseCode, out form);
                return Masculine(word, last == 'ь' || last == 'й', caseCode, animate, declClass, out form);
            }
            return false;
        }

        private static bool Feminine(string stem, bool soft, string caseCode, out string form)
        {
            form = null;
            switch (caseCode)
            {
                case "gen":
                    form = stem + (soft ? "и" : (stem.Length > 0 && VelarLike.IndexOf(stem[stem.Length - 1]) >= 0 ? "и" : "ы"));
                    return true;
                case "dat":
                    form = stem + (stem.EndsWith("и") ? "и" : "е");
                    return true;
                case "acc":
                    form = stem + (soft || stem.EndsWith("и") ? "ю" : "у");
                    return true;
                case "ins":
                    if (soft) { form = stem + "ей"; return true; }
                    form = stem + (stem.Length > 0 && HushLike.IndexOf(stem[stem.Length - 1]) >= 0 ? "ей" : "ой");
                    return true;
                case "prep":
                    form = stem + (stem.EndsWith("и") ? "и" : "е");
                    return true;
                default:
                    return false;
            }
        }

        private static bool Neuter(string stem, bool soft, string caseCode, out string form)
        {
            form = null;
            // Средний род: винительный совпадает с именительным, одушевлённости нет.
            switch (caseCode)
            {
                case "gen": form = stem + (soft ? "я" : "а"); return true;
                case "dat": form = stem + (soft ? "ю" : "у"); return true;
                case "acc": form = stem + (soft ? "е" : "о"); return true;   // средний род: acc = nom
                case "ins": form = stem + (soft ? "ем" : "ом"); return true;
                case "prep": form = stem + (stem.EndsWith("и") ? "и" : "е"); return true;
                default: return false;
            }
        }

        // Мягкий женский род на -ь: ночь, дверь, площадь. Винительный совпадает
        // с именительным, творительный -- на -ью.
        private static bool SoftFeminine(string word, string caseCode, out string form)
        {
            form = null;
            var stem = word.Substring(0, word.Length - 1);
            switch (caseCode)
            {
                case "gen":
                case "dat":
                case "prep": form = stem + "и"; return true;
                case "acc": form = word; return true;
                case "ins": form = stem + "ью"; return true;
                default: return false;
            }
        }

        private static bool Masculine(string word, bool soft, string caseCode, bool animate, string declClass, out string form)
        {
            form = null;
            var stem = word;
            if (soft) stem = word.Substring(0, word.Length - 1);   // корабль -> корабл-, край -> кра-
            switch (caseCode)
            {
                case "gen": form = stem + "а"; if (soft) form = stem + "я"; return true;
                case "dat": form = stem + (soft ? "ю" : "у"); return true;
                case "acc":
                    // Одушевлённый мужской род в винительном = родительный (D-09),
                    // иначе винительный = именительный.
                    if (!animate) { form = word; return true; }
                    form = soft ? stem + "я" : stem + "а";
                    return true;
                case "ins":
                    if (soft) { form = stem + "ем"; return true; }
                    form = stem + (HushLike.IndexOf(word[word.Length - 1]) >= 0 ? "ем" : "ом");
                    return true;
                case "prep": form = stem + "е"; return true;
                default: return false;
            }
        }

        /// Прилагательное-существительное по продуктивным окончаниям:
        /// -ый/-ий (м.р.), -ая/-яя (ж.р.), -ое/-ее (ср.р.). Мягкая основа
        /// (-ий/-яя/-ее) даёт -его/-ему/-им/-ем, твёрдая -- -ого/-ому/-ым/-ом.
        private static bool TryAdjective(string word, string caseCode, bool animate, out string form)
        {
            form = null;
            if (word.Length < 4) return false;
            string stem = word.Substring(0, word.Length - 2);
            string end = word.Substring(word.Length - 2);
            bool soft = end == "ий" || end == "яя" || end == "ее";
            switch (end)
            {
                case "ый":
                case "ий":
                    switch (caseCode)
                    {
                        case "gen": form = stem + (soft ? "его" : "ого"); return true;
                        case "acc": form = animate ? stem + (soft ? "его" : "ого") : word; return true;
                        case "dat": form = stem + (soft ? "ему" : "ому"); return true;
                        case "ins": form = stem + (soft ? "им" : "ым"); return true;
                        case "prep": form = stem + (soft ? "ем" : "ом"); return true;
                    }
                    return false;
                case "ая":
                case "яя":
                    switch (caseCode)
                    {
                        case "gen":
                        case "dat":
                        case "ins":
                        case "prep": form = stem + (soft ? "ей" : "ой"); return true;
                        case "acc": form = stem + (soft ? "юю" : "ую"); return true;
                    }
                    return false;
                case "ое":
                case "ее":
                    switch (caseCode)
                    {
                        case "gen": form = stem + (soft ? "его" : "ого"); return true;
                        case "dat": form = stem + (soft ? "ему" : "ому"); return true;
                        case "ins": form = stem + (soft ? "им" : "ым"); return true;
                        case "prep": form = stem + (soft ? "ем" : "ом"); return true;
                        case "acc": form = word; return true;
                    }
                    return false;
            }
            return false;
        }

        private static bool IsConsonant(char c)
        {
            return Consonants.IndexOf(c) >= 0 && !"й".Equals(c.ToString());
        }

        private static bool IsCyrillicWord(string word)
        {
            // Цифры, латиница, подчёркивания -- это ID и служебные имена:
            // склонять их окончаниями нельзя.
            for (int i = 0; i < word.Length; i++)
            {
                var c = word[i];
                if ((c >= 'А' && c <= 'я') || c == 'ё' || c == 'Ё') continue;
                return false;
            }
            return word.Length >= 2;
        }
    }
}
