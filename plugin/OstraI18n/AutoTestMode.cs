#if OSTRA_DEV_HARNESS
using System;
using System.Collections;
using System.Collections.Generic;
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

        // Журнал действий: в CondOwner.aMessages (List<JsonLogMessage>) движок копит строки
        // взаимодействий с nLogging:1 -- ровно те тексты, что игрок видит в журнале
        // ("[us] [is] going to install [them]." и т.п.). Пишем каждую новую строку в
        // action_log.txt рядом с плагином: по нему и проверяется локализация в бою.
        private static StreamWriter _actions;
        private static bool _actionsWarned;
        private static int _actionLines;
        private static readonly HashSet<string> _seenActions = new HashSet<string>(StringComparer.Ordinal);

        private static void CollectJournal()
        {
            try
            {
                if (_actions == null)
                {
                    string dir = Path.GetDirectoryName(typeof(AutoTestMode).Assembly.Location);
                    _actions = new StreamWriter(Path.Combine(dir, "action_log.txt"), false, new System.Text.UTF8Encoding(false));
                    _actions.AutoFlush = true;
                    _actions.WriteLine("# журнал действий персонажа (CondOwner.aMessages), автотест x16 + АВТО");
                }
                CondOwner cur = CrewSim.GetSelectedCrew();
                List<JsonLogMessage> msgs = cur != null ? cur.aMessages : null;
                if (msgs == null) return;
                for (int i = 0; i < msgs.Count; i++)
                {
                    JsonLogMessage m = msgs[i];
                    if (m == null) continue;
                    string id = !string.IsNullOrEmpty(m.strName) ? m.strName : (i + "@" + m.fTime.ToString("0.0"));
                    if (!_seenActions.Add(id)) continue;
                    string text = !string.IsNullOrEmpty(m.strMessage) ? m.strMessage : (m.strMessageShort ?? "");
                    _actions.WriteLine("[" + m.fTime.ToString("0.0") + "] " + text.Replace("\r", " ").Replace("\n", " "));
                    // Короткая строка журнала -- отдельное поле: по ней видно,
                    // что именно капсит движок («Получает Ободрение»), а что
                    // приходит из шаблона. Без неё не понять, где править.
                    if (!string.IsNullOrEmpty(m.strMessageShort) && m.strMessageShort != text)
                        _actions.WriteLine("    кратко: " + m.strMessageShort.Replace("\r", " ").Replace("\n", " "));
                    _actionLines++;
                }
            }
            catch (Exception ex)
            {
                if (!_actionsWarned)
                {
                    _actionsWarned = true;
                    Plugin.Log.LogWarning("[i18n] autotest: журнал действий недоступен: " + ex.Message);
                }
            }
        }

        private static void CloseJournal()
        {
            try { if (_actions != null) { _actions.Flush(); _actions.Dispose(); _actions = null; } } catch { }
        }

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

                CollectJournal();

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
                        + ", журнал " + _actionLines + " строк, дамп " + CountDumpLines() + " строк");
                }
            }

            CollectJournal();
            CloseJournal();
            CrewSim.ResetTimeScale();
            string report = "автотест: " + _seconds.ToString("0") + " с реального времени на x16,"
                + " сбросов скорости " + speedFixes + ", возвратов в АВТО " + autoFixes
                + ", журнал действий " + _actionLines + " строк"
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
