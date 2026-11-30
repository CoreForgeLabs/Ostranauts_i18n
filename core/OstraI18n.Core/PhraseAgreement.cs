using System;
using System.Collections.Generic;

namespace OstraI18n.Core
{
    /// Согласование составного названия: «прилагательное + существительное»
    /// (шаблон P1) и «главное слово + несогласуемое уточнение в родительном»
    /// (P2).
    ///
    /// ЗАЧЕМ. В morph_rules.json правила есть только для существительных и
    /// только по последнему слову, поэтому пословное склонение адъективного
    /// названия давало «Стальная шкуры» и «Космическия стража», а движок в
    /// таком случае оставлял название ЦЕЛИКОМ в именительном -- корабль
    /// «Стальная шкура» звучал одинаково во всех падежах. Здесь окончание
    /// определения выводится из рода и числа главного слова, поэтому
    /// получается «Стальной шкуры», «Космического стража».
    ///
    /// ЗАЧЕМ СТРОГИЙ ШАБЛОН. В пуле названий кораблей (names_ship.json)
    /// половина значений -- не словосочетания, а фразы и идиомы: «Не тону --
    /// машу», «Ничего личного, малыш», «У вас кровь на вам», «Кто знает»,
    /// «Остракон Новой Земли». Их нельзя склонять по частям. Поэтому
    /// согласование срабатывает только на жёстком шаблоне: только кириллица,
    /// 1-3 слова, все слова кроме последнего -- прилагательные или причастия
    /// в именительном, последнее -- существительное; никаких запятых,
    /// дефисов, предлогов, союзов, частиц, цифр и латиницы. Всё остальное --
    /// осознанный отказ: вызывающий (TokenResolver.Resolve) оставляет
    /// название в именительном, и это НЕ промах движка (MissCount не растёт).
    ///
    /// ПРИОРИТЕТ -- НЕ МУСОР, А НЕ КОЛИЧЕСТВО ФОРМ. Каждая защёлка ниже
    /// (нерегулярный -ь, творительный женского рода после шипящей, беглая
    /// гласная, родительный множественного) убирает класс слов, где
    /// окончание зависит от ударения или от словаря, то есть где угадывание
    /// даёт «душей» вместо «душой» или «ложи» вместо «ложи». Такие названия
    /// остаются в именительном -- лучше, чем неправильная форма.
    ///
    /// Род главного слова на -ь из окончания не выводится (вещь -- ж.р.,
    /// корабль -- м.р.), поэтому в P1 он берётся у прилагательного: если
    /// определение женское, то и «власть», и «негибкость» склоняются как
    /// женский род. В P2 прилагательного нет, поэтому глава на -ь просто не
    /// склоняется.
    public static class PhraseAgreement
    {
        // После этих букв в окончании пишется -и/-е, а не -ы/-о.
        private const string Hush = "жшчщ";          // душа, вещь, плащ
        private const string HushLike = "жчшщц";     // чудовище, солнце, синица
        private const string VelarLike = "гкхжчшщ";  // книга, свежий
        private const string Velar = "кгх";          // русский, тихий

        // Мягкие основы множественного числа (-ям/-ями/-ях): кони, двери,
        // поля. После остальных букв -и в именительном -- орфография твёрдой
        // основы: предпосылки -> предпосылкам, книги -> книгам.
        private const string SoftPluralStem = "бвдзлмнпрстф";

        // Женский род на -ь с нерегулярной основой (ложь -> лжи, дочь ->
        // дочери). Продуктивное окончание -и/-ью здесь даёт мусор, поэтому
        // такие слова не склоняются вовсе.
        private static readonly HashSet<string> IrregularSoftFeminine = new HashSet<string>(StringComparer.Ordinal)
        {
            "ложь", "рожь", "любовь", "кровь", "бровь", "морковь",
            "церковь", "свекровь", "дочь", "мать",
        };

        /// <summary>
        /// Согласует название целиком. Возвращает false, если название не
        /// подходит ни под один шаблон -- тогда вызывающий оставляет его как
        /// есть (это отказ, а не промах).
        /// </summary>
        /// <param name="text">Название в именительном падеже.</param>
        /// <param name="caseCode">"gen"/"dat"/"acc"/"ins"/"prep".</param>
        /// <param name="animate">Одушевлённое: у мужского рода и множественного
        /// числа винительный совпадает с родительным.</param>
        /// <param name="genderHint">Пол сущности из её состояний, если
        /// известен. Используется только как проверка для главного слова на
        /// -ь: если игра считает «Власть» мужским родом, форма не выдаётся
        /// вовсе. У названий род сущности часто не совпадает с родом слова,
        /// поэтому переопределять он не может.</param>
        /// <param name="rules">Суффиксные правила пака: последний довод для
        /// главного слова, если продуктивные окончания отказались.</param>
        /// <param name="isNameParticle">Частица или титул («Миссис», «Сэр»):
        /// такое слово в позиции главного не склоняется.</param>
        /// <param name="form">Согласованная форма; при false -- null.</param>
        public static bool TryAgree(string text, string caseCode, bool animate, string genderHint,
            MorphRules rules, Func<string, bool> isNameParticle, out string form)
        {
            form = null;
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(caseCode) || caseCode == "nom") return false;

            if (TryAgreeTemplate(text, caseCode, animate, genderHint, rules, out form)) return true;
            form = null;
            if (TryAgreeHeadQualifier(text, caseCode, animate, rules, isNameParticle, out form)) return true;
            form = null;
            return false;
        }

        /// Шаблон P1: «прилагательное(и) + существительное» в именительном.
        private static bool TryAgreeTemplate(string text, string caseCode, bool animate, string genderHint,
            MorphRules rules, out string form)
        {
            form = null;
            var words = text.Split(' ');
            string tail = null;
            int count = words.Length;
            // Хвостовое число -- часть названия («Консервная банка 2000»,
            // «Титан 7»), но склоняется только словосочетание перед ним, само
            // число остаётся нетронутым.
            if (count > 1 && IsNumericToken(words[count - 1]))
            {
                tail = words[count - 1];
                count--;
            }
            if (count < 2 || count > 3) return false;
            for (int i = 0; i < count; i++)
                if (!IsTemplateWord(words[i])) return false;

            string head = words[count - 1];
            if (head.Length < 3) return false;
            // «ХЭЛ 0.009»: главное слово -- аббревиатура, падеж по ней не
            // выводится, название остаётся как есть.
            if (IsAbbreviationWord(head)) return false;
            // Само главное слово не должно выглядеть прилагательным: «Титановый
            // белый», «Будущее совершенное» -- это не словосочетания, а два
            // определения, и падеж у них не выводится. Исключение -- адъективное
            // -ой: «Звёздный часовой» склоняется как прилагательное («Звёздного
            // часового»), это предсказуемо.
            if (LooksLikeAdjective(head) && !IsAdjectivalNoun(head)) return false;
            // Беглая гласная: новичок -> новичка, замок -> замка; без словаря
            // получилось бы «новичка» наугад верно, а «замка» уже нет.
            if (head.EndsWith("чок", StringComparison.Ordinal) || head.EndsWith("ёк", StringComparison.Ordinal)) return false;
            // Два определения и главное на -ия: «Крутая кривая обучения» --
            // первое слово в родительном стало бы главным.
            if (count == 3 && head.EndsWith("ия", StringComparison.Ordinal)) return false;

            var forms = new List<string>(count);
            string modifierGender = null;
            bool hasParticiple = false;
            for (int i = 0; i < count - 1; i++)
            {
                string word = words[i];
                if (!HasAdjectiveEnding(word)) return false;
                if (LooksLikeParticiple(word)) hasParticiple = true;
                string gender;
                string declined;
                // assumeAdjective: слово стоит перед существительным, значит -ой
                // у него адъективное («Большой курьер»), а не «герой».
                if (!NounFallback.TryDeclineAdjective(word, caseCode, animate, true, out gender, out declined)) return false;
                if (modifierGender != null && modifierGender != gender) return false;
                modifierGender = gender;
                forms.Add(declined);
            }
            // Причастие перед главным на -ов/-ев: «Избегающий конфликтов» --
            // «конфликтов» это родительный множественного, а не именительный.
            if (hasParticiple && (head.EndsWith("ов", StringComparison.Ordinal) || head.EndsWith("ев", StringComparison.Ordinal))) return false;

            int number;
            string headGender;
            InferHead(head, out number, out headGender);
            if (modifierGender == "pl")
            {
                // Множественное число определения требует множественного числа
                // главного: -ы/-и бесспорны, -а/-я неоднозначны (шкура/глаза),
                // поэтому при множественном определении считаем их множественным.
                bool ambiguous = head.EndsWith("а", StringComparison.Ordinal) || head.EndsWith("я", StringComparison.Ordinal);
                if (number != 2 && !ambiguous) return false;
                number = 2;
            }
            else
            {
                if (number == 2) return false;
                if (headGender == null)
                {
                    // Глава на -ь: род берём у прилагательного.
                    headGender = modifierGender;
                    if (genderHint != null && headGender != genderHint) return false;
                }
                else if (headGender != modifierGender) return false;
            }

            string headForm;
            if (number == 2)
            {
                if (!DeclinePlural(head, caseCode, animate, out headForm)) return false;
            }
            else if (!DeclineHead(head, headGender, caseCode, animate, rules, out headForm)) return false;
            forms.Add(headForm);
            form = string.Join(" ", forms);
            if (tail != null) form = form + " " + tail;
            return true;
        }

        /// Шаблон P2: существительное в именительном + уточнение в родительном,
        /// которое не согласуется: «Горизонт Проксимы», «Навигатор туманностей»,
        /// «Слуга Сатурна». Склоняется только первое слово.
        private static bool TryAgreeHeadQualifier(string text, string caseCode, bool animate,
            MorphRules rules, Func<string, bool> isNameParticle, out string form)
        {
            form = null;
            var words = text.Split(' ');
            if (words.Length != 2) return false;
            if (!IsTemplateWord(words[0]) || !IsTemplateWord(words[1])) return false;

            string head = words[0];
            string qualifier = words[1];
            if (head.Length < 3 || qualifier.Length < 3) return false;
            if (LooksLikeAdjective(head) && !IsAdjectivalNoun(head)) return false;
            if (isNameParticle != null && isNameParticle(head)) return false;

            var last = head[head.Length - 1];
            // Слова на -о/-у/-ю обычно неизменяемые (пальто, кенгуру), на -мя --
            // разносклоняемые (время, имя), на -ся/-ть -- глаголы («Требуется»,
            // «Кто знает»), на -ния -- родительный от -ние («Приближения»).
            if (last == 'о' || last == 'у' || last == 'ю') return false;
            // -е в конце -- это средний род только у -ие и у основ на шипящую
            // («училище», «кладбище»); иначе это, скорее всего, неизменяемое
            // слово или форма глагола.
            if (last == 'е' && !head.EndsWith("ие", StringComparison.Ordinal)
                && !(head.Length >= 3 && HushLike.IndexOf(head[head.Length - 2]) >= 0)) return false;
            if (head.EndsWith("ся", StringComparison.Ordinal) || head.EndsWith("ть", StringComparison.Ordinal)) return false;
            if (head.EndsWith("мя", StringComparison.Ordinal)) return false;
            if (head.EndsWith("ния", StringComparison.Ordinal)) return false;
            // Глава на -ь: род неизвестен, без прилагательного его не угадать.
            if (last == 'ь') return false;
            // Множественное число уточнения не говорит о числе главы, а
            // родительный множественного мы не выдаём.
            if (last == 'ы' || last == 'и') return false;

            if (!IsGenitiveQualifier(qualifier, head)) return false;

            string gender = last == 'а' || last == 'я' ? "f" : (last == 'е' ? "n" : "m");
            if (caseCode == "acc" && !animate)
            {
                // Неодушевлённый винительный совпадает с именительным.
                form = head + " " + qualifier;
                return true;
            }
            string headForm;
            if (!DeclineHead(head, gender, caseCode, animate, rules, out headForm)) return false;
            form = headForm + " " + qualifier;
            return true;
        }

        /// Склонение главного слова шаблона P1/P2 (единственное число).
        private static bool DeclineHead(string head, string gender, string caseCode, bool animate,
            MorphRules rules, out string form)
        {
            form = head;
            var last = head[head.Length - 1];

            if (caseCode == "acc")
            {
                // Средний род и женский на -ь в винительном совпадают с именительным.
                if (gender == "n") return true;
                if (gender == "f")
                {
                    if (last == 'ь') return true;
                    form = head.Substring(0, head.Length - 1) + (last == 'я' ? "ю" : "у");
                    return true;
                }
                if (!animate) return true;   // м.р., неодушевлённое
                caseCode = "gen";            // м.р., одушевлённое: acc = gen (D-09)
            }

            // Прилагательное в роли существительного (часовой, постовой): это
            // не «герой», окончание адъективное.
            if (IsAdjectivalNoun(head))
            {
                string adjectiveGender;
                return NounFallback.TryDeclineAdjective(head, caseCode, animate, false, out adjectiveGender, out form);
            }

            if (gender == "f" && last == 'ь')
            {
                if (IrregularSoftFeminine.Contains(head)) return false;
                string stem = head.Substring(0, head.Length - 1);
                form = caseCode == "ins" ? stem + "ью" : stem + "и";
                return true;
            }

            if (gender == "f" && caseCode == "ins")
            {
                // Творительный женского рода после шипящей зависит от ударения:
                // душой, но крышей; госпожой, но продажей. Данных об ударении
                // нет, поэтому такое название остаётся в именительном.
                string stem = head.Substring(0, head.Length - 1);
                if (stem.Length > 0 && Hush.IndexOf(stem[stem.Length - 1]) >= 0) return false;
            }

            if (NounFallback.TryDeclineNoun(head, caseCode, animate, gender, out form)) return true;
            // Суффиксные правила пака -- страховка для основ, которых нет в
            // продуктивных окончаниях. Род передаём известный: у него приоритет
            // над собственной догадкой правила.
            if (rules != null && rules.TryDecline(head, caseCode, animate, gender, false, out form)) return true;
            form = head;
            return false;
        }

        /// Склонение главного слова во множественном числе.
        private static bool DeclinePlural(string head, string caseCode, bool animate, out string form)
        {
            form = null;
            // Родительный множественного (-ов/-ей/нулевое) по окончанию не
            // выводится: «глаз» и «глазов» отличить нельзя без словаря, а
            // винительный одушевлённого равен родительному. Отказ.
            if (caseCode == "gen") return false;
            if (caseCode == "acc")
            {
                if (animate) return false;
                form = head;
                return true;
            }

            var last = head[head.Length - 1];
            string stem = head.Substring(0, head.Length - 1);
            bool soft = last == 'я' || (last == 'и' && stem.Length > 0 && SoftPluralStem.IndexOf(stem[stem.Length - 1]) >= 0);
            switch (caseCode)
            {
                case "dat": form = stem + (soft ? "ям" : "ам"); return true;
                case "ins": form = stem + (soft ? "ями" : "ами"); return true;
                case "prep": form = stem + (soft ? "ях" : "ах"); return true;
                default: return false;
            }
        }

        /// Род и число главного слова по окончанию. gender == null -- основа на
        /// -ь, род из окончания не выводится.
        private static void InferHead(string head, out int number, out string gender)
        {
            number = 1;
            gender = null;
            var last = head[head.Length - 1];
            if (last == 'ы' || last == 'и') { number = 2; return; }
            if (last == 'а' || last == 'я') { gender = "f"; return; }
            // «жильё», «бельё»: -ё это средний род, как -о.
            if (last == 'о' || last == 'е' || last == 'ё') { gender = "n"; return; }
            if (last == 'ь') return;
            // Согласная и -й: «выстрел», «страж», «герой».
            if (last == 'й' || "бвгджзклмнпрстфхцчшщ".IndexOf(last) >= 0) gender = "m";
        }

        /// Хвостовое число названия: «2000», «0.009», «7». Не склоняется.
        private static bool IsNumericToken(string word)
        {
            if (string.IsNullOrEmpty(word)) return false;
            bool digit = false;
            for (int i = 0; i < word.Length; i++)
            {
                char c = word[i];
                if (c >= '0' && c <= '9') { digit = true; continue; }
                if (c == '.' || c == '-') continue;
                return false;
            }
            return digit;
        }

        /// Аббревиатура («ХЭЛ», «ИИ», «ИТ»): короткое слово целиком из заглавных.
        /// Падеж по аббревиатуре не выводится, поэтому название с ней в позиции
        /// главного слова не склоняется.
        private static bool IsAbbreviationWord(string word)
        {
            if (word.Length < 2 || word.Length > 4) return false;
            for (int i = 0; i < word.Length; i++)
                if (!char.IsUpper(word[i])) return false;
            return true;
        }

        /// Слово шаблона: только кириллица, без цифр, латиницы, дефисов и
        /// знаков. «ХЭЛ 0.009», «Мк II», «Не тону -- машу» отсекаются здесь.
        private static bool IsTemplateWord(string word)
        {
            if (string.IsNullOrEmpty(word) || word.Length < 2) return false;
            for (int i = 0; i < word.Length; i++)
            {
                var c = word[i];
                if ((c >= 'А' && c <= 'я') || c == 'ё' || c == 'Ё') continue;
                return false;
            }
            return true;
        }

        /// Окончание прилагательного в именительном: -ый/-ий/-ой/-ая/-яя/-ое/
        /// -ее/-ые. «-ие» здесь СОЗНАТЕЛЬНО нет: оно омонимично существительным
        /// среднего рода (состояние, решение, здание), и как только шаблон
        /// принимал «Состояние гонки» за определение, выходило «Состояним
        /// гонкам». Такие названия ведёт шаблон P2.
        private static bool HasAdjectiveEnding(string word)
        {
            return word.EndsWith("ый", StringComparison.Ordinal) || word.EndsWith("ий", StringComparison.Ordinal)
                || word.EndsWith("ой", StringComparison.Ordinal) || word.EndsWith("ая", StringComparison.Ordinal)
                || word.EndsWith("яя", StringComparison.Ordinal) || word.EndsWith("ое", StringComparison.Ordinal)
                || word.EndsWith("ее", StringComparison.Ordinal) || word.EndsWith("ые", StringComparison.Ordinal);
        }

        /// Главное слово выглядит прилагательным: «Титановый белый», «Будущее
        /// совершенное». -ой -- только адъективный (-овой/-евой), иначе это
        /// «герой», «покой». «-ие» здесь нет: это существительное среднего рода
        /// («Полное утешение» -- нормальное словосочетание).
        private static bool LooksLikeAdjective(string word)
        {
            if (word.EndsWith("ый", StringComparison.Ordinal) || word.EndsWith("ий", StringComparison.Ordinal)) return true;
            if (word.EndsWith("ая", StringComparison.Ordinal) || word.EndsWith("яя", StringComparison.Ordinal)) return true;
            if (word.EndsWith("ое", StringComparison.Ordinal) || word.EndsWith("ее", StringComparison.Ordinal)) return true;
            if (word.EndsWith("ые", StringComparison.Ordinal)) return true;
            return IsAdjectivalNoun(word);
        }

        /// Адъективное -ой: часовой, постовой, передовой (-овой/-евой).
        private static bool IsAdjectivalNoun(string word)
        {
            return (word.EndsWith("овой", StringComparison.Ordinal) || word.EndsWith("евой", StringComparison.Ordinal))
                && word.Length > 5;
        }

        /// Причастие в именительном: -ющий, -вший, -нный, -тый.
        private static bool LooksLikeParticiple(string word)
        {
            return word.EndsWith("ющий", StringComparison.Ordinal) || word.EndsWith("вший", StringComparison.Ordinal)
                || word.EndsWith("нный", StringComparison.Ordinal) || word.EndsWith("тый", StringComparison.Ordinal);
        }

        /// Уточнение в родительном падеже без предлога: «Проксимы», «туманностей»,
        /// «одежды», «измерения». Строчное слово на -а/-я в этой позиции чаще
        /// именительный («Теория верна»), поэтому берём только -ы/-и/-ей/-ов/-ев
        /// и -ия; имя собственное с заглавной допускает ещё -а/-я.
        private static bool IsGenitiveQualifier(string word, string head)
        {
            if (word.EndsWith("ья", StringComparison.Ordinal)) return false;   // Десница Божья
            if (word.EndsWith("я", StringComparison.Ordinal))
            {
                // «измерения», «туманности» -- родительный; «змея», «Божья» -- нет.
                if (word.EndsWith("ия", StringComparison.Ordinal)) return true;
                return char.IsUpper(word[0]);
            }
            if (word.EndsWith("а", StringComparison.Ordinal))
            {
                if (char.IsUpper(word[0])) return true;
                // Строчное -а -- это родительный зависимого существительного
                // («Разум монолита», «Экстаз золота»), но после главы женского
                // рода то же окончание чаще краткое прилагательное («Теория
                // верна»), а такие названия -- предложения, не словосочетания.
                var hlast = head[head.Length - 1];
                return hlast != 'а' && hlast != 'я';
            }
            return word.EndsWith("ы", StringComparison.Ordinal) || word.EndsWith("и", StringComparison.Ordinal)
                || word.EndsWith("ей", StringComparison.Ordinal) || word.EndsWith("ой", StringComparison.Ordinal)
                || word.EndsWith("ов", StringComparison.Ordinal) || word.EndsWith("ев", StringComparison.Ordinal);
        }
    }
}
