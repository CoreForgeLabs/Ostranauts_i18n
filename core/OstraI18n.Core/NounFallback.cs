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
            string stem;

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
            // После шипящих и ц в безударном окончании пишется -е/-а, а не -о/-я:
            // «чудовище» -> «чудовища» (не «чудовищя»), «солнце» -> «солнцем» (не
            // «солнцом»). Поэтому основа на шипящую всегда даёт твёрдые окончания,
            // хотя написана через -е.
            bool hush = stem.Length > 0 && HushLike.IndexOf(stem[stem.Length - 1]) >= 0;
            bool softStem = soft && !hush;
            // Средний род: винительный совпадает с именительным, одушевлённости нет.
            switch (caseCode)
            {
                case "gen": form = stem + (softStem ? "я" : "а"); return true;
                case "dat": form = stem + (softStem ? "ю" : "у"); return true;
                case "acc": form = stem + (soft ? "е" : "о"); return true;   // средний род: acc = nom
                case "ins": form = stem + (softStem || hush ? "ем" : "ом"); return true;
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

        /// Прилагательное по продуктивным окончаниям: -ый/-ий/-ой (м.р.),
        /// -ая/-яя (ж.р.), -ое/-ее (ср.р.), -ые/-ие (мн.ч.). Возвращает и род,
        /// который называет окончание: по нему согласуется главное слово
        /// названия («Стальная шкура» -- женский род, значит «Стальной шкуры»).
        ///
        /// Мягкая основа (-ий/-яя/-ее/-ие) даёт -его/-ему/-им/-ем, твёрдая --
        /// -ого/-ому/-ым/-ом. После шипящих и заднеязычных орфография своя
        /// (-ским, -шего, -ших), поэтому окончание собирается по последней
        /// букве основы, а не по одной таблице: иначе получается
        /// «Вавилонскего» вместо «Вавилонского».
        /// </summary>
        /// <param name="assumeAdjective">Слово стоит в позиции определения
        /// («Большой быстрый курьер»), поэтому -ой можно считать
        /// прилагательным. Для одиночного слова -ой чаще существительное
        /// (герой, покой), и его склоняет Masculine.</param>
        public static bool TryDeclineAdjective(string word, string caseCode, bool animate, bool assumeAdjective,
            out string gender, out string form)
        {
            gender = null;
            form = null;
            if (string.IsNullOrEmpty(word) || string.IsNullOrEmpty(caseCode) || caseCode == "nom") return false;
            if (word.Length < 4) return false;
            if (!IsCyrillicWord(word)) return false;

            string end = word.Substring(word.Length - 2);
            string stem = word.Substring(0, word.Length - 2);
            bool hush = stem.Length > 0 && HushLike.IndexOf(stem[stem.Length - 1]) >= 0;
            bool soft;
            switch (end)
            {
                case "ый":
                    gender = "m";
                    soft = false;
                    break;
                case "ой":
                    // часовой, передовой, большой -- прилагательные; герой,
                    // покой, отбой -- существительные. Различает основа: у
                    // адъективных она кончается на -ов/-ев.
                    if (!assumeAdjective && !(stem.EndsWith("ов") || stem.EndsWith("ев"))) return false;
                    gender = "m";
                    soft = false;
                    break;
                case "ий":
                    // -рий почти всегда существительное: санаторий, сценарий.
                    if (stem.EndsWith("р")) return false;
                    gender = "m";
                    // -ский/-кий/-гий/-хий -- твёрдая основа.
                    soft = !(stem.Length > 0 && "кгх".IndexOf(stem[stem.Length - 1]) >= 0);
                    break;
                case "ая":
                    // После шипящей пишется -ей (свежая -> свежей, могучая ->
                    // могучей), но «большая» ударная и даёт -ой.
                    gender = "f";
                    soft = hush && !string.Equals(stem, "больш", StringComparison.OrdinalIgnoreCase);
                    break;
                case "яя":
                    gender = "f";
                    soft = true;
                    break;
                case "ое":
                    gender = "n";
                    soft = false;
                    break;
                case "ее":
                    gender = "n";
                    soft = true;
                    break;
                case "ые":
                    gender = "pl";
                    soft = hush;
                    break;
                case "ие":
                    // Только как определение во множественном числе: для
                    // одиночного слова -ие омонимично среднему роду
                    // (здание, решение), и NounFallback.TryDecline такие слова
                    // до прилагательного не доводит.
                    gender = "pl";
                    soft = true;
                    break;
                default:
                    return false;
            }

            // После ж/ш/ч/щ/ц и г/к/х пишется -и/-е, а не -ы/-о.
            bool iSpelling = hush || soft || (stem.Length > 0 && "кгх".IndexOf(stem[stem.Length - 1]) >= 0);
            switch (gender)
            {
                case "m":
                    switch (caseCode)
                    {
                        case "gen": form = stem + (soft ? "его" : "ого"); return true;
                        case "dat": form = stem + (soft ? "ему" : "ому"); return true;
                        case "ins": form = stem + (iSpelling ? "им" : "ым"); return true;
                        case "prep": form = stem + (soft ? "ем" : "ом"); return true;
                        case "acc":
                            if (!animate) { form = word; return true; }
                            form = stem + (soft ? "его" : "ого"); return true;
                    }
                    return false;
                case "f":
                    switch (caseCode)
                    {
                        case "gen":
                        case "dat":
                        case "ins":
                        case "prep": form = stem + (soft ? "ей" : "ой"); return true;
                        case "acc": form = stem + (end == "яя" ? "юю" : "ую"); return true;
                    }
                    return false;
                case "n":
                    switch (caseCode)
                    {
                        case "gen": form = stem + (soft ? "его" : "ого"); return true;
                        case "dat": form = stem + (soft ? "ему" : "ому"); return true;
                        case "ins": form = stem + (iSpelling ? "им" : "ым"); return true;
                        case "prep": form = stem + (soft ? "ем" : "ом"); return true;
                        case "acc": form = word; return true;
                    }
                    return false;
                case "pl":
                    switch (caseCode)
                    {
                        case "gen":
                        case "prep": form = stem + (iSpelling ? "их" : "ых"); return true;
                        case "dat": form = stem + (iSpelling ? "им" : "ым"); return true;
                        case "ins": form = stem + (iSpelling ? "ими" : "ыми"); return true;
                        case "acc":
                            if (!animate) { form = word; return true; }
                            form = stem + (iSpelling ? "их" : "ых"); return true;
                    }
                    return false;
            }
            return false;
        }

        /// Прилагательное-существительное по продуктивным окончаниям
        /// («знакомый», «ржавый»): падеж нужен тот же, что существительным,
        /// иначе в логе появляется «считает Ортегу знакомый».
        private static bool TryAdjective(string word, string caseCode, bool animate, out string form)
        {
            string gender;
            return TryDeclineAdjective(word, caseCode, animate, false, out gender, out form);
        }

        /// Существительное, когда род уже известен из названия (его назвало
        /// прилагательное). Отличие от TryDecline: не пробуем адъективные
        /// окончания и не отбрасываем -ие (в этой роли это средний род:
        /// «решение», «здание», а не множественное число прилагательного).
        /// </summary>
        /// <param name="gender">"m"/"f"/"n"; для -ь без подсказки -- мужской.</param>
        public static bool TryDeclineNoun(string word, string caseCode, bool animate, string gender, out string form)
        {
            form = word;
            if (string.IsNullOrEmpty(word) || string.IsNullOrEmpty(caseCode)) return false;
            if (!IsCyrillicWord(word)) return false;

            var last = word[word.Length - 1];
            if (last == 'ь')
            {
                if (gender == "f") return SoftFeminine(word, caseCode, out form);
                return Masculine(word, true, caseCode, animate, "m", out form);
            }
            if (last == 'а' || last == 'я') return Feminine(word.Substring(0, word.Length - 1), last == 'я', caseCode, out form);
            if (last == 'о' || last == 'е') return Neuter(word.Substring(0, word.Length - 1), last == 'е', caseCode, out form);
            if (last == 'ё')
            {
                // «жильё», «бельё», «ружьё»: окончание под ударением, поэтому
                // творительный на -ём, а не на -ем.
                var stemE = word.Substring(0, word.Length - 1);
                switch (caseCode)
                {
                    case "gen": form = stemE + "я"; return true;
                    case "dat": form = stemE + "ю"; return true;
                    case "acc": form = word; return true;
                    case "ins": form = stemE + "ём"; return true;
                    case "prep": form = stemE + "е"; return true;
                    default: return false;
                }
            }
            if (last == 'й') return Masculine(word, true, caseCode, animate, "m", out form);
            if (IsConsonant(last)) return Masculine(word, false, caseCode, animate, "m", out form);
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
