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

            try { ProbeObjects(dir); }
            catch (Exception ex) { Plugin.Log.LogWarning("[i18n] объектная проба не удалась: " + ex.Message); }
            try { ProbeNames(dir); }
            catch (Exception ex) { Plugin.Log.LogWarning("[i18n] проба имён не удалась: " + ex.Message); }
        }

        // Вторая половина пробы: те же взаимодействия, но в роли [them] -- НЕ человек, а
        // настоящий предмет с корабля (телевизор, лампа, шкаф). Токен [them] для предмета
        // резолвится через named_forms.json, и без живой подстановки такие строки
        // проверить нечем: в первой пробе [them] всегда человек.
        private static readonly string[] ItemInteractions =
        {
            "ACTTVChannelDrama", "ACTTVChannelNews", "ACTSwitchLightColorRed",
            "ACTSwitchLightColorBlue", "ACTTogglePower"
        };

        /// Проба склонения ИМЁН на живых персонажах. Отвечает на вопрос, который иначе
        /// не проверить: игра отдаёт полное имя одной строкой («Ванесса Васкуез»), и
        /// раньше многословное название без признака имени собственного возвращалось в
        /// именительном («перед Ванесса Васкуез»). Пишем оба пути: 5-арг Resolve (как
        /// зовёт большинство подстановок, без подсказок) и 6-арг с живыми состояниями --
        /// имена, которые остаются в именительном, видны сразу.
        private static void ProbeNames(string dir)
        {
            var sb = new StringBuilder();
            // Левая часть -- путь БЕЗ подсказок (animate/gender не переданы): так
            // движок ведёт себя только там, где персонаж неизвестен. Правая часть --
            // то, что реально видит игра: animate из IsAnimate и пол из IsFemale/IsMale.
            sb.AppendLine("# склонение имён живых персонажей: 5-арг путь (без подсказок) и 6-арг (как в игре: animate+пол+properName)");
            sb.AppendLine("# имя | gen | dat | acc | ins | prep | имя-через-6-арг: ins");
            var all = Resources.FindObjectsOfTypeAll<CondOwner>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            int rows = 0;
            for (int i = 0; i < all.Length && rows < 400; i++)
            {
                CondOwner co = all[i];
                if (co == null) continue;
                try { if (!co.gameObject.scene.IsValid()) continue; } catch { continue; }
                bool human = false;
                try { human = co.HasCond("IsHuman"); } catch { }
                if (!human) continue;
                string name = null;
                try { name = co.strName; } catch { }
                if (string.IsNullOrEmpty(name) || name.IndexOf(' ') < 0) continue;
                if (!seen.Add(name)) continue;
                string gender = null;
                try
                {
                    if (co.HasCond("IsFemale")) gender = "f";
                    else if (co.HasCond("IsMale")) gender = "m";
                }
                catch { }
                rows++;
                string line = name;
                string[] cases = { "gen", "dat", "acc", "ins", "prep" };
                for (int c = 0; c < cases.Length; c++)
                {
                    string form;
                    try { form = LangPack.Resolver.Resolve(name, null, cases[c]); }
                    catch (Exception ex) { form = "ОШИБКА " + ex.GetType().Name; }
                    line += " | " + form;
                }
                try
                {
                    line += " | " + (gender ?? "-") + ":"
                        + LangPack.Resolver.Resolve(name, null, "ins", true, gender, true);
                }
                catch (Exception ex) { line += " | ОШИБКА " + ex.GetType().Name; }
                sb.AppendLine(line);
            }
            sb.AppendLine("# персонажей " + rows);
            try
            {
                File.WriteAllText(Path.Combine(dir, "name_probe.txt"), sb.ToString(), new UTF8Encoding(false));
                Plugin.Log.LogInfo("[i18n] проба имён записана -> name_probe.txt, персонажей " + rows);
            }
            catch { }
        }

        private static void ProbeObjects(string dir)
        {
            CondOwner us = CrewSim.GetSelectedCrew();
            if (us == null || us.ship == null) return;

            var sb = new StringBuilder();
            sb.AppendLine("# предмет как [them]: подставляем настоящий объект корабля");
            sb.AppendLine("# объект (strName / короткое / дружелюбное) | взаимодействие | готовый текст");

            var all = Resources.FindObjectsOfTypeAll<CondOwner>();
            int rows = 0, objs = 0;
            // Один и тот же тип предмета встречается десятки раз (батареи, панели), и без
            // отсева по имени файл заполнялся копиями одного объекта, а телевизор так и
            // не попадал в пробу. Поэтому каждый ключ -- один раз.
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < all.Length && rows < 600 && objs < 120; i++)
            {
                CondOwner co = all[i];
                if (co == null || co == us) continue;
                if (!co.gameObject.scene.IsValid()) continue;
                if (co.ship != us.ship) continue;
                if (co.HasCond("IsHuman")) continue;

                string key = null, shortName = null, friendly = null;
                try { key = co.strName; } catch { }
                try { shortName = co.strNameShort; } catch { }
                try { friendly = co.strNameFriendly; } catch { }
                if (string.IsNullOrEmpty(key) && string.IsNullOrEmpty(friendly)) continue;
                if (!seen.Add((key ?? "") + "|" + (shortName ?? ""))) continue;
                objs++;

                for (int k = 0; k < ItemInteractions.Length && rows < 600; k++)
                {
                    Interaction ia = null;
                    try
                    {
                        ia = DataHandler.GetInteraction(ItemInteractions[k], null, true);
                        if (ia == null) continue;
                        ia.objUs = us;
                        ia.objThem = co;
                        string text = GrammarUtils.GenerateDescription(ia, true);
                        rows++;
                        sb.AppendLine((key ?? "") + " / " + (shortName ?? "") + " / " + (friendly ?? "")
                            + " | " + ItemInteractions[k] + " | " + Flatten(text));
                    }
                    catch (Exception ex)
                    {
                        sb.AppendLine((key ?? "?") + " | " + ItemInteractions[k] + " | ОШИБКА " + ex.GetType().Name + ": " + ex.Message);
                    }
                    finally
                    {
                        try { DataHandler.ReleaseTrackedInteraction(ia); } catch { }
                    }
                }
            }
            sb.AppendLine("# объектов " + objs + ", строк " + rows);

            // Отдельный проход по предметам, чьё имя -- аббревиатура: у них проверяется
            // регистр в середине фразы (игровой SetCase опускает первую букву, поэтому
            // «ТВ» превращалось в «тВ»). Таких предметов на корабле единицы, и общий
            // проход с отсевом по первым 120 объектам их обычно не задевает.
            var sbA = new StringBuilder();
            sbA.AppendLine("# предмет с именем-аббревиатурой как [them]: проверка регистра");
            sbA.AppendLine("# объект (strName / короткое / дружелюбное) | взаимодействие | готовый текст");
            int aRows = 0, aObjs = 0;
            var seenA = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < all.Length && aRows < 120; i++)
            {
                CondOwner co = all[i];
                if (co == null || co == us) continue;
                if (!co.gameObject.scene.IsValid()) continue;
                if (co.ship != us.ship) continue;
                if (co.HasCond("IsHuman")) continue;
                string key = null, shortName = null, friendly = null;
                try { key = co.strName; } catch { }
                try { shortName = co.strNameShort; } catch { }
                try { friendly = co.strNameFriendly; } catch { }
                string shown = !string.IsNullOrEmpty(shortName) ? shortName
                    : (!string.IsNullOrEmpty(friendly) ? friendly : key);
                if (!OstraI18n.Core.TextCase.IsAcronymWord(shown)) continue;
                if (!seenA.Add(shown)) continue;
                aObjs++;
                for (int k = 0; k < ItemInteractions.Length && aRows < 120; k++)
                {
                    Interaction ia = null;
                    try
                    {
                        ia = DataHandler.GetInteraction(ItemInteractions[k], null, true);
                        if (ia == null) continue;
                        ia.objUs = us;
                        ia.objThem = co;
                        string text = GrammarUtils.GenerateDescription(ia, true);
                        aRows++;
                        sbA.AppendLine((key ?? "") + " / " + (shortName ?? "") + " / " + (friendly ?? "")
                            + " | " + ItemInteractions[k] + " | " + Flatten(text));
                    }
                    catch (Exception ex)
                    {
                        sbA.AppendLine((key ?? "?") + " | " + ItemInteractions[k] + " | ОШИБКА " + ex.GetType().Name);
                    }
                    finally
                    {
                        try { DataHandler.ReleaseTrackedInteraction(ia); } catch { }
                    }
                }
            }
            sbA.AppendLine("# объектов " + aObjs + ", строк " + aRows);
            try
            {
                File.WriteAllText(Path.Combine(dir, "acronym_probe.txt"), sbA.ToString(), new UTF8Encoding(false));
                Plugin.Log.LogInfo("[i18n] проба аббревиатур записана -> acronym_probe.txt, объектов " + aObjs);
            }
            catch { }
            File.WriteAllText(Path.Combine(dir, "object_probe.txt"), sb.ToString(), new UTF8Encoding(false));
            Plugin.Log.LogInfo("[i18n] объектная проба записана -> object_probe.txt, объектов " + objs + ", строк " + rows);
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
