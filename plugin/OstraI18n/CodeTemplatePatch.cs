using System;
using System.Collections.Generic;
using HarmonyLib;

namespace OstraI18n
{
    /// Движок собирает часть описаний В КОДЕ, а не в JSON, поэтому оверлей
    /// контента их не видит и они остаются английскими. Самый частый случай:
    /// Installables.Create создаёт служебное взаимодействие «готово» с
    /// strDesc = "[us] is done." -- оно попадает в журнал действий (на сейве
    /// это 1823 взаимодействия из 11096).
    ///
    /// Правка не в коде, а данными: pak.json -> "codeTemplates" переводит
    /// английский литерал в наш шаблон ("[us] [finishes]."), дальше работает
    /// обычный разбор токенов -- с лицом, падежом и прочим.
    internal static class CodeTemplatePatch
    {
        internal static void Init(Harmony harmony)
        {
            var target = AccessTools.Method(typeof(Installables), "Create", new[] { typeof(JsonInstallable) });
            if (target == null)
            {
                Plugin.Log.LogWarning("[i18n] CodeTemplatePatch: Installables.Create не найден, шаблоны из кода не переводятся");
                return;
            }
            harmony.Patch(target, postfix: new HarmonyMethod(typeof(CodeTemplatePatch), nameof(Postfix)));
            Plugin.Log.LogInfo("[i18n] шаблоны из кода: патч на Installables.Create поставлен");
        }

        private static void Postfix(JsonInstallable ji)
        {
            try
            {
                if (ji == null) return;
                var map = LangPack.CodeTemplates;
                if (map == null || map.Count == 0) return;
                string key = ji.strFinishInteraction;
                if (string.IsNullOrEmpty(key)) key = "MS" + ji.strName;
                JsonInteraction ia;
                if (string.IsNullOrEmpty(key) || DataHandler.dictInteractions == null
                    || !DataHandler.dictInteractions.TryGetValue(key, out ia) || ia == null) return;
                string translated;
                if (ia.strDesc == null || !map.TryGetValue(ia.strDesc, out translated)) return;
                ia.strDesc = translated;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[i18n] шаблон из кода не переведён: " + ex.Message);
            }
        }
    }
}
