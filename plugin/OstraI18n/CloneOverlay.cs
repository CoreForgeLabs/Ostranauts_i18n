using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using HarmonyLib;

namespace OstraI18n
{
    // Оверлей ПОЗДНИХ копий взаимодействий (клоны).
    //
    // Зачем отдельный класс. Игра строит клоны взаимодействий уже ПОСЛЕ того, как
    // ContentOverlay применил перевод: DataHandler.AllPostLoadAsync сначала зовёт
    // JsonInteractionOverride.Generate() / JsonPlotBeatOverride.Generate(), которые
    // через MemberwiseClone копируют запись-шаблон и подменяют в копии только те
    // поля, что перечислены в оверрайде игры (aOverrideValues). Тексты клонов —
    // это отдельные английские строки, у них свои id вида
    // strTemplateIA.Replace(strFind, strReplace), и в наших файлах таких id нет.
    // Поэтому клоны наследуют уже переведённый текст шаблона, но там, где игра
    // реально подменяет strTitle/strDesc, остаётся английский.
    //
    // Наш оверлей обязан сработать ПОСЛЕ Generate(), но ДО UnpackTokens(): он
    // строит GrammarUtils.inflectedStrings по текущему значению strDesc/strTooltip,
    // а потом GetInflectedString ищет по точному совпадению строки. Пропустим
    // UnpackTokens — увидим сырые [us]/[them]. Поэтому префикс на
    // DataHandler.UnpackTokens (private static void, вызывается на :1157
    // в AllPostLoadAsync, то есть ровно между Generate() и разбором токенов).
    //
    // Данные: langs/<code>/data/clone_overlay.json
    //   { "PLOTxxx": { "strTitle": "...", "strDesc": "...", "strTooltip": "..." } }
    // Ключи — итоговые id клонов. Нет файла — молча пропускаем (деплой без него
    // работает как раньше).
    internal static class CloneOverlay
    {
        private static Dictionary<string, Dictionary<string, string>> _map =
            new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);

        private static HashSet<string> _covered;
        private static string _pluginDir;
        private static string _langCode;
        private static bool _dumped;

        public static int Applied;
        public static int Missing;

        public static void Init(string pluginDir, string langCode, Harmony harmony)
        {
            _pluginDir = pluginDir;
            _langCode = langCode;

            var target = AccessTools.Method(typeof(DataHandler), "UnpackTokens");
            if (target == null)
            {
                Plugin.Log.LogError("[i18n] клоны-оверлей: DataHandler.UnpackTokens не найден, поздний оверлей не будет применён");
            }
            else
            {
                harmony.Patch(target, prefix: new HarmonyMethod(
                    typeof(CloneOverlay).GetMethod(nameof(ApplyPrefix), BindingFlags.NonPublic | BindingFlags.Static)));
            }

            LoadMap(pluginDir, langCode);
        }

        private static void LoadMap(string pluginDir, string langCode)
        {
            _map = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
            var path = Path.Combine(pluginDir, "langs", langCode, "data", "clone_overlay.json");
            if (!File.Exists(path))
            {
                Plugin.Log.LogInfo("[i18n] клоны-оверлей: " + path + " нет, шаг пропущен");
                return;
            }

            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                foreach (var entry in doc.RootElement.EnumerateObject())
                {
                    var fields = new Dictionary<string, string>(StringComparer.Ordinal);
                    foreach (var f in entry.Value.EnumerateObject())
                    {
                        if (f.Value.ValueKind == JsonValueKind.String) fields[f.Name] = f.Value.GetString();
                    }
                    if (fields.Count > 0) _map[entry.Name] = fields;
                }
                Plugin.Log.LogInfo("[i18n] клоны-оверлей: записей " + _map.Count);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[i18n] клоны-оверлей: не удалось прочитать " + path + ": " + ex.Message);
            }
        }

        // Список id, которые уже покрыты обычным оверлеем: data/interactions.json.
        // Нужен только для диагностики пропусков (Diag), в рантайме не влияет ни на что.
        private static HashSet<string> Covered()
        {
            if (_covered != null) return _covered;
            _covered = new HashSet<string>(StringComparer.Ordinal);
            if (_pluginDir == null || _langCode == null) return _covered;
            var path = Path.Combine(_pluginDir, "langs", _langCode, "data", "interactions.json");
            if (!File.Exists(path)) return _covered;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                foreach (var entry in doc.RootElement.EnumerateObject()) _covered.Add(entry.Name);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[i18n] клоны-оверлей: interactions.json не прочитан для диагностики: " + ex.Message);
            }
            return _covered;
        }

        private static void ApplyPrefix()
        {
            try { ApplyLate(); }
            catch (Exception ex) { Plugin.Log.LogError("[i18n] клоны-оверлей упал: " + ex); }
        }

        public static void ApplyLate()
        {
            Applied = 0;
            Missing = 0;

            var field = typeof(DataHandler).GetField("dictInteractions", BindingFlags.Public | BindingFlags.Static);
            if (field == null)
            {
                Plugin.Log.LogWarning("[i18n] клоны-оверлей: DataHandler.dictInteractions не найдено");
                return;
            }
            var dict = field.GetValue(null) as IDictionary;
            if (dict == null)
            {
                Plugin.Log.LogWarning("[i18n] клоны-оверлей: DataHandler.dictInteractions null");
                return;
            }

            var missingNames = new List<string>();
            foreach (var kv in _map)
            {
                if (!dict.Contains(kv.Key))
                {
                    Missing++;
                    if (missingNames.Count < 12) missingNames.Add(kv.Key);
                    continue;
                }
                var target = dict[kv.Key];
                foreach (var f in kv.Value)
                {
                    var prop = target.GetType().GetProperty(f.Key);
                    if (prop == null || !prop.CanWrite || prop.PropertyType != typeof(string)) continue;
                    prop.SetValue(target, f.Value);
                    Applied++;
                }
            }

            if (Applied > 0)
            {
                Plugin.Log.LogInfo("[i18n] клоны-оверлей: применено полей " + Applied + ", записей без текста " + Missing);
            }
            else if (_map.Count > 0)
            {
                // Пустой результат — норма: клоны создаются позже первого прохода
                // UnpackTokens (Generate() отрабатывает заново на следующем витке
                // загрузки). Пишем это как состояние, а не как ошибку.
                Plugin.Log.LogInfo("[i18n] клоны-оверлей: записей в файле " + _map.Count
                    + ", клонов ещё нет (поздний проход применит их после Generate)");
            }
            if (Plugin.Diag && Missing > 0)
            {
                Plugin.Log.LogInfo("[i18n] клоны-оверлей: нет в словаре " + string.Join(", ", missingNames.ToArray()));
            }

            if (Plugin.Diag) DumpGaps(dict);
        }

        // Диагностика (только при Diagnostics = true): всё, что в dictInteractions
        // осталось без перевода и при этом содержит текст. Это и есть список дыр:
        // клоны игры + записи, которых нет в наших данных. Пишется один раз за запуск.
        private static void DumpGaps(IDictionary dict)
        {
            if (_dumped) return;
            _dumped = true;
            try
            {
                var covered = Covered();
                var sb = new StringBuilder();
                int n = 0;
                foreach (DictionaryEntry e in dict)
                {
                    var id = e.Key as string;
                    if (id == null || covered.Contains(id)) continue;
                    var obj = e.Value;
                    var texts = new List<string>();
                    foreach (var name in new[] { "strTitle", "strDesc", "strTooltip" })
                    {
                        var p = obj.GetType().GetProperty(name);
                        var v = p == null ? null : p.GetValue(obj) as string;
                        if (!string.IsNullOrEmpty(v) && !HasCyrillic(v)) texts.Add(name + "\t" + v.Replace("\r", " ").Replace("\n", "\\n"));
                    }
                    if (texts.Count == 0) continue;
                    n++;
                    sb.Append(id).Append('\t').Append(string.Join("\t", texts.ToArray())).Append('\n');
                }
                var outPath = Path.Combine(_pluginDir, "interaction_gaps.txt");
                File.WriteAllText(outPath, "# записей без перевода с текстом: " + n + "\n" + sb.ToString(), new UTF8Encoding(false));
                Plugin.Log.LogInfo("[i18n] диагностика: " + outPath + " (" + n + " записей)");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[i18n] диагностика пропусков не удалась: " + ex.Message);
            }
        }

        private static bool HasCyrillic(string s)
        {
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] >= '\u0400' && s[i] <= '\u04FF') return true;
            }
            return false;
        }
    }
}
