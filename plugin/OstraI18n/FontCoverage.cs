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

            bool mixed = false;
            for (int i = 0; i < text.Length; i++)
            {
                if (gaps.Contains(text[i])) { mixed = true; break; }
            }
            if (!mixed) return;

            var target = FontFor(current, t.fontStyle);
            if (target == null) return;
            _busy = true;
            try { t.font = target; Swapped++; }
            finally { _busy = false; }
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
