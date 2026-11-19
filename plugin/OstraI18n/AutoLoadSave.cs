using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace OstraI18n
{
    // ==== Автозагрузка последнего сохранения (для RUNSAVE.bat и смоук-тестов) ====
    // RUNSAVE.bat создаёт BepInEx\plugins\autoload.flag и запускает игру: раньше этот
    // флаг никто не читал, автозагрузка молча не работала. Здесь флаг превращается в
    // реальное действие: после появления главного меню берём самое свежее сохранение
    // и вызываем LoadManager.OnLoadSelectedSave(saveInfo) — тот же путь, что и кнопка
    // «Продолжить» в интерфейсе. Файл флага удаляется, чтобы игра не грузилась
    // автоматически при каждом следующем запуске.
    //
    // Всё через рефлексию: имена типов/методов игры могут меняться между обновлениями,
    // а падение автозагрузки не должно ломать мод или игру.
    internal static class AutoLoadSave
    {
        private const float MaxWaitSeconds = 180f;
        private const float MinDelaySeconds = 6f;

        public static void Start(MonoBehaviour host)
        {
            string flag = FindFlag();
            if (flag == null) return;
            try { host.StartCoroutine(Run(flag)); }
            catch (Exception ex) { Plugin.Log.LogWarning("[i18n] autoload: не удалось запустить корутину: " + ex.Message); }
        }

        private static string FindFlag()
        {
            try
            {
                var pluginDir = Path.GetDirectoryName(typeof(AutoLoadSave).Assembly.Location);
                var candidates = new List<string>();
                if (!string.IsNullOrEmpty(pluginDir))
                {
                    candidates.Add(Path.Combine(pluginDir, "autoload.flag"));
                    var parent = Path.GetDirectoryName(pluginDir);
                    if (!string.IsNullOrEmpty(parent)) candidates.Add(Path.Combine(parent, "autoload.flag"));
                }
                foreach (var c in candidates)
                {
                    if (File.Exists(c)) return c;
                }
            }
            catch { }
            return null;
        }

        private static IEnumerator Run(string flag)
        {
            Plugin.Log.LogInfo("[i18n] autoload: найден флаг " + flag + ", ждём главное меню");
            float waited = 0f;
            while (waited < MaxWaitSeconds)
            {
                yield return new WaitForSeconds(1f);
                waited += 1f;
                if (waited < MinDelaySeconds) continue;
                object info = null;
                string reason = null;
                try { info = PickNewestSave(out reason); }
                catch (Exception ex) { reason = ex.GetType().Name + ": " + ex.Message; }
                if (info == null)
                {
                    if (waited % 15f < 1f) Plugin.Log.LogInfo("[i18n] autoload: пока нет сохранений (" + reason + ")");
                    continue;
                }
                try
                {
                    if (TryLoad(info, out reason))
                    {
                        Plugin.Log.LogInfo("[i18n] autoload: загрузка сохранения запущена");
                        try { File.Delete(flag); } catch { }
                        yield break;
                    }
                }
                catch (Exception ex) { reason = ex.GetType().Name + ": " + ex.Message; }
                Plugin.Log.LogWarning("[i18n] autoload: загрузка не удалась (" + reason + "), пробуем снова");
            }
            Plugin.Log.LogWarning("[i18n] autoload: не дождались ни сохранения, ни меню за " + MaxWaitSeconds + " c");
        }

        private static Type FindType(string name)
        {
            var t = AccessTools.TypeByName(name);
            if (t != null) return t;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    t = asm.GetType(name, false);
                    if (t != null) return t;
                }
                catch { }
            }
            return null;
        }

        private static object GetLoadManager(Type lmType)
        {
            // MonoSingleton<T>: пробуем Instance (свойство), затем статическое поле, затем сцену.
            try
            {
                var prop = AccessTools.Property(lmType, "Instance");
                if (prop != null) return prop.GetValue(null, null);
            }
            catch { }
            try
            {
                foreach (var f in lmType.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                {
                    if (f.FieldType == lmType) return f.GetValue(null);
                }
            }
            catch { }
            try
            {
                var all = Resources.FindObjectsOfTypeAll(lmType);
                if (all != null && all.Length > 0) return all[0];
            }
            catch { }
            return null;
        }

        private static object PickNewestSave(out string reason)
        {
            reason = null;
            var lmType = FindType("LoadManager");
            if (lmType == null) { reason = "нет типа LoadManager"; return null; }
            var lm = GetLoadManager(lmType);
            if (lm == null) { reason = "нет экземпляра LoadManager"; return null; }

            var getInfos = AccessTools.Method(lmType, "GetSaveInfos");
            if (getInfos == null) { reason = "нет LoadManager.GetSaveInfos"; return null; }
            var list = getInfos.Invoke(lm, null) as IEnumerable;
            if (list == null) { reason = "GetSaveInfos вернул null"; return null; }

            object best = null;
            double bestStamp = double.MinValue;
            int count = 0;
            foreach (var item in list)
            {
                if (item == null) continue;
                count++;
                double stamp = 0;
                try
                {
                    var it = item.GetType();
                    var p = it.GetProperty("EpochTimeStamp") ?? it.GetProperty("Timestamp");
                    if (p != null)
                    {
                        var v = p.GetValue(item, null);
                        if (v is double d) stamp = d;
                        else if (v is long l) stamp = l;
                        else double.TryParse(Convert.ToString(v), out stamp);
                    }
                }
                catch { }
                if (best == null || stamp > bestStamp) { best = item; bestStamp = stamp; }
            }
            if (best == null) { reason = "список сохранений пуст"; return null; }
            reason = count + " сохранений";
            return best;
        }

        private static bool TryLoad(object saveInfo, out string reason)
        {
            reason = null;
            var lmType = FindType("LoadManager");
            if (lmType == null) { reason = "нет типа LoadManager"; return false; }
            var lm = GetLoadManager(lmType);
            if (lm == null) { reason = "нет экземпляра LoadManager"; return false; }
            var m = AccessTools.Method(lmType, "OnLoadSelectedSave", new[] { saveInfo.GetType() });
            if (m == null) { reason = "нет LoadManager.OnLoadSelectedSave"; return false; }
            m.Invoke(lm, new object[] { saveInfo });
            return true;
        }
    }
}
