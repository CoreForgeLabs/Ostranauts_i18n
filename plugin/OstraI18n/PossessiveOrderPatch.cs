using System;
using System.Reflection;
using HarmonyLib;

namespace OstraI18n
{
    // Порядок слов притяжательного падежа: "[them-pos] семье" по-русски звучит как
    // "семье Кассандры Коста", то есть имя идёт ПОСЛЕ существительного, а в шаблоне
    // токен стоит перед ним. Шаблон -- данные игры, переставить токен нельзя,
    // поэтому имя помечается маркерами (Patches), а здесь, на готовой строке,
    // переносится за следующее слово. Сама логика -- в ядре (Core.PossessiveOrder),
    // чтобы её покрывали тесты; тут только точка перехвата.
    //
    // Местоимения не помечаются: "о её семье" -- верный порядок.
    internal static class PossessiveOrderPatch
    {
        public static string Wrap(string text)
        {
            return OstraI18n.Core.PossessiveOrder.Wrap(text);
        }

        public static void Init(Harmony harmony)
        {
            if (harmony == null) return;
            var postfix = new HarmonyMethod(typeof(PossessiveOrderPatch).GetMethod(nameof(Postfix), BindingFlags.Static | BindingFlags.NonPublic));
            try
            {
                var withLog = AccessTools.Method(typeof(GrammarUtils), "GenerateDescription", new[] { typeof(Interaction), typeof(bool) });
                var plain = AccessTools.Method(typeof(GrammarUtils), "GenerateDescription", new[] { typeof(Interaction) });
                if (withLog != null) harmony.Patch(withLog, postfix: postfix);
                if (plain != null) harmony.Patch(plain, postfix: postfix);
                Plugin.Log.LogInfo("[i18n] порядок притяжательных: GenerateDescription=" + (withLog != null) + ", GenerateDescription()=" + (plain != null));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[i18n] порядок притяжательных не подключён: " + ex.Message);
            }
        }

        private static void Postfix(ref string __result)
        {
            try { __result = OstraI18n.Core.PossessiveOrder.Fix(__result); } catch { }
        }
    }
}
