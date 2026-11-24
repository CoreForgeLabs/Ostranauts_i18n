using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using TMPro;

namespace OstraI18n
{
    // Проблема: игровые TMP-шрифты собраны как СТАТИЧЕСКИЕ атласы, и кириллица в них
    // покрыта частично (MuseoModerno-SemiBold - 41 символ из 66, Jura-Bold - 25,
    // NotoSansSC - 28, robotocondensed - 50). TMP добирает недостающие буквы из цепочки
    // fallback по ОДНОМУ глифу, поэтому слово выходило собранным из двух разных гарнитур
    // и разной толщины ("какие-то буквы жирные, какие-то нет").
    //
    // Решение: если шрифт текста не покрывает хотя бы один символ строки, весь текст
    // переводится на шрифт языкового пака (обычный или жирный - по весу исходного).
    // Полные шрифты не трогаем: там подмены нет и внешний вид игры сохраняется.
    internal static class FontCoverage
    {
        private const string Ru = "АБВГДЕЁЖЗИЙКЛМНОПРСТУФХЦЧШЩЪЫЬЭЮЯабвгдеёжзийклмнопрстуфхцчшщъыьэюя";

        private static readonly Dictionary<string, HashSet<char>> _gaps = new Dictionary<string, HashSet<char>>(StringComparer.Ordinal);
        private static bool _busy;

        public static int Swapped;

        public static void Init(Harmony harmony)
        {
            if (harmony == null) return;
            var postfix = new HarmonyMethod(typeof(FontCoverage).GetMethod(nameof(Postfix), BindingFlags.Static | BindingFlags.NonPublic));
            try
            {
                var setText = AccessTools.Method(typeof(TMP_Text), "SetText", new[] { typeof(string), typeof(bool) });
                if (setText != null) harmony.Patch(setText, postfix: postfix);
                var textSetter = AccessTools.PropertySetter(typeof(TMP_Text), "text");
                if (textSetter != null) harmony.Patch(textSetter, postfix: postfix);
                Plugin.Log.LogInfo("[i18n] font coverage patch: SetText=" + (setText != null) + ", text=" + (textSetter != null));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[i18n] font coverage patch failed: " + ex.Message);
            }
        }

        private static void Postfix(TMP_Text __instance)
        {
            if (_busy) return;
            try { Apply(__instance); } catch { }
        }

        // Множество кириллических символов, которых нет в атласе шрифта.
        // null означает "шрифт динамический, глифы добирает сам" - такие не трогаем.
        internal static HashSet<char> GapsFor(TMP_FontAsset fa)
        {
            if (fa == null) return null;
            if (_gaps.TryGetValue(fa.name, out var cached)) return cached;

            HashSet<char> gaps = null;
            if (fa.atlasPopulationMode == AtlasPopulationMode.Static)
            {
                gaps = new HashSet<char>();
                foreach (var ch in Ru)
                {
                    bool ok;
                    try { ok = fa.HasCharacter(ch); } catch { ok = true; }
                    if (!ok) gaps.Add(ch);
                }
            }
            if (gaps != null && gaps.Count > 0)
            {
                try
                {
                    var missing = new string(new List<char>(gaps).ToArray());
                    Plugin.Log.LogInfo("[i18n] font '" + fa.name + "': кириллицы " + (Ru.Length - gaps.Count)
                        + "/" + Ru.Length + ", нет: " + missing);
                }
                catch { }
            }
            _gaps[fa.name] = gaps;
            return gaps;
        }

        internal static void Apply(TMP_Text t)
        {
            var ours = FontManager.ActiveFontAsset;
            if (t == null || ours == null) return;

            var current = t.font;
            if (current == null || current == ours) return;

            var gaps = GapsFor(current);
            if (gaps == null || gaps.Count == 0) return;

            var text = t.text;
            if (string.IsNullOrEmpty(text)) return;

            // Гарантия "никаких уродливых fallback больше": сообщаем в лог каждый
            // символ, которого нет в шрифте пака. Такой символ TMP доберёт из
            // чужой гарнитуры по одному глифу - это и есть та самая "одна буква
            // не тем шрифтом". Раньше это было невидимо.
            ReportMissing(ours, text);

            // Было: подменяем шрифт, только если в строке есть САМ пропущенный
            // символ. Этого мало: в статический атлас часть кириллицы попала ещё
            // на этапе сборки -- из чужой гарнитуры цепочки fallback (у MuseoModerno,
            // Jura, robotocondensed покрытие 25-50 из 66). Для такой буквы HasCharacter
            // отвечает "есть", FontCoverage её пропускает, и слово снова собирается
            // из двух гарнитур -- вплоть до одной буквы ("З" в заголовке).
            // Поэтому: если шрифт вообще неполон по кириллице, ВЕСЬ русский текст
            // уходит на шрифт пака. Полные шрифты (Noto) по-прежнему не трогаем.
            bool cyrillic = false;
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if ((ch >= 'А' && ch <= 'я') || ch == 'ё' || ch == 'Ё') { cyrillic = true; break; }
            }
            if (!cyrillic) return;

            var target = FontFor(current, t.fontStyle);
            if (target == null) return;
            _busy = true;
            try { t.font = target; Swapped++; }
            finally { _busy = false; }
        }

        private static readonly HashSet<char> _reportedMissing = new HashSet<char>();

        // Диагностика: каких символов строки нет в шрифте пака (их отрисует fallback).
        internal static void ReportMissing(TMP_FontAsset ours, string text)
        {
            if (ours == null || string.IsNullOrEmpty(text)) return;
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (ch < 0x20 || ch == '\u00A0' || ch == '\u200B' || ch == '\uFEFF' || ch == '\u241E') continue;
                bool ok;
                // Шрифт пака - ДИНАМИЧЕСКИЙ: HasCharacter без tryAddCharacter смотрит только
                // уже закешированные глифы и врёт "нет" для Ч, Щ, цифр и т.д. Поэтому
                // просим TMP добавить глиф из исходного TTF и смотрим результат.
                try { ok = ours.HasCharacter(ch, false, true); } catch { continue; }
                if (ok) continue;
                if (!_reportedMissing.Add(ch)) continue;
                string sample = text.Length > 60 ? text.Substring(0, 60) + "..." : text;
                Plugin.Log.LogWarning("[i18n] глифа нет в шрифте пака: '" + ch + "' (U+" + ((int)ch).ToString("X4")
                    + "), текст: " + sample);
            }
        }

        private static TMP_FontAsset FontFor(TMP_FontAsset original, FontStyles style)
        {
            var bold = FontManager.BoldFontAsset;
            if (bold == null) return FontManager.ActiveFontAsset;

            if ((style & FontStyles.Bold) != 0) return bold;

            // Игровые шрифты помечают жирность по-разному: "robotocondensedb" (суффикс b),
            // "Jura-Bold", "MuseoModerno-SemiBold", "KodeMono-...". Одного поиска "bold"
            // мало - без суффикса b жирный текст уезжал в обычный вес.
            var n = (original.name ?? string.Empty).ToLowerInvariant();
            bool isBold = n.Contains("bold") || n.Contains("black") || n.Contains("heavy") || n.Contains("semibold")
                          || System.Text.RegularExpressions.Regex.IsMatch(n, @"[a-z]b(\s|$)");
            return isBold ? bold : FontManager.ActiveFontAsset;
        }
    }
}
