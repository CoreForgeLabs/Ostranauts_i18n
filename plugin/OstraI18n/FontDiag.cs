using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using BepInEx;
using TMPro;
using UnityEngine;

namespace OstraI18n
{
    // Диагностика шрифтов: пишет в лог, какими TMP_FontAsset реально отрисован русский
    // текст и откуда берутся кириллические глифы. Нужна, чтобы отвечать на жалобы вида
    // "буквы разной толщины" фактами, а не догадками.
    //
    // Включается файлом BepInEx/plugins/i18n_fontdiag.flag (создать/удалить), поэтому
    // в обычном запуске молчит. Дамп делается три раза с интервалом, чтобы попасть и в
    // меню, и в загруженную игру.
    internal static class FontDiag
    {
        private static bool _enabled;
        private static bool _checkedFlag;
        private static float _next;
        private static int _dumps;
        private const int MaxDumps = 3;

        internal static void Tick()
        {
            if (_dumps >= MaxDumps) return;
            if (!_checkedFlag || _dumps == 0)
            {
                _checkedFlag = true;
                _enabled = File.Exists(Path.Combine(Paths.PluginPath, "i18n_fontdiag.flag"));
            }
            if (!_enabled) return;
            if (Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + 25f;
            _dumps++;
            try { Dump(_dumps); }
            catch (Exception ex) { Plugin.Log.LogWarning("[i18n] fontdiag failed: " + ex.Message); }
        }

        private static bool HasCyrillic(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c >= '\u0400' && c <= '\u04FF') return true;
            }
            return false;
        }

        private static void Dump(int pass)
        {
            var sb = new StringBuilder();
            sb.Append("[i18n] fontdiag #").Append(pass)
              .Append(" active=").Append(FontManager.ActiveFontAsset != null ? FontManager.ActiveFontAsset.name : "<none>");

            var def = TMP_Settings.defaultFontAsset;
            sb.Append(" default=").Append(def != null ? def.name : "<none>");
            var fb = TMP_Settings.fallbackFontAssets;
            sb.Append(" globalFallbacks=[");
            if (fb != null)
            {
                for (int i = 0; i < fb.Count; i++)
                {
                    if (i > 0) sb.Append(", ");
                    sb.Append(fb[i] != null ? fb[i].name : "<null>");
                }
            }
            sb.Append("]");
            Plugin.Log.LogInfo(sb.ToString());

            try { DumpZReport(pass > 1); } catch (Exception ex) { Plugin.Log.LogWarning("[i18n] fontdiag: отчёт по «З» не записан: " + ex.Message); }

            var all = Resources.FindObjectsOfTypeAll<TMP_Text>();
            var byFont = new Dictionary<string, int>(StringComparer.Ordinal);
            var sample = new Dictionary<string, string>(StringComparer.Ordinal);
            int cyrTexts = 0, total = 0;
            foreach (var t in all)
            {
                if (t == null) continue;
                if (!t.gameObject.scene.IsValid()) continue;   // skip prefab assets
                if (!t.isActiveAndEnabled) continue;
                total++;
                var txt = t.text;
                if (!HasCyrillic(txt)) continue;
                cyrTexts++;
                var fname = t.font != null ? t.font.name : "<null font>";
                byFont.TryGetValue(fname, out var n);
                byFont[fname] = n + 1;
                if (!sample.ContainsKey(fname))
                {
                    var flat = (txt ?? "").Replace("\n", " ");
                    if (flat.Length > 48) flat = flat.Substring(0, 48);
                    sample[fname] = flat;
                }
            }
            Plugin.Log.LogInfo("[i18n] fontdiag #" + pass + " TMP_Text активных=" + total + ", с кириллицей=" + cyrTexts
                + ", разных шрифтов=" + byFont.Count + ", подменено на шрифт пака=" + FontCoverage.Swapped);
            foreach (var kv in byFont.OrderByDescending(x => x.Value).Take(8))
            {
                var fa = FindFontAsset(kv.Key);
                string info = "";
                if (fa != null)
                {
                    const string RU = "АБВГДЕЁЖЗИЙКЛМНОПРСТУФХЦЧШЩЪЫЬЭЮЯабвгдеёжзийклмнопрстуфхцчшщъыьэюя";
                    var missing = new StringBuilder();
                    int have = 0;
                    if (fa.atlasPopulationMode == AtlasPopulationMode.Static)
                    {
                        foreach (var ch in RU)
                        {
                            bool ok = false;
                            try { ok = fa.HasCharacter(ch); } catch { }
                            if (ok) have++; else missing.Append(ch);
                        }
                    }
                    info = " atlas=" + fa.atlasPopulationMode
                         + (fa.atlasPopulationMode == AtlasPopulationMode.Static
                             ? " ru=" + have + "/66" + (missing.Length > 0 ? " нет=\"" + missing + "\"" : " нет=-")
                             : "")
                         + " fallbacks=[" + string.Join(", ", (fa.fallbackFontAssetTable ?? new List<TMP_FontAsset>())
                                .Where(x => x != null).Select(x => x.name).ToArray()) + "]";
                }
                Plugin.Log.LogInfo("[i18n] fontdiag #" + pass + "   " + kv.Value + "x '" + kv.Key + "'" + info
                    + "  пример=\"" + (sample.TryGetValue(kv.Key, out var s2) ? s2 : "") + "\"");
            }
        }

        // Отчёт по глифу «З» (U+0417): если шрифт не содержит его сам и не может добавить в
        // атлас, TMP молча берёт букву из fallback-цепочки -- в слове появляется буква из
        // другой гарнитуры. Здесь по каждому загруженному TMP-шрифту видно, свой это глиф
        // или чужой.
        private static void DumpZReport(bool append)
        {
            const string RU = "АБВГДЕЁЖЗИЙКЛМНОПРСТУФХЦЧШЩЪЫЬЭЮЯабвгдеёжзийклмнопрстуфхцчшщъыьэюя";
            var sb = new StringBuilder();
            if (append) sb.AppendLine();
            sb.AppendLine("# глиф «З» (U+0417) по всем загруженным TMP-шрифтам");
            sb.AppendLine("# шрифт | режим атласа | З свой | З с fallback | З из своего TTF | кириллицы своих/66 | нет");
            sb.AppendLine("# текущий проход " + (append ? "догоняющий" : "первый") + ", русских текстов на чужом неполном шрифте: "
                + CountCyrillicOnIncompleteFonts());
            int total = 0, broken = 0;
            foreach (var fa in Resources.FindObjectsOfTypeAll<TMP_FontAsset>())
            {
                if (fa == null) continue;
                total++;
                bool zOwn = SafeHas(fa, 'З', false);
                bool zAny = SafeHas(fa, 'З', true);
                int have = 0;
                var missing = new StringBuilder();
                foreach (var ch in RU) { if (SafeHas(fa, ch, false)) have++; else missing.Append(ch); }
                if (!zOwn) broken++;
                bool zFont;
                try { zFont = fa.HasCharacter('З', false, true); } catch { zFont = false; }
                sb.AppendLine(fa.name + " | " + fa.atlasPopulationMode + " | " + zOwn + " | " + zAny + " | " + zFont
                    + " | " + have + "/66 | " + (missing.Length == 0 ? "-" : missing.ToString()));
            }
            sb.AppendLine("# всего шрифтов " + total + ", без своего «З» " + broken);
            sb.AppendLine();
            sb.AppendLine("# активные тексты с «З» и их шрифт (видно, чей глиф реально рисуется)");
            sb.AppendLine("# текст | шрифт | З своей таблицей | З с fallback");
            int zTexts = 0;
            foreach (var t in Resources.FindObjectsOfTypeAll<TMP_Text>())
            {
                if (t == null || !t.isActiveAndEnabled) continue;
                string txt;
                try { txt = t.text; } catch { continue; }
                if (string.IsNullOrEmpty(txt) || txt.IndexOf('З') < 0) continue;
                zTexts++;
                var fa = t.font;
                string flat = txt.Replace("\r", " ").Replace("\n", " ");
                if (flat.Length > 60) flat = flat.Substring(0, 60);
                sb.AppendLine(flat + " | " + (fa != null ? fa.name : "<null>") + " | "
                    + (fa != null ? SafeHas(fa, 'З', false).ToString() : "?") + " | "
                    + (fa != null ? SafeHas(fa, 'З', true).ToString() : "?"));
            }
            sb.AppendLine("# текстов с «З» " + zTexts);
            string dir = Path.GetDirectoryName(typeof(FontDiag).Assembly.Location);
            string path = Path.Combine(dir, "font_z_report.txt");
            if (append) File.AppendAllText(path, sb.ToString(), new UTF8Encoding(false));
            else File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
            Plugin.Log.LogInfo("[i18n] fontdiag: отчёт по «З» записан, шрифтов " + total + ", без своего «З» " + broken);
        }

        // Сколько живых русских текстов всё ещё висит на шрифте, который кириллицу не
        // покрывает. Это и есть остаток проблемы «буква ушла в fallback»: должно быть 0.
        private static int CountCyrillicOnIncompleteFonts()
        {
            int n = 0;
            var ours = FontManager.ActiveFontAsset;
            foreach (var t in Resources.FindObjectsOfTypeAll<TMP_Text>())
            {
                if (t == null || !t.isActiveAndEnabled) continue;
                string txt;
                try { txt = t.text; } catch { continue; }
                if (!HasCyrillic(txt)) continue;
                var fa = t.font;
                if (fa == null || fa == ours) continue;
                var gaps = FontCoverage.GapsFor(fa);
                if (gaps != null && gaps.Count > 0) n++;
            }
            return n;
        }

        private static bool SafeHas(TMP_FontAsset fa, char ch, bool fallbacks)
        {
            try { return fa.HasCharacter(ch, fallbacks, false); } catch { return false; }
        }

        private static TMP_FontAsset FindFontAsset(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (FontManager.ActiveFontAsset != null && FontManager.ActiveFontAsset.name == name) return FontManager.ActiveFontAsset;
            foreach (var fa in Resources.FindObjectsOfTypeAll<TMP_FontAsset>())
            {
                if (fa != null && fa.name == name) return fa;
            }
            return null;
        }
    }
}
