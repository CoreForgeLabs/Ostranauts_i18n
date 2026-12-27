using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using TMPro;
using UnityEngine;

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

                // Острака рисует статью в два шага: SetText переводит заголовок и
                // тело на шрифт пака, а затем Info.DrawMainWindow возвращает им
                // ЗАКЭШИРОВАННЫЙ материал старого шрифта. Геометрия глифов новая,
                // атлас старый -- вместо русского текста получаются обрывки. После
                // отрисовки возвращаем материал, соответствующий текущему шрифту,
                // и обновляем кэш самого Info, иначе он снова запишет старый.
                var infoDraw = AccessTools.Method(typeof(Info), "DrawMainWindow");
                if (infoDraw != null)
                {
                    harmony.Patch(infoDraw, postfix: new HarmonyMethod(typeof(FontCoverage).GetMethod(nameof(InfoDrawPostfix), BindingFlags.Static | BindingFlags.NonPublic)));
                    Plugin.Log.LogInfo("[i18n] Острака: синхронизация материала шрифта с заголовком и текстом статьи включена");
                }
                else Plugin.Log.LogWarning("[i18n] Острака: Info.DrawMainWindow не найден, материал шрифта не синхронизируется");
                Plugin.Log.LogInfo("[i18n] font coverage patch: SetText=" + (setText != null) + ", text=" + (textSetter != null));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[i18n] font coverage patch failed: " + ex.Message);
            }
        }

        // Догоняющая уборка. Патчи на SetText и на свойство text ловят только те тексты, которым строку
        // присваивают ПОСЛЕ установки патча; часть текстов получает текст раньше (префабы,
        // локализованные сцены) или вообще не через сеттер (SetCharArray, готовый
        // textInfo), и они остаются на чужом неполном шрифте -- именно там «З» выпадала из
        // гарнитуры. Поэтому раз в пару секунд проходим по живым текстам и переводим на
        // шрифт пака те, что по-русски набраны неполным шрифтом.
        private static float _nextSweep;
        private static int _sweeps;

        internal static void Tick()
        {
            if (Time.unscaledTime < _nextSweep) return;
            _nextSweep = Time.unscaledTime + 2f;
            var ours = FontManager.ActiveFontAsset;
            if (ours == null) return;
            _sweeps++;

            TMP_Text[] all;
            try { all = Resources.FindObjectsOfTypeAll<TMP_Text>(); }
            catch { return; }

            int cyr = 0, bad = 0, fixedNow = 0;
            Dictionary<string, int> left = null;
            for (int i = 0; i < all.Length; i++)
            {
                var t = all[i];
                if (t == null || !t.isActiveAndEnabled) continue;
                string txt;
                try { txt = t.text; } catch { continue; }
                if (!HasCyrillic(txt)) continue;
                cyr++;
                var cur = t.font;
                if (cur == null || cur == ours) continue;
                var gaps = GapsFor(cur);
                if (gaps == null || gaps.Count == 0) continue;
                bad++;
                int before = Swapped;
                try { Apply(t); } catch { }
                if (Swapped != before) fixedNow++;
                else
                {
                    if (left == null) left = new Dictionary<string, int>(StringComparer.Ordinal);
                    int n;
                    left.TryGetValue(cur.name, out n);
                    left[cur.name] = n + 1;
                }
            }

            if (fixedNow > 0 || _sweeps <= 3 || _sweeps % 15 == 0)
            {
                var sb = new System.Text.StringBuilder();
                sb.Append("[i18n] покрытие шрифтов: проход ").Append(_sweeps)
                  .Append(", русских текстов ").Append(cyr)
                  .Append(", на неполном чужом шрифте ").Append(bad - fixedNow)
                  .Append(", подменено сейчас ").Append(fixedNow)
                  .Append(", всего подменено ").Append(Swapped);
                if (left != null)
                {
                    sb.Append("; остались: ");
                    foreach (var kv in left) sb.Append(kv.Key).Append("=").Append(kv.Value).Append(' ');
                }
                Plugin.Log.LogInfo(sb.ToString());
            }
        }

        private static bool HasCyrillic(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                if ((ch >= 'А' && ch <= 'я') || ch == 'ё' || ch == 'Ё') return true;
            }
            return false;
        }

        private static void Postfix(TMP_Text __instance)
        {
            if (_busy) return;
            try { Apply(__instance); } catch { }
        }

        // Множество кириллических символов, которых нет в атласе шрифта.
        // null означает "свой шрифт или проверить нечего" - такие не трогаем.
        internal static HashSet<char> GapsFor(TMP_FontAsset fa)
        {
            if (fa == null) return null;
            if (_gaps.TryGetValue(fa.name, out var cached)) return cached;

            // Шрифты пака не проверяем: они наши, полные и динамические.
            bool ours = fa == FontManager.ActiveFontAsset || fa == FontManager.BoldFontAsset;
            bool isStatic = fa.atlasPopulationMode == AtlasPopulationMode.Static;

            HashSet<char> gaps = null;
            if (!ours)
            {
                gaps = new HashSet<char>();
                foreach (var ch in Ru)
                {
                    bool ok;
                    try
                    {
                        // Динамическому ЧУЖОМУ шрифту просим добавить глиф из его же TTF:
                        // только так видно, отрисует ли он букву САМ. Без этого HasCharacter
                        // отвечает по уже закешированным глифам, буква уходит в fallback по
                        // одному символу, и слово собирается из двух гарнитур -- ровно это
                        // и было с «З» в заголовках (Jura/Montserrat динамические, но
                        // кириллицы в их TTF нет или она неполная).
                        ok = isStatic ? fa.HasCharacter(ch) : fa.HasCharacter(ch, false, true);
                    }
                    catch { ok = true; }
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

        private static bool _infoMaterialLogged;

        // Info.DrawMainWindow кэширует fontSharedMaterial в bodyReferenceMaterial /
        // titleReferenceMaterial при Awake и в конце каждого Draw возвращает именно его.
        // Если FontCoverage уже перевёл TMP-текст на наш динамический шрифт, старый
        // материал не подходит: его текстура-атлас не содержит UV новых глифов.
        private static void InfoDrawPostfix(Info __instance)
        {
            if (__instance == null) return;
            try
            {
                SyncInfoMaterial(__instance.mainWindowTitle, ref __instance.titleReferenceMaterial);
                SyncInfoMaterial(__instance.mainWindowBodyText, ref __instance.bodyReferenceMaterial);
            }
            catch (Exception ex) { Plugin.Log.LogWarning("[i18n] Острака: синхронизация материала: " + ex.Message); }
        }

        private static void SyncInfoMaterial(TMP_Text text, ref Material reference)
        {
            if (text == null) return;
            var current = text.font;
            // Только наши динамические шрифты. Штатные шрифты с их вариантами
            // материалов (обводки, свечение) не трогаем.
            if (current == null || (current != FontManager.ActiveFontAsset && current != FontManager.BoldFontAsset)) return;
            Material actual = current.material;
            if (actual == null) return;
            if (reference != actual)
            {
                reference = actual;
                if (!_infoMaterialLogged)
                {
                    _infoMaterialLogged = true;
                    Plugin.Log.LogInfo("[i18n] Острака: материал заголовка/статьи синхронизирован со шрифтом пака");
                }
            }
            if (text.fontSharedMaterial != actual) text.fontSharedMaterial = actual;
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
