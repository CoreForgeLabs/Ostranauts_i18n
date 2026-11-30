using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace OstraI18n
{
    // Объект-заполнитель (Placeholder) живёт только пока деталь устанавливают. Его данные
    // копируются из заглушки "Placeholder" (DataHandler.GetCOPlaceholder), поэтому в
    // подписях он назывался заглушкой: текст "[us] [is] going to install [them]."
    // превращался в "Вы собираетесь установить заполнитель", хотя деталь известна --
    // Placeholder.Init кладёт её def в strPlaceholderInstallFinish.
    //
    // правим подпись сразу после создания объекта: короткое и полное имя берём из
    // перевода самой детали. strName (id) не трогаем -- по нему идут все поиски.
    internal static class PlaceholderNamePatch
    {
        private static bool _warned;
        private static int _renamed;
        private static int _logged;

        public static void Init(Harmony harmony)
        {
            if (harmony == null) return;
            try
            {
                MethodInfo target = AccessTools.Method(typeof(DataHandler), "GetCOPlaceholder");
                if (target == null)
                {
                    Plugin.Log.LogWarning("[i18n] заполнитель: DataHandler.GetCOPlaceholder не найден, подпись не правим");
                    return;
                }
                MethodInfo postfix = AccessTools.Method(typeof(PlaceholderNamePatch), nameof(Postfix), new[] { typeof(CondOwner) });
                harmony.Patch(target, postfix: new HarmonyMethod(postfix));
                Plugin.Log.LogInfo("[i18n] подпись объекта-заполнителя: патч поставлен");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[i18n] заполнитель: патч не поставлен: " + ex.Message);
            }
        }

        private static void Postfix(CondOwner __result)
        {
            try { Rename(__result); }
            catch (Exception ex)
            {
                if (_warned) return;
                _warned = true;
                Plugin.Log.LogWarning("[i18n] заполнитель: подпись не поправлена: " + ex.Message);
            }
        }

        internal static bool Rename(CondOwner co)
        {
            if ((UnityEngine.Object)(object)co == (UnityEngine.Object)null) return false;
            string def = co.strPlaceholderInstallFinish;
            if (string.IsNullOrEmpty(def)) return false;

            string shortName = DataHandler.GetCOShortName(def);
            if (string.IsNullOrEmpty(shortName) || shortName == def) return false;   // перевода нет -- не трогаем

            string friendly = DataHandler.GetCOFriendlyName(def);
            if (string.IsNullOrEmpty(friendly) || friendly == def) friendly = shortName;

            co.strNameShort = shortName;
            co.strNameFriendly = friendly;
            _renamed++;
            if (_logged < 12)
            {
                _logged++;
                Plugin.Log.LogInfo("[i18n] заполнитель подписан деталью: " + def + " -> \"" + shortName + "\" (\"" + friendly + "\")");
            }
            return true;
        }
    }
}
