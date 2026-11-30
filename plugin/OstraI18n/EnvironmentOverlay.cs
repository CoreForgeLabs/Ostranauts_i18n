using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.Json;

namespace OstraI18n
{
    // Названия объектов из environment-карт (DataHandler.dictEnvironmentMaps).
    //
    // Зачем отдельный слой: содержимое карт — это не плоский словарь «id -> объект»,
    // как у остальных категорий, а массив объектов внутри каждой записи
    // (aEntities[]). Общий оверлей умеет менять только поля самой записи, поэтому
    // имена станций и обломков («Freight Dock», «Nav Buoy») оставались
    // английскими: игра берёт их в Ship.publicName
    // (AIShipManager.cs:2358-2360) и показывает в списках целей, работах и транзите.
    //
    // Перевод берётся из langs/<lang>/data/environments.json:
    //   { "entityNames": { "Freight Dock": "Грузовой док", ... } }
    // Ключ — английское имя из игры, а не индекс массива: индексы зависят от версии
    // игры и от модов, а имя стабильно. Нет ключа — имя остаётся как есть.
    //
    // strShipName НЕ трогаем: это идентификатор класса корабля, а не текст.
    // strDescription карты тоже не трогаем: это заметки разработчика для сборки
    // карт, игра их не показывает (проверено: в AIShipManager поле не читается).
    internal static class EnvironmentOverlay
    {
        public static int Applied { get; private set; }

        public static void Apply(string dataDir)
        {
            Applied = 0;
            try
            {
                var path = Path.Combine(dataDir, "environments.json");
                if (!File.Exists(path)) return;

                var maps = DataHandler.dictEnvironmentMaps;
                if (maps == null || maps.Count == 0)
                {
                    Plugin.Log.LogInfo("[i18n] environment-оверлей: dictEnvironmentMaps пуст, пропуск");
                    return;
                }

                Dictionary<string, string> names;
                using (var doc = JsonDocument.Parse(File.ReadAllText(path)))
                {
                    if (!doc.RootElement.TryGetProperty("entityNames", out var el) || el.ValueKind != JsonValueKind.Object)
                    {
                        Plugin.Log.LogWarning("[i18n] environment-оверлей: в environments.json нет секции entityNames");
                        return;
                    }
                    names = new Dictionary<string, string>(StringComparer.Ordinal);
                    foreach (var p in el.EnumerateObject())
                    {
                        if (p.Value.ValueKind == JsonValueKind.String)
                            names[p.Name] = p.Value.GetString();
                    }
                }
                if (names.Count == 0) return;

                int seen = 0, hit = 0;
                var used = new HashSet<string>(StringComparer.Ordinal);
                foreach (var kv in maps)
                {
                    var map = kv.Value;
                    if (map == null) continue;
                    var entsProp = map.GetType().GetProperty("aEntities");
                    var ents = entsProp?.GetValue(map) as IEnumerable;
                    if (ents == null) continue;
                    foreach (var ent in ents)
                    {
                        if (ent == null) continue;
                        seen++;
                        var prop = ent.GetType().GetProperty("strName");
                        if (prop == null || !prop.CanWrite) continue;
                        var cur = prop.GetValue(ent) as string;
                        if (string.IsNullOrEmpty(cur)) continue;
                        string ru;
                        if (names.TryGetValue(cur, out ru) && !string.IsNullOrEmpty(ru) && ru != cur)
                        {
                            prop.SetValue(ent, ru);
                            used.Add(cur);
                            hit++;
                        }
                    }
                }

                Applied = hit;
                // Ключи, которые ни с чем не совпали, — сигнал, что игра переименовала
                // объект: перевод молча перестал применяться, и это надо увидеть в логе.
                if (used.Count < names.Count)
                {
                    var leftovers = new List<string>();
                    foreach (var k in names.Keys)
                        if (!used.Contains(k)) leftovers.Add(k);
                    leftovers.Sort(StringComparer.Ordinal);
                    Plugin.Log.LogWarning("[i18n] environment-оверлей: ключи без объекта — " + string.Join(", ", leftovers.ToArray()));
                }
                if (hit == 0)
                    Plugin.Log.LogWarning("[i18n] environment-оверлей: ни одно имя не совпало (записей " + seen
                        + ", ключей " + names.Count + ") — игра могла переименовать объекты");
                else
                    Plugin.Log.LogInfo("[i18n] environment-оверлей: переименовано объектов " + hit + " из " + seen
                        + " (ключей " + names.Count + ")");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[i18n] environment-оверлей упал: " + ex.Message);
            }
        }
    }
}
