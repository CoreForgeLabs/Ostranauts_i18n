using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using HarmonyLib;
using Ostranauts.Components;
using TMPro;

namespace OstraI18n
{
    // Исправления текста, который движок не пропускает через таблицу локализации:
    //  * GetMessageLog приклеивает "(xN)" вплотную к точке;
    //  * AddFailReason получает английскую причину, зашитую литералом в Interaction.cs;
    //  * ProgressBar берёт полное название занятия, обрезая его по ширине плашки.
    internal static class RuntimeTextPatch
    {
        private static readonly Regex RepeatCounter = new Regex(@"([.!?…])(\(x\d+\))", RegexOptions.Compiled);
        private static FieldInfo _progressLabel;
        private static readonly Dictionary<ProgressBar, float> LabelBaseFontSize = new Dictionary<ProgressBar, float>();

        public static void Init(Harmony harmony)
        {
            if (harmony == null) return;
            PatchMessageLog(harmony);
            PatchFailReason(harmony);
            PatchProgressLabel(harmony);
        }

        private static void PatchMessageLog(Harmony harmony)
        {
            try
            {
                MethodInfo target = AccessTools.Method(typeof(CondOwner), "GetMessageLog", new[] { typeof(int) });
                if (target == null) { Plugin.Log.LogWarning("[i18n] счётчик повторов: CondOwner.GetMessageLog не найден"); return; }
                MethodInfo postfix = AccessTools.Method(typeof(RuntimeTextPatch), nameof(MessageLogPostfix));
                harmony.Patch(target, postfix: new HarmonyMethod(postfix));
                Plugin.Log.LogInfo("[i18n] счётчик повторов: пробел перед (xN) включён");
            }
            catch (Exception ex) { Plugin.Log.LogWarning("[i18n] счётчик повторов: патч не поставлен: " + ex.Message); }
        }

        // Движок склеивает "Сообщение.(x7)" без пробела. Правим только отображаемую строку,
        // не накопленные записи журнала. Текст вокруг счётчика, включая rich-text, сохраняется.
        private static void MessageLogPostfix(ref string __result)
        {
            if (string.IsNullOrEmpty(__result)) return;
            try { __result = RepeatCounter.Replace(__result, "$1 $2"); }
            catch (Exception ex) { Plugin.Log.LogWarning("[i18n] счётчик повторов: " + ex.Message); }
        }

        private static void PatchFailReason(Harmony harmony)
        {
            try
            {
                MethodInfo target = AccessTools.Method(typeof(Interaction), "AddFailReason", new[] { typeof(string), typeof(string) });
                if (target == null) { Plugin.Log.LogWarning("[i18n] причины отказа: Interaction.AddFailReason не найден"); return; }
                MethodInfo prefix = AccessTools.Method(typeof(RuntimeTextPatch), nameof(FailReasonPrefix));
                harmony.Patch(target, prefix: new HarmonyMethod(prefix));
                Plugin.Log.LogInfo("[i18n] причины отказа: перевод зашитых строк включён");
            }
            catch (Exception ex) { Plugin.Log.LogWarning("[i18n] причины отказа: патч не поставлен: " + ex.Message); }
        }

        // Некоторые причины (например, "Items required first. Adding tasks now.") переданы
        // литералом в обход DataHandler.GetString. Если точный ключ есть в strings.json,
        // подменяем его до того, как Interaction сложит английскую строку в FailReasons.
        private static void FailReasonPrefix(ref string strReason)
        {
            if (string.IsNullOrEmpty(strReason)) return;
            try
            {
                if (LangPack.Strings.TryGetValue(strReason, out string translated) && !string.IsNullOrEmpty(translated) && translated != strReason)
                    strReason = translated;
            }
            catch (Exception ex) { Plugin.Log.LogWarning("[i18n] причины отказа: " + ex.Message); }
        }

        private static void PatchProgressLabel(Harmony harmony)
        {
            try
            {
                MethodInfo target = AccessTools.Method(typeof(ProgressBar), "Activate", new[] { typeof(float), typeof(bool), typeof(Interaction) });
                if (target == null) { Plugin.Log.LogWarning("[i18n] подписи прогресса: ProgressBar.Activate не найден"); return; }
                _progressLabel = AccessTools.Field(typeof(ProgressBar), "text");
                if (_progressLabel == null) { Plugin.Log.LogWarning("[i18n] подписи прогресса: поле ProgressBar.text не найдено"); return; }
                MethodInfo postfix = AccessTools.Method(typeof(RuntimeTextPatch), nameof(ProgressPostfix));
                harmony.Patch(target, postfix: new HarmonyMethod(postfix));
                Plugin.Log.LogInfo("[i18n] подписи прогресса: короткие надписи включены");
            }
            catch (Exception ex) { Plugin.Log.LogWarning("[i18n] подписи прогресса: патч не поставлен: " + ex.Message); }
        }

        // Полные названия занятий остаются в списках задач; на маленькой плашке над
        // персонажем показываем короткую форму из strings.json (ключ ProgressBadge_<id>).
        // Это только отображение: interaction.strTitle не изменяем.
        private static void ProgressPostfix(ProgressBar __instance, Interaction interaction)
        {
            if (__instance == null || interaction == null) return;
            try
            {
                TMP_Text label = _progressLabel.GetValue(__instance) as TMP_Text;
                if (label == null) return;
                if (!LabelBaseFontSize.TryGetValue(__instance, out float baseSize) || baseSize <= 0f)
                {
                    baseSize = label.fontSize;
                    LabelBaseFontSize[__instance] = baseSize;
                }
                // Плашка переиспользуется разными действиями: каждый раз возвращаем её обычный размер.
                label.fontSize = baseSize;
                if (string.IsNullOrEmpty(interaction.strName)) return;
                if (!LangPack.Strings.TryGetValue("ProgressBadge_" + interaction.strName, out string shortLabel) || string.IsNullOrEmpty(shortLabel)) return;
                label.text = shortLabel;
                // «Вспоминает» длиннее остальных подписей: слегка уменьшаем только её шрифт,
                // чтобы слово целиком поместилось в ту же плашку, а не обрезалось после 8 букв.
                if (shortLabel.Length > 8)
                {
                    float scale = Math.Max(0.78f, 8f / shortLabel.Length);
                    label.fontSize = baseSize * scale;
                }
            }
            catch (Exception ex) { Plugin.Log.LogWarning("[i18n] подпись прогресса: " + ex.Message); }
        }
    }
}
