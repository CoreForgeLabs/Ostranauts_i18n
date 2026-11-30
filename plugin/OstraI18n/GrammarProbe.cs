#if OSTRA_DEV_HARNESS
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace OstraI18n
{
    // Рендер-проба грамматики (только отладочная сборка). Берёт КАЖДОЕ взаимодействие
    // с токенами, подставляет живого персонажа игрока (us) и другого человека (them) и
    // пишет готовый текст в grammar_probe.txt: шаблон и результат рядом. Так видно всю
    // локализацию сразу, а не то, что успело случиться за прогон: "успокаивает вы"
    // находится поиском по файлу, без ожидания нужного события в игре.
    internal static class GrammarProbe
    {
        public static void Start(MonoBehaviour host)
        {
            try { host.StartCoroutine(Run()); }
            catch (Exception ex) { Plugin.Log.LogWarning("[i18n] проба грамматики не запущена: " + ex.Message); }
        }

        private static IEnumerator Run()
        {
            for (int i = 0; i < 200 && CrewSim.GetSelectedCrew() == null; i++)
            {
                yield return new WaitForSecondsRealtime(1f);
            }
            yield return new WaitForSecondsRealtime(12f);

            string dir = Path.GetDirectoryName(typeof(GrammarProbe).Assembly.Location);
            var sb = new StringBuilder();
            try
            {
                CondOwner us = CrewSim.GetSelectedCrew();
                CondOwner them = FindOtherHuman(us);
                sb.AppendLine("# рендер взаимодействий: шаблон и готовый текст");
                sb.AppendLine("# us=" + (us != null ? us.strName + " (" + us.ShortName + ")" : "<нет>")
                    + " them=" + (them != null ? them.strName + " (" + them.ShortName + ")" : "<нет>"));
                int total = 0, rendered = 0, failed = 0;
                foreach (var kv in DataHandler.dictInteractions)
                {
                    string name = kv.Key;
                    if (string.IsNullOrEmpty(name) || name[0] == '_') continue;
                    JsonInteraction json = kv.Value;
                    string desc = null;
                    try { desc = json != null ? json.strDesc : null; } catch { }
                    if (string.IsNullOrEmpty(desc) || desc.IndexOf('[') < 0) continue;
                    total++;
                    Interaction ia = null;
                    try
                    {
                        ia = DataHandler.GetInteraction(name, null, true);
                        if (ia == null)
                        {
                            sb.AppendLine(name + " | <объект не создан> | " + Flatten(desc));
                            failed++;
                            continue;
                        }
                        if (us != null) ia.objUs = us;
                        if (them != null) ia.objThem = them;
                        string text = GrammarUtils.GenerateDescription(ia, true);
                        rendered++;
                        sb.AppendLine(name + " | " + Flatten(desc) + " | " + Flatten(text));
                    }
                    catch (Exception ex)
                    {
                        failed++;
                        sb.AppendLine(name + " | ОШИБКА " + ex.GetType().Name + ": " + ex.Message + " | " + Flatten(desc));
                    }
                    finally
                    {
                        try { DataHandler.ReleaseTrackedInteraction(ia); } catch { }
                    }
                }
                sb.AppendLine("# взаимодействий с токенами " + total + ", отрисовано " + rendered + ", с ошибкой " + failed);
            }
            catch (Exception ex)
            {
                sb.AppendLine("проба упала: " + ex);
            }

            try
            {
                File.WriteAllText(Path.Combine(dir, "grammar_probe.txt"), sb.ToString(), new UTF8Encoding(false));
                Plugin.Log.LogInfo("[i18n] проба грамматики записана -> grammar_probe.txt");
            }
            catch { }
        }

        private static string Flatten(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("\r", " ").Replace("\n", " ");
        }

        private static CondOwner FindOtherHuman(CondOwner us)
        {
            var all = Resources.FindObjectsOfTypeAll<CondOwner>();
            if (all == null) return null;
            for (int i = 0; i < all.Length; i++)
            {
                CondOwner co = all[i];
                if (co == null) continue;
                if (co == us) continue;
                if (!co.gameObject.scene.IsValid()) continue;
                if (string.IsNullOrEmpty(co.strName)) continue;
                if (co.HasCond("IsHuman")) return co;
            }
            return null;
        }
    }
}
#endif
