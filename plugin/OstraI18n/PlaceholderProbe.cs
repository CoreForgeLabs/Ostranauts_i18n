#if OSTRA_DEV_HARNESS
using System;
using System.Collections;
using System.IO;
using System.Text;
using UnityEngine;

namespace OstraI18n
{
    // Проба объекта-заполнителя (только отладочная сборка). Создаёт настоящий Placeholder
    // из свободной/подходящей детали ровно так же, как это делает CrewSim.InstallFinish,
    // и печатает текст взаимодействия "установить" ДО и ПОСЛЕ правки подписи. Нужна,
    // чтобы жалобу "вместо имени детали пишется заполнитель" проверять фактом из игры,
    // а не рассуждением: файл placeholder_probe.txt рядом с плагином.
    internal static class PlaceholderProbe
    {
        public static void Start(MonoBehaviour host)
        {
            try { host.StartCoroutine(Run()); }
            catch (Exception ex) { Plugin.Log.LogWarning("[i18n] проба заполнителя не запущена: " + ex.Message); }
        }

        private static IEnumerator Run()
        {
            for (int i = 0; i < 180 && (CrewSim.GetSelectedCrew() == null || CrewSim.objInstance == null); i++)
            {
                yield return new WaitForSecondsRealtime(1f);
            }
            yield return new WaitForSecondsRealtime(8f);

            string dir = Path.GetDirectoryName(typeof(PlaceholderProbe).Assembly.Location);
            var sb = new StringBuilder();
            sb.AppendLine("# проба объекта-заполнителя: текст взаимодействия 'установить' до и после правки подписи");
            try
            {
                CondOwner crew = CrewSim.GetSelectedCrew();
                if ((UnityEngine.Object)(object)crew == (UnityEngine.Object)null)
                {
                    sb.AppendLine("экипаж не выбран -- проба не сделана");
                }
                else
                {
                    CondOwner part = FindPart(crew);
                    if ((UnityEngine.Object)(object)part == (UnityEngine.Object)null)
                    {
                        sb.AppendLine("подходящая деталь не найдена -- проба не сделана");
                    }
                    else
                    {
                        sb.AppendLine("деталь: " + part.strName + " / короткое имя \"" + part.ShortName + "\" / def " + part.strItemDef);
                        CondOwner ph = DataHandler.GetCOPlaceholder(part, crew, "ACTInstallTEMP");
                        if ((UnityEngine.Object)(object)ph == (UnityEngine.Object)null)
                        {
                            sb.AppendLine("объект-заполнитель не создан");
                        }
                        else
                        {
                            sb.AppendLine("заполнитель: strName " + ph.strName
                                + ", strPlaceholderInstallFinish " + ph.strPlaceholderInstallFinish);

                            Interaction ia = DataHandler.GetInteraction("ACTInstallTEMP", null, true);
                            if (ia == null)
                            {
                                sb.AppendLine("взаимодействие ACTInstallTEMP не найдено");
                            }
                            else
                            {
                                // до правки: подпись такая, какой её оставила игра
                                ph.strNameShort = DataHandler.GetCOShortName("Placeholder");
                                ph.strNameFriendly = DataHandler.GetCOFriendlyName("Placeholder");
                                sb.AppendLine("1) подпись заглушки \"" + ph.strNameShort + "\": "
                                    + Render(ia, crew, ph));
                                sb.AppendLine("2) подпись детали \"" + DataHandler.GetCOShortName(ph.strPlaceholderInstallFinish) + "\": "
                                    + RenderAfterFix(ia, crew, ph));
                                DataHandler.ReleaseTrackedInteraction(ia);
                            }
                            try { UnityEngine.Object.Destroy(ph.gameObject); sb.AppendLine("объект-заполнитель удалён"); }
                            catch (Exception ex) { sb.AppendLine("объект-заполнитель не удалён: " + ex.Message); }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                sb.AppendLine("проба упала: " + ex);
            }

            try
            {
                File.WriteAllText(Path.Combine(dir, "placeholder_probe.txt"), sb.ToString(), new UTF8Encoding(false));
                Plugin.Log.LogInfo("[i18n] проба заполнителя записана -> placeholder_probe.txt");
            }
            catch { }
        }

        private static string RenderAfterFix(Interaction ia, CondOwner us, CondOwner ph)
        {
            PlaceholderNamePatch.Rename(ph);
            return Render(ia, us, ph);
        }

        private static string Render(Interaction ia, CondOwner us, CondOwner ph)
        {
            ia.objUs = us;
            ia.objThem = ph;
            return GrammarUtils.GenerateDescription(ia, true);
        }

        // Деталь для пробы: сначала ищем что-то похожее на баллон/канистру (как в жалобе),
        // иначе берём первый объект с настоящим item def.
        private static CondOwner FindPart(CondOwner crew)
        {
            CondOwner any = null;
            var all = Resources.FindObjectsOfTypeAll<CondOwner>();
            if (all == null) return null;
            for (int i = 0; i < all.Length; i++)
            {
                CondOwner co = all[i];
                if ((UnityEngine.Object)(object)co == (UnityEngine.Object)null) continue;
                if ((UnityEngine.Object)(object)co == (UnityEngine.Object)(object)crew) continue;
                if (string.IsNullOrEmpty(co.strName) || co.strName.IndexOf("_Placeholder", StringComparison.Ordinal) >= 0) continue;
                if (co.HasCond("IsPlaceholder")) continue;
                if (string.IsNullOrEmpty(co.strItemDef)) continue;
                if (!co.gameObject.scene.IsValid()) continue;
                string n = co.strName;
                if (n.IndexOf("Bottle", StringComparison.OrdinalIgnoreCase) >= 0
                    || n.IndexOf("Canister", StringComparison.OrdinalIgnoreCase) >= 0
                    || n.IndexOf("Tank", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return co;
                }
                if ((UnityEngine.Object)(object)any == (UnityEngine.Object)null) any = co;
            }
            return any;
        }
    }
}
#endif
