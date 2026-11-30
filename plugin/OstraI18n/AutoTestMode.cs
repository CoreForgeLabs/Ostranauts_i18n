#if OSTRA_DEV_HARNESS
using System;
using System.Collections;
using System.IO;
using UnityEngine;

namespace OstraI18n
{
    // ==== Автотест игры: x16 и АВТО (для смоук-тестов и наполнения дампа) ====
    // Флаг autotest.flag рядом с плагином (содержимое -- сколько реальных секунд
    // гонять, по умолчанию 240) включает после загрузки сейва:
    //   - Time.timeScale = 16 (CrewSim.ResetTimeScale + 4 x TimeScaleMult(2)) --
    //     x16 это предел движка, TimeScaleMult клампит 0.25..16 (CrewSim.cs:5974);
    //   - АВТО у выбранного персонажа (CrewSim.AIManual(false) снимает IsAIManual),
    //     чтобы экипаж работал сам и в игре реально срабатывали тексты.
    // Скорость и АВТО перепроверяются каждую секунду: движок сбрасывает timeScale
    // на событиях (CrewSim.ResetTimeScale), а персонаж может быть переизбран.
    // Ждём реальными секундами (WaitForSecondsRealtime): обычный WaitForSeconds в
    // 16 раз короче, и тест закончился бы раньше, чем загрузился сейв.
    internal static class AutoTestMode
    {
        private const float MaxWaitCrewSeconds = 240f;
        private const float DefaultSeconds = 240f;
        private const float TargetScale = 16f;

        private static string _flag;
        private static float _seconds = DefaultSeconds;

        public static void Start(MonoBehaviour host)
        {
            _flag = FindFlag(out _seconds);
            if (_flag == null) return;
            try { host.StartCoroutine(Run()); }
            catch (Exception ex) { Plugin.Log.LogWarning("[i18n] autotest: не удалось запустить: " + ex.Message); }
        }

        private static string FindFlag(out float seconds)
        {
            seconds = DefaultSeconds;
            try
            {
                string pluginDir = Path.GetDirectoryName(typeof(AutoTestMode).Assembly.Location);
                var candidates = new System.Collections.Generic.List<string>();
                if (!string.IsNullOrEmpty(pluginDir))
                {
                    candidates.Add(Path.Combine(pluginDir, "autotest.flag"));
                    string parent = Path.GetDirectoryName(pluginDir);
                    if (!string.IsNullOrEmpty(parent)) candidates.Add(Path.Combine(parent, "autotest.flag"));
                }
                foreach (string c in candidates)
                {
                    if (!File.Exists(c)) continue;
                    string text = null;
                    try { text = File.ReadAllText(c).Trim(); } catch { }
                    int parsed;
                    if (!string.IsNullOrEmpty(text) && int.TryParse(text, out parsed) && parsed > 0)
                    {
                        seconds = parsed;
                    }
                    return c;
                }
            }
            catch { }
            return null;
        }

        private static IEnumerator Run()
        {
            Plugin.Log.LogInfo("[i18n] autotest: флаг " + _flag + ", гоняем " + _seconds + " с реального времени");

            float waited = 0f;
            while (waited < MaxWaitCrewSeconds && CrewSim.GetSelectedCrew() == null)
            {
                yield return new WaitForSecondsRealtime(1f);
                waited += 1f;
            }

            CondOwner crew = CrewSim.GetSelectedCrew();
            if (crew == null)
            {
                Plugin.Log.LogWarning("[i18n] autotest: персонаж не появился за " + MaxWaitCrewSeconds + " с, тест отменён");
                yield break;
            }

            CrewSim.ResetTimeScale();
            for (int i = 0; i < 4; i++) CrewSim.TimeScaleMult(2f);
            CrewSim.AIManual(false);
            Plugin.Log.LogInfo("[i18n] autotest: старт -- персонаж " + crew.name + ", timeScale " + Time.timeScale
                + ", АВТО включён (ждём " + waited.ToString("0") + " с загрузки)");

            float elapsed = 0f;
            float lastLog = 0f;
            int speedFixes = 0;
            int autoFixes = 0;

            while (elapsed < _seconds)
            {
                yield return new WaitForSecondsRealtime(1f);
                elapsed += 1f;

                if (Time.timeScale < TargetScale - 0.5f)
                {
                    CrewSim.ResetTimeScale();
                    for (int i = 0; i < 4; i++) CrewSim.TimeScaleMult(2f);
                    speedFixes++;
                }

                if (elapsed % 15f < 1f)
                {
                    CrewSim.AIManual(false);
                }

                if (elapsed - lastLog >= 30f)
                {
                    lastLog = elapsed;
                    CondOwner cur = CrewSim.GetSelectedCrew();
                    Plugin.Log.LogInfo("[i18n] autotest: " + elapsed.ToString("0") + "/" + _seconds.ToString("0")
                        + " с, timeScale " + Time.timeScale
                        + ", персонаж " + (cur != null ? cur.name : "<нет>")
                        + ", сбросов скорости " + speedFixes + ", возвратов в АВТО " + autoFixes
                        + ", дамп " + CountDumpLines() + " строк");
                }
            }

            CrewSim.ResetTimeScale();
            string report = "автотест: " + _seconds.ToString("0") + " с реального времени на x16,"
                + " сбросов скорости " + speedFixes + ", возвратов в АВТО " + autoFixes
                + ", untranslated_dump " + CountDumpLines() + " строк";
            Plugin.Log.LogInfo("[i18n] " + report);
            try
            {
                if (Plugin.Diag)
                {
                    string dir = Path.GetDirectoryName(typeof(AutoTestMode).Assembly.Location);
                    File.WriteAllText(Path.Combine(dir, "autotest_report.txt"), report + Environment.NewLine);
                }
            }
            catch { }

            try { File.Delete(_flag); _flag = null; } catch { }
        }

        // Сколько строк накопилось в live-дампе непереведённого (I18n.cs).
        private static int CountDumpLines()
        {
            try
            {
                string dir = Path.GetDirectoryName(typeof(AutoTestMode).Assembly.Location);
                string path = Path.Combine(dir, "untranslated_dump.txt");
                if (!File.Exists(path)) return 0;
                return File.ReadAllLines(path).Length;
            }
            catch { return 0; }
        }
    }
}
#endif
