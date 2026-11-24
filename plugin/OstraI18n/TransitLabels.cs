using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using HarmonyLib;

namespace OstraI18n
{
    // WS: подписи станций метро.
    // Текст пунктов назначения берётся напрямую из данных игры:
    // GUITransitStop.SetData / GUITransitButton.SetData читают
    // JsonTransitConnection.strLabelNameOptional и кладут строку в TMP-текст,
    // минуя Localisation.Get, поэтому обычные строковые патчи их не видят.
    // Патчим геттер свойства и подменяем английскую подпись переводом из
    // langs/<code>/data/transit_labels.json (плоский словарь EN -> RU,
    // собирается tools/gen_transit_labels.py из ванильного transit.json и пака).
    // Для «wildcard»-целей игра сама дописывает к подписи " | <REGID>" — этот
    // хвост сохраняем как есть.
    internal static class TransitLabels
    {
        private static readonly Dictionary<string, string> _map =
            new Dictionary<string, string>(StringComparer.Ordinal);

        private static int _hits;

        internal static int Count => _map.Count;

        internal static void Init(string dataDir, string code, Harmony h)
        {
            var path = Path.Combine(dataDir, "langs", code, "data", "transit_labels.json");
            if (!File.Exists(path))
            {
                Plugin.Log.LogWarning("[i18n] метро: словарь подписей не найден (" + path + ")");
                return;
            }

            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    Plugin.Log.LogWarning("[i18n] метро: transit_labels.json — не объект, патч не ставим");
                    return;
                }
                foreach (var prop in doc.RootElement.EnumerateObject())
                {
                    if (prop.Value.ValueKind != JsonValueKind.String) continue;
                    var ru = prop.Value.GetString();
                    if (string.IsNullOrEmpty(ru) || string.Equals(ru, prop.Name, StringComparison.Ordinal)) continue;
                    _map[prop.Name] = ru;
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("[i18n] метро: не удалось прочитать словарь подписей: " + e.Message);
                return;
            }

            if (_map.Count == 0)
            {
                Plugin.Log.LogInfo("[i18n] метро: словарь пуст, патч не нужен");
                return;
            }

            var target = AccessTools.Method(typeof(JsonTransitConnection), "get_strLabelNameOptional");
            if (target == null)
            {
                Plugin.Log.LogWarning("[i18n] метро: геттер strLabelNameOptional не найден — подписи останутся английскими");
                return;
            }

            try
            {
                h.Patch(target, postfix: new HarmonyMethod(
                    AccessTools.Method(typeof(TransitLabels), nameof(Postfix))));
                Plugin.Log.LogInfo("[i18n] метро: " + _map.Count + " подписей подключено (геттер strLabelNameOptional)");
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("[i18n] метро: патч не применился: " + e.Message);
            }
        }

        private static void Postfix(ref string __result)
        {
            try
            {
                var translated = Translate(__result);
                if (translated == null || ReferenceEquals(translated, __result)) return;
                __result = translated;
                _hits++;
                if (_hits == 1)
                    Plugin.Log.LogInfo("[i18n] метро: первая подмена подписи сработала");
            }
            catch
            {
                // Никогда не роняем игровой цикл из-за перевода.
            }
        }

        internal static string Translate(string s)
        {
            if (string.IsNullOrEmpty(s) || _map.Count == 0) return s;

            string ru;
            if (_map.TryGetValue(s, out ru)) return ru;

            int sep = s.IndexOf(" | ", StringComparison.Ordinal);
            if (sep > 0 && _map.TryGetValue(s.Substring(0, sep), out ru))
                return ru + s.Substring(sep);

            return s;
        }
    }
}
