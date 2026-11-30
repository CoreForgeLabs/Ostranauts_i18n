using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OstraI18n.Core
{
    /// Суффиксный движок склонения (Task 6.3, план Р2 слой B). Фолбэк для
    /// strName вне таблицы named_forms.json: процедурные имена, будущий
    /// контент модов, любые именованные сущности вне condowners. Не
    /// морфологический анализатор -- упорядоченный список правил
    /// "окончание -> суффиксы по падежам", данные из morph_rules.json.
    /// Языково-нейтрален: сам класс не знает, что правила русские -- он
    /// просто применяет regex+суффикс, которые ему передали данные.
    public class MorphRules
    {
        private class Rule
        {
            public Regex Pattern;
            public int Strip;
            // Род из правила (m/f/n) -- нужен, чтобы отличить склоняемое мужское
            // имя от не склоняющейся женской фамилии на согласную (D-09).
            public string Gender;
            public Dictionary<string, string> Suffix;
            // Имя собственное: у фамилий на -е/-и/-о/-у/-э/-ю падежей нет
            // (Спенсер Лове, Гюго, Шоу, Верди), а у нарицательных те же
            // окончания склоняются (море -> морю). Поэтому правило может
            // действовать только в контексте имени собственного.
            public bool Indeclinable;
            public bool ProperOnly;
        }

        public static readonly MorphRules Empty = new MorphRules(new List<Rule>());

        private readonly List<Rule> _rules;

        private MorphRules(List<Rule> rules)
        {
            _rules = rules;
        }

        /// Битый/отсутствующий файл правил не роняет резолвер -- деградирует
        /// до пустого набора правил (TryDecline всегда возвращает false),
        /// тот же принцип отказоустойчивости, что и в PackLoader.
        public static MorphRules Load(string path)
        {
            var rules = new List<Rule>();
            if (File.Exists(path))
            {
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(path));
                    if (doc.RootElement.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var item in doc.RootElement.EnumerateArray())
                            AddRule(rules, item);
                    }
                }
                catch (Exception)
                {
                    // Малформед morph_rules.json -- фолбэк на пустой набор правил,
                    // а не исключение наверх (TokenResolver в этом случае просто
                    // всегда уходит в C-фолбэк с инкрементом счётчика промахов).
                }
            }
            return new MorphRules(rules);
        }

        private static void AddRule(List<Rule> rules, JsonElement item)
        {
            if (item.ValueKind != JsonValueKind.Object) return;
            if (!item.TryGetProperty("match", out var m) || m.ValueKind != JsonValueKind.String) return;

            var rule = new Rule
            {
                Pattern = new Regex(m.GetString()),
                Strip = item.TryGetProperty("strip", out var s) && s.ValueKind == JsonValueKind.Number ? s.GetInt32() : 0,
                Gender = item.TryGetProperty("gender", out var g) && g.ValueKind == JsonValueKind.String ? g.GetString() : null,
                Indeclinable = item.TryGetProperty("indeclinable", out var ind) && ind.ValueKind == JsonValueKind.True,
                ProperOnly = item.TryGetProperty("proper", out var pr) && pr.ValueKind == JsonValueKind.True,
                Suffix = new Dictionary<string, string>(StringComparer.Ordinal),
            };
            if (item.TryGetProperty("suffix", out var suf) && suf.ValueKind == JsonValueKind.Object)
                foreach (var f in suf.EnumerateObject())
                    if (f.Value.ValueKind == JsonValueKind.String)
                        rule.Suffix[f.Name] = f.Value.GetString();
            rules.Add(rule);
        }

        /// Первое сработавшее правило по порядку списка побеждает. Правило
        /// сработало, если его паттерн matches слово И у него есть суффикс
        /// для запрошенного падежа. result = усечённое на Strip символов
        /// слово + суффикс. Возвращает false (result == исходное слово), если
        /// ни одно правило не подошло -- вызывающий (TokenResolver) в этом
        /// случае уходит в конечный фолбэк C.
        public bool TryDecline(string word, string caseCode, out string result)
        {
            return TryDecline(word, caseCode, false, null, out result);
        }

        /// Склонение с учётом одушевлённости и пола сущности (D-09).
        ///
        /// Два реальных случая русского языка, которых суффиксный движок сам по
        /// себе не знает:
        ///   * одушевлённое мужского рода в винительном падеже получает форму
        ///     родительного: "вижу Вен Фана", а не "вижу Вен Фан". Признак --
        ///     правило даёт acc == nom (то есть трактует слово как
        ///     неодушевлённое, см. catch-all в morph_rules.json);
        ///   * женское имя/фамилия на согласную (иностранное) НЕ склоняется:
        ///     "увидел Келли Хурлей", а не "Келли Хурлея". Признак -- правило
        ///     мужского рода, а сущность женского.
        ///
        /// Оба случая возвращают true (слово обработано), поэтому не портят
        /// MissCount резолвера -- это не промах, а решение.
        public bool TryDecline(string word, string caseCode, bool animate, string entityGender, out string result)
        {
            return TryDecline(word, caseCode, animate, entityGender, false, out result);
        }

        /// <param name="properName">Слово -- имя собственное (имя/фамилия NPC).
        /// Включает правила, помеченные в morph_rules.json как "proper": true.</param>
        public bool TryDecline(string word, string caseCode, bool animate, string entityGender, bool properName, out string result)
        {
            result = word;
            if (string.IsNullOrEmpty(word) || string.IsNullOrEmpty(caseCode)) return false;

            // Имя собственное отличается от нарицательного не только флагом
            // вызывающего, но и написанием: правила "proper"/"indeclinable"
            // в morph_rules.json описывают ФАМИЛИИ (Спенсер Лове, Гюго, Шоу) и
            // действуют только на слово с заглавной буквы. Без этой проверки
            // properName=true (приходит от animate -- люди и роботы) морозил и
            // нарицательные: «море» в дательном оставалось «море» вместо
            // «морю», «окно» -- «окно» вместо «окну» (дефект D).
            bool capitalized = char.IsUpper(word[0]);

            foreach (var rule in _rules)
            {
                if (rule.Strip > word.Length) continue;
                if (!rule.Pattern.IsMatch(word)) continue;
                // Несклоняемое/собственное правило -- только для слова с
                // заглавной первой буквы: нарицательное склоняется обычным
                // правилом ниже.
                if ((rule.ProperOnly || rule.Indeclinable) && !capitalized) continue;
                if (rule.ProperOnly && !properName) continue;

                // Несклоняемое имя собственное: форма есть и равна исходному слову,
                // поэтому это не промах резолвера -- MissCount не растёт.
                if (rule.Indeclinable) return true;

                if (!rule.Suffix.ContainsKey(caseCode)) continue;

                // Женское имя/фамилия на согласную/й -- не склоняем вообще.
                if (entityGender == "f" && rule.Gender == "m" && caseCode != "nom")
                    return true;

                var key = caseCode;
                if (animate && rule.Gender == "m" && caseCode == "acc"
                    && rule.Suffix.TryGetValue("acc", out var accForm)
                    && rule.Suffix.TryGetValue("nom", out var nomForm)
                    && accForm == nomForm
                    && rule.Suffix.ContainsKey("gen"))
                {
                    key = "gen";
                }

                if (!rule.Suffix.TryGetValue(key, out var suffix)) continue;
                result = word.Substring(0, word.Length - rule.Strip) + suffix;
                return true;
            }
            return false;
        }
    }
}
