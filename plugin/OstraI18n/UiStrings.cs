using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using HarmonyLib;
using TMPro;

namespace OstraI18n
{
    // Игра пишет часть интерфейса не через DataHandler.GetString, а прямо в коде:
    // заголовки и описания целей, туториальные подсказки, строки будильников,
    // подписи в окне карьеры и списках. Ключа в таблице строк у такого текста нет,
    // поэтому GetString его не находит и подпись остаётся английской (пример из
    // игры: цель "Payments Due" и её описание про Cash UI).
    //
    // Переводим на входе в надпись: SetText и set_text -- единственные двери,
    // через которые текст попадает в TMP. Три уровня:
    //   1. точное совпадение -- pack.json -> "uiText";
    //   2. начало/конец строки -- ключи с пробелом по краю ("Room size: ");
    //   3. строка с переменной частью -- шаблоны _patterns (обозначение клавиши).
    // Всё, что осталось английским, уходит в дамп как UI_TEXT: без этого такие
    // утечки не видны ни в одном отчёте.
    internal static class UiStrings
    {
        // Шаблоны строк с переменной частью. Нумерованные группы {0}, {1}...
        // подставляются по порядку.
        private static readonly string[,] _patterns =
        {
            { @"^Press the ""(.+?)"" key to open the zones menu$", "Нажмите «{0}», чтобы открыть меню зон" },
            { @"^Press the ""(.+?)"" key to cycle to the next crew member\.$", "Нажмите «{0}», чтобы переключиться на следующего члена экипажа" },
            { @"^Estimated value: \$(.+)$", "Оценочная стоимость: ${0}" },
            { @"^Room size: (.+)$", "Размер помещения: {0}" },
            { @"^Displaying (\d+) of (\d+)$", "Показано {0} из {1}" },
            // Подсказки на экране загрузки: игра пишет заголовок и тело одним
            // текстом с переводами строк, поэтому тело ловим через [\s\S].
            { @"^Gameplay Tip:\n\n([\s\S]*)$", "Совет:\n\n{0}" },
            { @"^Lore Snippet:\n\n([\s\S]*)$", "Фрагмент лора:\n\n{0}" },
            { @"^Community Tip:\n\n([\s\S]*)$", "Совет сообщества:\n\n{0}" },
        };

        private static readonly Dictionary<string, string> _cache = new Dictionary<string, string>(StringComparer.Ordinal);

        // Ключи с пробелом по краю ("Room size: ") -- это не целые подписи, а
        // начало или конец склейки: игра пишет .text = "Room size: " + n.
        // Поэтому такие ключи применяются к началу и к концу строки.
        private static KeyValuePair<string, string>[] _frags;

        // Скомпилированные шаблоны uiTemplates: ключ с {G} -> регулярка с группой.
        private static List<KeyValuePair<Regex, string>> _tpls;

        public static void Init(Harmony harmony)
        {
            if (harmony == null) return;
            var prefix = new HarmonyMethod(typeof(UiStrings).GetMethod(nameof(Prefix), BindingFlags.Static | BindingFlags.NonPublic));
            try
            {
                var setText = AccessTools.Method(typeof(TMP_Text), "SetText", new[] { typeof(string), typeof(bool) });
                if (setText != null) harmony.Patch(setText, prefix: prefix);
                var textSetter = AccessTools.PropertySetter(typeof(TMP_Text), "text");
                if (textSetter != null) harmony.Patch(textSetter, prefix: prefix);
                Plugin.Log.LogInfo("[i18n] ui text patch: SetText=" + (setText != null) + ", text=" + (textSetter != null));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[i18n] ui text patch failed: " + ex.Message);
            }
            // Сроки в киосках заданий, ETA, время в пути и питание игра собирает
            // MathUtils.GetDurationFromS в виде "2h 15m 4s". Буквы единиц в коде
            // зашиты по-английски и в длинную карточку заказа идут уже готовыми,
            // поэтому переводим результат здесь, до того как его увидит UI.
            try
            {
                var duration = AccessTools.Method(typeof(MathUtils), "GetDurationFromS");
                if (duration != null)
                {
                    var durationPostfix = new HarmonyMethod(typeof(UiStrings).GetMethod(nameof(DurationPostfix), BindingFlags.Static | BindingFlags.NonPublic));
                    harmony.Patch(duration, postfix: durationPostfix);
                }
                Plugin.Log.LogInfo("[i18n] duration patch: " + (duration != null));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[i18n] duration patch failed: " + ex.Message);
            }
        }

        private static readonly Regex DurationPart = new Regex(@"([0-9]+)([ydhms])", RegexOptions.Compiled);

        // Завершающий пробел в исходнике остаётся снаружи совпадения: сохраняем
        // и его, и пробелы после последней единицы, на которые опирается GUIJobs.
        private static void DurationPostfix(ref string __result)
        {
            try
            {
                if (string.IsNullOrEmpty(__result)) return;
                __result = DurationPart.Replace(__result, delegate(Match m)
                {
                    string unit;
                    switch (m.Groups[2].Value)
                    {
                        case "y": unit = "г"; break;
                        case "d": unit = "дн"; break;
                        case "h": unit = "ч"; break;
                        case "m": unit = "мин"; break;
                        default: unit = "с"; break;
                    }
                    return m.Groups[1].Value + " " + unit;
                });
            }
            catch { }
        }

        // Третья дверь: текст, ЗАШИТЫЙ В ПРЕФАБ. Такие подписи не проходят ни
        // через SetText, ни через GetString -- они лежат в Unity-ассетах
        // (ресурсы на 50 МБ) и присваиваются компоненту при десериализации.
        // Именно так осталась английской подсказка «Blocked By Opposite:» в окне
        // карьеры. Ловим момент, когда компонент включился, и переводим его текст
        // тем же словарём; незнакомое пишем в дамп как PREFAB_TEXT.
        public static void InitPrefabText(Harmony harmony)
        {
            if (harmony == null) return;
            var postfix = new HarmonyMethod(typeof(UiStrings).GetMethod(nameof(OnEnablePostfix), BindingFlags.Static | BindingFlags.NonPublic));
            try
            {
                var tmpOnEnable = AccessTools.Method(typeof(TMP_Text), "OnEnable", Type.EmptyTypes);
                if (tmpOnEnable != null) harmony.Patch(tmpOnEnable, postfix: postfix);
                var uiOnEnable = AccessTools.Method(typeof(UnityEngine.UI.Text), "OnEnable", Type.EmptyTypes);
                if (uiOnEnable != null) harmony.Patch(uiOnEnable, postfix: postfix);
                Plugin.Log.LogInfo("[i18n] prefab text patch: TMP=" + (tmpOnEnable != null) + ", UIText=" + (uiOnEnable != null));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[i18n] prefab text patch failed: " + ex.Message);
            }
        }

        private static void OnEnablePostfix(object __instance)
        {
            try
            {
                var tmp = __instance as TMP_Text;
                if (tmp != null)
                {
                    string raw = tmp.text;
                    if (!string.IsNullOrEmpty(raw))
                    {
                        string ru = Translate(raw);
                        if (!string.ReferenceEquals(ru, raw) && ru != raw) tmp.text = ru;
                    }
                    // Текст, ЗАПЕЧЁННЫЙ в префабе по-русски, присваивания не получает,
                    // поэтому патч покрытия (на setter text) его не видит, и отдельные
                    // буквы рисует чужая гарнитура из цепочки fallback ("З" в заголовке).
                    FontCoverage.Apply(tmp);
                    return;
                }
                var txt = __instance as UnityEngine.UI.Text;
                if (txt != null)
                {
                    string raw = txt.text;
                    if (string.IsNullOrEmpty(raw)) return;
                    string ru = Translate(raw);
                    if (!string.ReferenceEquals(ru, raw) && ru != raw) txt.text = ru;
                }
            }
            catch { }
        }

        // Harmony передаёт первый аргумент метода под именем __0; ref позволяет
        // подменить текст до того, как TMP его разберёт.
        private static void Prefix(ref string __0)
        {
            try
            {
                if (string.IsNullOrEmpty(__0)) return;
                __0 = Translate(__0);
            }
            catch { }
        }

        internal static string Translate(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Length > 240) return s;
            string cached;
            if (_cache.TryGetValue(s, out cached)) return cached;
            string result = Resolve(s);
            if (_cache.Count < 4096) _cache[s] = result;
            return result;
        }

        private static string Resolve(string s)
        {
            string ru;
            if (LangPack.UiText.TryGetValue(s, out ru)) return ru;

            var tpls = Templates();
            for (int i = 0; i < tpls.Count; i++)
            {
                var m = tpls[i].Key.Match(s);
                if (!m.Success) continue;
                string res = tpls[i].Value;
                for (int g = 1; g < m.Groups.Count; g++)
                    res = res.Replace("{" + (g - 1) + "}", m.Groups[g].Value);
                return res;
            }

            if (_patterns.GetLength(0) > 0)
            {
                for (int i = 0; i < _patterns.GetLength(0); i++)
                {
                    var m = Regex.Match(s, _patterns[i, 0]);
                    if (!m.Success) continue;
                    string tpl = _patterns[i, 1];
                    for (int g = 1; g < m.Groups.Count; g++)
                        tpl = tpl.Replace("{" + (g - 1) + "}", m.Groups[g].Value);
                    return tpl;
                }
            }

            string cond = CondName(s);
            if (cond != null) return cond;

            var frags = Frags();
            for (int i = 0; i < frags.Length; i++)
            {
                string key = frags[i].Key;
                if (s.Length <= key.Length) continue;
                // Ключ с пробелами с ОБОИХ краёв (" Rep ", " total Mass: ") --
                // это вставка в середину готовой склейки, например "+4 Rep Titan".
                // Раньше для неё проверялись только начало и конец, и такая запись
                // из словаря не срабатывала никогда.
                if (char.IsWhiteSpace(key[0]) && char.IsWhiteSpace(key[key.Length - 1]))
                {
                    int at = s.IndexOf(key, StringComparison.Ordinal);
                    if (at > 0 && at + key.Length < s.Length)
                        return s.Substring(0, at) + frags[i].Value + s.Substring(at + key.Length);
                }
                if (s.StartsWith(key, StringComparison.Ordinal)) return frags[i].Value + s.Substring(key.Length);
                if (s.EndsWith(key, StringComparison.Ordinal)) return s.Substring(0, s.Length - key.Length) + frags[i].Value;
            }

            if (LooksEnglish(s)) I18n.RecordMixed("UI_TEXT", s);
            return s;
        }

        // Имя состояния, пришедшее готовым текстом. Подпись черты в подсказке
        // создания персонажа -- это "<b>Gregarious</b>": игра берёт имя не у
        // объекта, а из зашитой строки, поэтому оверлей контента до неё не достаёт.
        // Переводим по карте cond_names.json (EN -> RU), разметку сохраняем.
        private static string CondName(string s)
        {
            if (LangPack.CondNames.Count == 0) return null;
            string ru;
            string trimmed = s.Trim();
            if (LangPack.CondNames.TryGetValue(trimmed, out ru)) return s.Replace(trimmed, ru);
            string plain = Regex.Replace(s, "<[^>]*>", "").Trim();
            if (plain.Length < 3 || plain.Length == s.Trim().Length) return null;
            if (!LangPack.CondNames.TryGetValue(plain, out ru)) return null;
            return s.Replace(plain, ru);
        }

        private static List<KeyValuePair<Regex, string>> Templates()
        {
            if (_tpls != null) return _tpls;
            _tpls = new List<KeyValuePair<Regex, string>>();
            string wildcard = Regex.Escape("{G}");
            foreach (var kv in LangPack.UiTemplates)
            {
                try
                {
                    string pat = Regex.Escape(kv.Key).Replace(wildcard, "(.+?)");
                    _tpls.Add(new KeyValuePair<Regex, string>(new Regex("^" + pat + "$"), kv.Value));
                }
                catch { }
            }
            return _tpls;
        }

        private static KeyValuePair<string, string>[] Frags()
        {
            if (_frags != null) return _frags;
            var list = new List<KeyValuePair<string, string>>();
            foreach (var kv in LangPack.UiText)
            {
                string k = kv.Key;
                if (k == null || k.Length < 5) continue;
                bool lead = char.IsWhiteSpace(k[0]);
                bool trail = char.IsWhiteSpace(k[k.Length - 1]);
                if (!lead && !trail) continue;
                if (k.Trim().Length < 3) continue;
                list.Add(kv);
            }
            list.Sort((a, b) => b.Key.Length.CompareTo(a.Key.Length));
            _frags = list.ToArray();
            return _frags;
        }

        // Эвристика "это английский текст интерфейса", а не имя, число или тег:
        // минимум два латинских слова, кириллицы нет. Одиночные подписи (SOS, RCS)
        // не считаем -- это аббревиатуры, а не фразы.
        internal static bool LooksEnglish(string s)
        {
            if (s.Length < 8) return false;
            string plain = Regex.Replace(s, "<[^>]*>", " ");
            int latinWords = 0;
            int totalWords = 0;
            foreach (var raw in plain.Split(new[] { (char)32, (char)9, (char)10, (char)13 }, StringSplitOptions.RemoveEmptyEntries))
            {
                string w = raw.Trim(new[] { (char)46, (char)44, (char)58, (char)59, (char)33, (char)63, (char)41, (char)40, (char)34, (char)39, (char)45 });
                if (w.Length < 3) continue;
                totalWords++;
                bool cyr = false, latin = false, other = false;
                foreach (char c in w)
                {
                    if ((c >= (char)1040 && c <= (char)1103) || c == (char)1025 || c == (char)1105) cyr = true;
                    else if ((c >= (char)65 && c <= (char)90) || (c >= (char)97 && c <= (char)122)) latin = true;
                    else if (!char.IsDigit(c)) other = true;
                }
                if (cyr) return false;
                if (latin && !other) latinWords++;
            }
            return latinWords >= 2 && totalWords >= 2;
        }
    }
}
