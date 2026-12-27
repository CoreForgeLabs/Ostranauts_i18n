using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
#if BEPINEX_V6
using BepInEx.Unity.Mono;
#endif
using HarmonyLib;
using UnityEngine;

namespace OstraI18n
{
    [BepInPlugin(GUID, Name, Version)]
    public class Plugin : BaseUnityPlugin
    {
        public const string GUID = "com.coreforge.ostra.i18n";
        public const string Name = "OstraI18n";
        public const string Version = "2.4";

        internal static Plugin Instance;
        internal static ManualLogSource Log;
        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<string> Language;
        internal static ConfigEntry<string> DataDir;
        internal static ConfigEntry<bool> FormalYou;
        internal static ConfigEntry<bool> QaMode;
        internal static ConfigEntry<bool> Diagnostics;

        // Отладочные отчёты (selftest_*, modprobe, fontprobe, untranslated_dump,
        // ui_fit_report) -- инструмент разработки. У игрока в папке плагина они
        // не появляются: без Diagnostics=true ничего не пишется на диск.
        internal static bool Diag { get { return Diagnostics != null && Diagnostics.Value; } }
        private static SynchronizationContext unitySync;

        private void Awake()
        {
            Instance = this;
            Application.runInBackground = true; // session-0/headless: keep player loop pumping without window focus
            Log = Logger;
            Enabled = Config.Bind("General", "Enabled", true, "Master switch. false = vanilla game.");
            Language = Config.Bind("General", "Language", "ru", "Target language code (ru, en).");
            DataDir = Config.Bind("General", "DataDir", Path.Combine(Paths.PluginPath, "OstraI18n"), "Folder with language packs.");
            FormalYou = Config.Bind("General", "FormalYou", false, "true = vy-form for player address.");
            QaMode = Config.Bind("General", "QaMode", false, "true = псевдоязык [[...]] поверх переводов, для поиска непокрытых строк.");
            Diagnostics = Config.Bind("General", "Diagnostics", false,
                "true = писать отладочные отчёты (selftest_*, modprobe, fontprobe, untranslated_dump, ui_fit_report) в папку плагина.");

            // RUNSAVE.bat: если рядом с плагином лежит autoload.flag, после появления
            // главного меню грузим самое свежее сохранение. Работает и при Enabled=false —
            // это сервисная функция для смоук-тестов, а не часть локализации.
#if OSTRA_DEV_HARNESS
            // Отладочный обвязчик: x16 + АВТО для смоук-тестов. В релиз не входит.
            try { AutoTestMode.Start(this); }
            catch (Exception) { }
            try { PlaceholderProbe.Start(this); }
            catch (Exception) { }
            try { GrammarProbe.Start(this); }
            catch (Exception) { }
#endif

            try { AutoLoadSave.Start(this); }
            catch (Exception ex) { Log.LogWarning("[i18n] autoload start failed: " + ex.Message); }

            if (!Enabled.Value) { Log.LogInfo("[i18n] disabled by config"); return; }

            try { LangPack.Load(DataDir.Value, Language.Value, FormalYou.Value); }
            catch (Exception ex) { Log.LogError("[i18n] data load failed, plugin off: " + ex); return; }

            int ok = 0, failed = 0;
            PatchRunner.ApplyAll(ref ok, ref failed);
            VersionGuard.CheckAndLog(Log);
            try
            {
                I18n.Diagnostics = Diagnostics.Value;   // ДО Init: от него зависит untranslated_dump.txt
                I18n.Init(DataDir.Value, LangPack.Code);
                I18n.QaMode = QaMode.Value;
                if (LiteralPatcher.LoadCatalog(DataDir.Value) > 0)
                    LiteralPatcher.ApplyAll(new Harmony(GUID + ".literals"));
            }
            catch (Exception ex) { Log.LogError("[i18n] literals failed: " + ex); }
            try
            {
                if (PrefabBinder.LoadCatalog(DataDir.Value) > 0)
                {
                    PrefabBinder.BindScenes();
                    PrefabBinder.ApplyAssetHook(new Harmony(GUID + ".prefabs"));
                }
            }
            catch (Exception ex) { Log.LogError("[i18n] prefab binder failed: " + ex); }
            try { ContentOverlay.Init(DataDir.Value, LangPack.Code, new Harmony(GUID + ".content")); }
            catch (Exception ex) { Log.LogError("[i18n] content overlay init failed: " + ex); }
            try { CloneOverlay.Init(DataDir.Value, LangPack.Code, new Harmony(GUID + ".clones")); }
            catch (Exception ex) { Plugin.Log.LogWarning("[i18n] клоны-оверлей не инициализирован: " + ex.Message); }
            try { ManualAssets.Init(DataDir.Value, LangPack.Code, new Harmony(GUID + ".manuals")); }
            catch (Exception ex) { Log.LogError("[i18n] manual assets init failed: " + ex); }
            try { ImagePatcher.Init(DataDir.Value, LangPack.Code, new Harmony(GUID + ".images")); }
            catch (Exception ex) { Log.LogError("[i18n] image patcher init failed: " + ex); }
            try { PlaceholderNamePatch.Init(new Harmony(GUID + ".placeholder")); }
            catch (Exception ex) { Log.LogWarning("[i18n] подпись заполнителя: " + ex.Message); }
            try { CodeTemplatePatch.Init(new Harmony(GUID + ".codetpl")); }
            catch (Exception ex) { Log.LogWarning("[i18n] шаблоны из кода: " + ex.Message); }
            try { PossessiveOrderPatch.Init(new Harmony(GUID + ".posorder")); }
            catch (Exception ex) { Log.LogWarning("[i18n] порядок притяжательных: " + ex.Message); }
            try { RuntimeTextPatch.Init(new Harmony(GUID + ".runtimetext")); }
            catch (Exception ex) { Log.LogWarning("[i18n] текст движка: " + ex.Message); }
            try { TransitLabels.Init(DataDir.Value, LangPack.Code, new Harmony(GUID + ".transit")); }
            catch (Exception ex) { Log.LogWarning("[i18n] метро: " + ex.Message); }
            try { MenuLanguageAstronaut.Init(DataDir.Value); }
            catch (Exception ex) { Log.LogError("[i18n] menu language astronaut init failed: " + ex); }
            if (QaMode.Value)
            {
                LocalizedText.OverflowReportPath = Path.Combine(Paths.PluginPath, "OstraI18n", "overflow_report.tsv");
                File.WriteAllText(LocalizedText.OverflowReportPath, "key\tpath\twidth\theight\n");
            }
            Log.LogInfo("[i18n] OstraI18n " + Version + ": " + ok + " patches ok, " + failed + " failed/skipped, lang=" + Language.Value);

            unitySync = SynchronizationContext.Current;
            Log.LogInfo("[i18n] unity sync context: " + (unitySync != null ? unitySync.GetType().FullName : "NULL"));

            // Фоновый прогон self-тестов нужен только при диагностике: он пишет
            // файлы в папку плагина и держит поток.
            if (Diag)
            {
                var th = new Thread(Orchestrator) { IsBackground = true, Name = "OstraI18nOrchestrator" };
                th.Start();
            }
        }

        private void Update()
        {
            if (Diag) try { FontDiag.Tick(); } catch { }
            // Покрытие шрифтов работает всегда: русский текст не должен рисоваться
            // шрифтом, в котором нет кириллицы (иначе «З» и другие буквы выпадают
            // из гарнитуры). Свой шаг внутри, тяжёлого в простое нет.
            try { FontCoverage.Tick(); } catch { }
        }

        private void Start()
        {
            if (!Diag) return;
            try { File.WriteAllText(Path.Combine(DataDir.Value, "start_marker.txt"), "Start() ok " + DateTime.Now.ToString("HH:mm:ss")); }
            catch { }
            Log.LogInfo("[i18n] Start() fired");
        }

        private void Orchestrator()
        {
            try { StaticHarness(); } catch (Exception ex) { try { Log.LogError("[i18n] static harness outer: " + ex); } catch { } }

            // Mod probe: verify the OstraRU mod actually overrode game strings
            try { ModProbe(); } catch (Exception ex) { try { Log.LogError("[i18n] mod probe outer: " + ex); } catch { } }

            // Font probe on main thread, retry-post until the file appears (main thread may be busy loading data)
            var probeFile = Path.Combine(DataDir.Value, "fontprobe.txt");
            for (int attempt = 0; attempt < 12; attempt++)
            {
                Thread.Sleep(20000);
                try { if (File.Exists(probeFile) && File.ReadAllText(probeFile).Contains("PROBE DONE")) break; } catch { }
                PostToMain("font-probe", FontProbeBody);
            }

            // Live test: poll up to 15 min for a real game session
            int waited = 0;
            while (waited < 900000)
            {
                try { if (DataHandler.mapCOs != null && DataHandler.mapCOs.Count > 10) break; } catch { }
                Thread.Sleep(5000); waited += 5000;
            }
            PostToMain("live-self-test", LiveTestBody);
            PostToMain("conditions-dump", DumpConditionDescriptions, true);
            PostToMain("data-dump", DumpDataStrings, true);
        }

        private static void PostToMain(string label, Action body, bool quiet = false)
        {
            try
            {
                if (unitySync != null)
                {
                    unitySync.Post(_ =>
                    {
                        try { body(); }
                        catch (Exception ex) { try { Log.LogError("[i18n] " + label + " body failed: " + ex); } catch { } }
                    }, null);
                    if (!quiet) Log.LogInfo("[i18n] posted " + label + " to main thread");
                }
                else
                {
                    Log.LogWarning("[i18n] no sync context; running " + label + " on background thread (risky)");
                    body();
                }
            }
            catch (Exception ex) { try { Log.LogError("[i18n] PostToMain " + label + ": " + ex); } catch { } }
        }

        // ---------------- static harness (background thread, no Unity API) ----------------
        private static void StaticHarness()
        {
            var outStatic = Path.Combine(DataDir.Value, "selftest_static.txt");
            var sw = new System.Text.StringBuilder();
            sw.AppendLine("=== OstraI18n STATIC HARNESS (thread) ===");
            try
            {
                sw.AppendLine("t0 " + DateTime.Now.ToString("HH:mm:ss"));
                File.WriteAllText(outStatic, sw.ToString());

                int waitedMs = 0;
                while (waitedMs < 45000)
                {
                    if (GrammarUtils.partsOfSpeechStr != null && GrammarUtils.partsOfSpeechStr.Count > 0) break;
                    Thread.Sleep(1000); waitedMs += 1000;
                }
                sw.AppendLine("partsOfSpeechStr tables: " + (GrammarUtils.partsOfSpeechStr != null ? GrammarUtils.partsOfSpeechStr.Count : -1) + " after " + waitedMs + "ms");
                foreach (var c in new[] { "subj", "obj", "pos" })
                {
                    if (GrammarUtils.partsOfSpeechStr != null && GrammarUtils.partsOfSpeechStr.TryGetValue(c, out var row))
                        sw.AppendLine("table[" + c + "] = " + string.Join(",", row));
                }

                var ent = GrammarUtils.entityMap["us"];
                var tdSays = new TokenData { alias = "us", verbForms = new[] { "says", "say" } };
                var persons = new[] {
                    GrammarUtils.PronounInflection.First, GrammarUtils.PronounInflection.Second,
                    GrammarUtils.PronounInflection.ThirdMasculine, GrammarUtils.PronounInflection.ThirdFeminine,
                    GrammarUtils.PronounInflection.ThirdNeuter, GrammarUtils.PronounInflection.ThirdNeuterNonHuman };
                foreach (var pi in persons)
                {
                    ent.InflectionIndex = pi; ent.named = false; ent.lastSubjectiveWasPronoun = false;
                    GrammarUtils.insertNoLonger = false;
                    GrammarUtils.interactionOutput.Clear(); GrammarUtils.caret = -1;
                    GrammarUtils.Verb(tdSays);
                    sw.AppendLine("Verb[says] " + pi + " -> '" + GrammarUtils.interactionOutput + "'");
                }
                // named_forms.json is keyed by the condowners record ID; a miss here means
                // the log will print the nominative instead of the required case.
                foreach (var id in new[] { "SOCReminisce", "SOCThrowPass", "ItmHatch01Closed", "WoundHead", "Videotape" })
                    sw.AppendLine("acc[" + id + "] -> '" + (LangPack.Resolver != null ? LangPack.Resolver.Resolve(id, "<NO-TABLE-ENTRY>", "acc") : "<NO RESOLVER>") + "'");

                // verbs.json is keyed by the 3rd-person form ("gains"); the interaction-log
                // templates ask for the stem ("<verb:gain>"). Log both spellings so a key
                // mismatch shows up here instead of as raw English in the game log.
                foreach (var vk in new[] { "gain", "gains", "give", "gives", "take", "takes", "lose", "loses" })
                    sw.AppendLine("verbtag[" + vk + "] 3sg -> '" + Patches.VerbPresent(vk, 2, "<UNRESOLVED>") + "'");

                ent.InflectionIndex = GrammarUtils.PronounInflection.ThirdMasculine;
                GrammarUtils.insertNoLonger = true;
                GrammarUtils.interactionOutput.Clear(); GrammarUtils.caret = -1;
                GrammarUtils.Verb(tdSays);
                sw.AppendLine("Verb[says]+noLonger male -> '" + GrammarUtils.interactionOutput + "'");
                GrammarUtils.insertNoLonger = false;

                var tdIs = new TokenData { alias = "us", verbForms = new[] { "is", "are" } };
                GrammarUtils.interactionOutput.Clear(); GrammarUtils.caret = -1;
                GrammarUtils.Verb(tdIs);
                sw.AppendLine("Verb[is] male -> '" + GrammarUtils.interactionOutput + "' (empty = copula dropped, correct for RU)");

                foreach (var pi in new[] { GrammarUtils.PronounInflection.ThirdMasculine, GrammarUtils.PronounInflection.ThirdFeminine, GrammarUtils.PronounInflection.Second })
                {
                    ent.InflectionIndex = pi; ent.named = true;
                    GrammarUtils.interactionOutput.Clear(); GrammarUtils.caret = -1;
                    GrammarUtils.AttemptSubstitution(new TokenData { alias = "us", category = "subj" });
                    sw.AppendLine("Subj[" + pi + "] -> '" + GrammarUtils.interactionOutput + "'");
                    GrammarUtils.interactionOutput.Clear(); GrammarUtils.caret = -1;
                    GrammarUtils.AttemptSubstitution(new TokenData { alias = "us", category = "obj" });
                    sw.AppendLine("Obj[" + pi + "] -> '" + GrammarUtils.interactionOutput + "'");
                }
                ent.InflectionIndex = GrammarUtils.PronounInflection.Second;
                GrammarUtils.interactionOutput.Clear(); GrammarUtils.caret = -1;
                GrammarUtils.AttemptProperName(new TokenData { alias = "us" });
                sw.AppendLine("ProperName[you] -> '" + GrammarUtils.interactionOutput + "'");
                // --- новые механизмы: словарь основ кратких прилагательных,
                // правило "ы"->"и" после шипящих, @-сахар и предложные формы "н-".
                // Словарь основ (adjStems) проверяем напрямую: окончание "а" к
                // маскулинной форме без основы даёт "радиоактивена", и никакой
                // лицо-зависимый прогон этого не покажет.
                foreach (var pair in new[] {
                    new[] { "радиоактивен", "радиоактивн" },
                    new[] { "доволен", "довольн" },
                    new[] { "полон", "полн" },
                    new[] { "склонен", "склонн" },   // не должен совпасть с "преклонен"
                    new[] { "ухожен", "ухожен" },    // причастие: основа не меняется
                })
                {
                    var sbStem = new System.Text.StringBuilder(pair[0]);
                    bool replaced = Patches.TryReplaceAdjStemEnding(sbStem);
                    var stemGot = sbStem.ToString();
                    sw.AppendLine("stem[" + pair[0] + "] -> '" + stemGot + "' replaced=" + replaced +
                        (stemGot == pair[1] ? " OK" : " ОЖИДАЛОСЬ '" + pair[1] + "'"));
                }

                var endingProbes = new[] {
                    new object[] { "сведущ", GrammarUtils.PronounInflection.Second, "сведущи" },
                    new object[] { "хорош",  GrammarUtils.PronounInflection.Second, "хороши" },
                };
                foreach (var probe in endingProbes)
                {
                    ent.InflectionIndex = (GrammarUtils.PronounInflection)probe[1];
                    ent.named = true;
                    GrammarUtils.insertNoLonger = false;
                    GrammarUtils.interactionOutput.Clear(); GrammarUtils.caret = -1;
                    GrammarUtils.interactionOutput.Append((string)probe[0]);
                    GrammarUtils.AttemptSubstitution(new TokenData { alias = "us", category = "endsadj" });
                    var got = GrammarUtils.interactionOutput.ToString();
                    var want = (string)probe[2];
                    sw.AppendLine("endsadj[" + probe[0] + "] -> '" + got + "'" + (got == want ? " OK" : " ОЖИДАЛОСЬ '" + want + "'"));
                }
                ent.Reset();

                // @-сахар: падеж из предлога и предложные формы 3-го лица.
                sw.AppendLine("prepCases: " + LangPack.PrepCases.Count + " (у -> " +
                    (LangPack.PrepCases.TryGetValue("у", out var cU) ? cU : "НЕТ") + ")");
                string pAlias, pCase, pPrep;
                bool parsed = LangPack.Prepositions.TryParse("3rd@у", out pAlias, out pCase, out pPrep);
                sw.AppendLine("parse[3rd@у] -> " + parsed + " alias=" + pAlias + " case=" + pCase + " prep=" + pPrep);
                foreach (var c in new[] { "gen", "dat", "acc", "ins", "prep" })
                {
                    string baseForm, prepForm; bool missed;
                    OstraI18n.Core.PronounForms.TryResolve(LangPack.Pronouns, c, 2, false, out baseForm, out missed);
                    OstraI18n.Core.PronounForms.TryResolve(LangPack.Pronouns, c, 2, true, out prepForm, out missed);
                    sw.AppendLine("3rd[" + c + "] без предлога='" + baseForm + "' с предлогом='" + prepForm + "'");
                }
                sw.AppendLine("STATIC DONE");
            }
            catch (Exception ex) { sw.AppendLine("STATIC ERROR: " + ex); }
            try { File.WriteAllText(outStatic, sw.ToString()); } catch { }
            try { Log.LogInfo("[i18n] static self-test done -> " + outStatic); } catch { }
        }

        // ---------------- mod probe (background thread): did the OstraRU mod override game strings? ----------------
        private static void ModProbe()
        {
            var outFile = Path.Combine(DataDir.Value, "modprobe.txt");
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("=== OstraRU MOD PROBE ===");
            try
            {
                int waitedMs = 0;
                while (waitedMs < 180000)
                {
                    if (DataHandler.dictStrings != null && DataHandler.dictStrings.Count > 100) break;
                    Thread.Sleep(2000); waitedMs += 2000;
                }
                sb.AppendLine("dictStrings count: " + (DataHandler.dictStrings != null ? DataHandler.dictStrings.Count : -1) + " after " + waitedMs + "ms");
                sb.AppendLine("partsOfSpeechStr tables: " + (GrammarUtils.partsOfSpeechStr != null ? GrammarUtils.partsOfSpeechStr.Count : -1));
                string[] probeKeys = { "GUI_QUIT_DESCRIPTION", "GUI_QUIT_CONFIRM", "GUI_OPTIONS_SETTINGS", "GUI_OPTIONS_MODS", "GUI_TIME_PAUSE_TITLE", "GUI_HUD_LOG_TITLE" };
                foreach (var k in probeKeys)
                {
                    string val = "<missing>";
                    try { if (DataHandler.dictStrings != null && DataHandler.dictStrings.TryGetValue(k, out var v)) val = v; } catch { }
                    sb.AppendLine(k + " => " + val);
                }
                sb.AppendLine("MOD PROBE DONE");
            }
            catch (Exception ex) { sb.AppendLine("MOD PROBE ERROR: " + ex); }
            try { File.WriteAllText(outFile, sb.ToString()); } catch { }
            try { Log.LogInfo("[i18n] mod probe done -> modprobe.txt"); } catch { }
        }

        // ---------------- font probe (main thread via Post, read-only) ----------------
        private static void FontProbeBody()
        {
            var probeFile = Path.Combine(DataDir.Value, "fontprobe.txt");
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("=== FONT PROBE (entry marker) ===");
            try { File.WriteAllText(probeFile, sb.ToString()); } catch { }
            try
            {
                var texts = UnityEngine.Object.FindObjectsOfType<TMPro.TMP_Text>(true);
                sb.AppendLine("TMP_Text objects: " + texts.Length);
                var fonts = new System.Collections.Generic.List<TMPro.TMP_FontAsset>();
                foreach (var t in texts)
                {
                    try { if (t.font != null && !fonts.Contains(t.font)) fonts.Add(t.font); } catch { }
                }
                sb.AppendLine("distinct fonts in use: " + fonts.Count);
                foreach (var f in fonts)
                {
                    string src = "?";
                    try { src = f.sourceFontFile != null ? f.sourceFontFile.name : "?"; } catch { }
                    string mode = "?";
                    try { mode = f.atlasPopulationMode.ToString(); } catch { }
                    string hasYa = "?", hasA = "?", hasZhz = "?";
                    try { hasYa = f.HasCharacter('\u042F').ToString(); } catch { }
                    try { hasA = f.HasCharacter('\u0410').ToString(); } catch { }
                    try { hasZhz = f.HasCharacter('\u0436').ToString(); } catch { }
                    string fbNames = "";
                    try
                    {
                        if (f.fallbackFontAssetTable != null)
                            foreach (var fb in f.fallbackFontAssetTable)
                                if (fb != null) fbNames += fb.name + ";";
                    }
                    catch { }
                    sb.AppendLine("FONT: " + f.name + " | src=" + src + " | mode=" + mode + " | hasYa=" + hasYa + " hasA=" + hasA + " haszh=" + hasZhz + (fbNames.Length > 0 ? " | fallbacks: " + fbNames : ""));
                }
                try
                {
                    var def = TMPro.TMP_Settings.defaultFontAsset;
                    if (def != null)
                    {
                        string dmode = "?";
                        try { dmode = def.atlasPopulationMode.ToString(); } catch { }
                        sb.AppendLine("TMP default font: " + def.name + " | mode=" + dmode + " | hasYa=" + def.HasCharacter('\u042F'));
                    }
                }
                catch { }
                sb.AppendLine("PROBE DONE");
            }
            catch (Exception ex) { sb.AppendLine("PROBE ERROR: " + ex); }
            try { File.WriteAllText(probeFile, sb.ToString()); } catch { }
            try { Log.LogInfo("[i18n] font probe done -> fontprobe.txt"); } catch { }
        }

        // ---------------- live harness (main thread via Post, real CondOwners) ----------------
        private static void LiveTestBody()
        {
            var outLive = Path.Combine(DataDir.Value, "selftest_live.txt");
            var lw = new System.Text.StringBuilder();
            lw.AppendLine("=== OstraI18n LIVE TEST ===");
            try
            {
                lw.AppendLine("mapCOs count: " + (DataHandler.mapCOs != null ? DataHandler.mapCOs.Count : -1));
                CondOwner male = null, female = null, nb = null, nonhuman = null;
                foreach (var co in DataHandler.mapCOs.Values)
                {
                    try
                    {
                        if (male == null && co.HasCond("IsMale")) male = co;
                        else if (female == null && co.HasCond("IsFemale")) female = co;
                        else if (nb == null && co.HasCond("IsNB")) nb = co;
                        else if (nonhuman == null && !co.HasCond("IsHuman")) nonhuman = co;
                    }
                    catch { }
                    if (male != null && female != null && nb != null && nonhuman != null) break;
                }
                lw.AppendLine("male: " + (male != null ? male.ShortName : "NULL"));
                lw.AppendLine("female: " + (female != null ? female.ShortName : "NULL"));
                lw.AppendLine("nb: " + (nb != null ? nb.ShortName : "NULL"));
                lw.AppendLine("nonhuman: " + (nonhuman != null ? nonhuman.ShortName : "NULL"));

                var prep = typeof(DataHandler).GetMethod("PrepareInflectedString",
                    BindingFlags.NonPublic | BindingFlags.Static, null, new[] { typeof(object), typeof(string) }, null);
                if (prep == null) { lw.AppendLine("ABORT: PrepareInflectedString not found"); File.WriteAllText(outLive, lw.ToString()); return; }

                string[] templates = {
                    "[us-subj] [says] hello.",
                    "[us-subj] [says] hello. Then [us-subj] [waves] and [us-subj] [is] ready.",
                    "[us-subj] [was] late.",
                    "[us-subj] повысил[us-ends] навык.",
                    "[us-subj] [is] поврежден[us-endsadj].",
                    "[us-subj] пыта[us-endsrefl] уйти.",
                    "[them-subj] [wants] [us-obj] back.",
                    "[us] [waves] back.",
                    "I see [us-obj]. [us-subj] [smiles].",
                    "[us-subj] [wants] [us-obj] back.",
                    // Task 6.5: live-verify the 4 new synthetic pseudo-verb keys through the
                    // real production GrammarUtils.GetInflectedString path (no UI clicking --
                    // this harness already runs automatically at startup, see class comment
                    // above). "[us] [is] ready." above must stay unchanged (plain [is] regression
                    // check); these new lines confirm each new key routes through dictVerbs/
                    // VerbPrefix and renders its own distinct paradigm. All templates in this
                    // array are deliberately EN-only scaffolding (like every template above) --
                    // has.qual's real "У [x-gen] [has.qual] ..." convention (see verbs.json's
                    // has.qual _comment and the Task 6.5 report) belongs in actual RU translation
                    // data under langs/ru/data/, not hardcoded here as a Cyrillic literal; this
                    // template instead uses an EN placeholder ("AT") in the same slot purely to
                    // confirm has.qual drops silently with correct space handling, same as [is].
                    "[us-subj] [is.aux] dismantle [us-obj].",
                    "[us-subj] [is.cop] ready.",
                    "[us-subj] [has.obj] a crowbar.",
                    "AT [us-gen] [has.qual] mediocre piloting skills.",
                    // D-09: винительный падеж имени собственного. До правки тут
                    // выходило "I see Вен Фан" (именительный) вместо "Вен Фана";
                    // для женского имени на согласную склонения быть не должно.
                    "They give [us-obj] a crowbar.",
                    // Новые правила §5: двоякий предлог ставит падеж сам (в + глагол
                    // движения -> винительный, в + состояние -> предложный).
                    "[us-subj] [goes] [them@в].",
                    "[us-subj] [sits] [them@в].",
                    // Вид и императив: пометки на глагольном токене.
                    "[us-goes@pf] away.",
                    "[us-goes@ipf] away.",
                    "[us-takes@imp] it.",
                    // Числительное согласует слово за собой (1 / 2-4 / 5+).
                    "1 скрипов[x-num] here.",
                    "3 скрипов[x-num] here.",
                    "5 скрипов[x-num] here.",
                    // Благозвучие предлога в ГОТОВОЙ строке (без токенов).
                    "He said: о этом.",
                    "Иди с мной.",
                    // Падеж от предлога, написанного СЛОВОМ перед голым токеном
                    // (Core.WrittenPreposition). Раньше тут выходило "о он".
                    "[us-subj] [says] о [them].",
                    "[us-subj] [says] к [them].",
                    "[us-subj] [notes] про [them].",
                    "[us-subj] [says] с [them].",
                    // Тот же падеж, но на сущности, которая есть в стенде: [us]
                    // склоняется резолвером, поэтому видно и предлог, и форму.
                    "Они говорят о [us].",
                    "Они подошли к [us].",
                    "Они пришли без [us].",
                    "[us-subj] [says] о [us].",
                    // Рамки условий: именительный вместо творительного и
                    // глагольная рамка -- обе выживают вставку "больше не".
                    "[us-subj] [is] мужчина.",
                    "[us-subj] [feels] влечение к мужчинам.",
                    "[us-subj] [tires] от напряжения быстрее, чем большинство.",
                    // Склейки [алиас-глагол]: лицо берётся у алиаса (Patches.fusedVerbAlias),
                    // а не из InflectionIndex. Ожидаемо: «имеет ли она навыки»,
                    // «кричите вы», «предлагаете ему обязанности», «знает ли он рынок».
                    "[them-has] ли [them-subj] навыки.",
                    "[us-shouts] [us-subj], указывая на дверь.",
                    "[us-offers] [them-dat] обязанности на борту.",
                    "[3rd-has] ли [3rd-subj] доступ к рынку.",
                    "[them-subj] [them-needs] в помощи с ремонтом.",
                    // Возвратные ПАДЕЖНЫЕ категории (pack.json -> pronounCategories):
                    // «сам/сами» (reflexive) — усилительное, а объекта/падежа требует
                    // objrefl/datrefl/genrefl/insrefl/preprefl («себя/себе/собой»).
                    "[us] [considers] [us-objrefl] кем-то вроде сироты.",
                    "[us] [is] уверен[us-endsadj] в [us-preprefl].",
                    "[us] [says], сколько энергии у [us-genrefl].",
                    "[us] [says] что-то о проблемах у [us-genrefl] на работе.",
                    "Зачем так поступать с [us-insrefl]?",
                    // Регистр аббревиатуры в ГОТОВОЙ строке (TextCase.RestoreAcronymCase):
                    // игровой SetCase опускает первую букву, «ТВ» -> «тВ». Ожидаем «ТВ»
                    // в середине фразы и нетронутый «iPhone».
                    "Он смотрит на тВ и молчит.",
                    "iPhone лежит рядом с кПК."
                };
                foreach (var t in templates)
                {
                    try { prep.Invoke(null, new object[] { null, t }); }
                    catch (Exception ex) { lw.AppendLine("prep fail [" + t + "]: " + ex.Message); }
                }
                foreach (var t in templates)
                {
                    lw.AppendLine("TEMPLATE: " + t);
                    if (male != null) lw.AppendLine("  male: " + SafeInflect(t, male));
                    if (female != null) lw.AppendLine("  fem:  " + SafeInflect(t, female));
                    if (nb != null) lw.AppendLine("  nb:   " + SafeInflect(t, nb));
                    if (nonhuman != null) lw.AppendLine("  it:   " + SafeInflect(t, nonhuman));
                    try
                    {
                        var player = CrewSim.coPlayer;
                        if (player != null) lw.AppendLine("  you:  " + SafeInflect(t, player));
                    }
                    catch { }
                }
                // Резолвер падежей: промахи слоя C (ни таблица named_forms.json, ни
                // суффиксное правило не дали формы) -- метрика качества склонений.
                try
                {
                    if (LangPack.Resolver != null)
                        lw.AppendLine("declension misses (cumulative): " + LangPack.Resolver.MissCount);
            lw.AppendLine("declension by ending heuristic (cumulative): " + LangPack.Resolver.FallbackCount);
                }
                catch { }
            }
            catch (Exception ex) { lw.AppendLine("LIVE ERROR: " + ex); }
            try { File.WriteAllText(outLive, lw.ToString()); } catch { }
            try { Log.LogInfo("[i18n] live self-test written: " + outLive); } catch { }
        }

        private static string SafeInflect(string t, CondOwner co)
        {
            try { return GrammarUtils.GetInflectedString(t, co); }
            catch (Exception ex) { return "ERROR: " + ex.Message; }
        }

        // Дамп ОПИСАНИЙ УСЛОВИЙ через настоящий движок. Берём все условия из
        // langs/<code>/data/conditions.json и рендерим каждое для мужчины,
        // женщины, небинарного, неживого предмета и (когда есть) игрока -- в двух
        // состояниях: условие присутствует и условие снято (insertNoLonger, то
        // есть движок сам вставляет «больше не» там, где его вставит игра).
        // Зачем: экран создания персонажа показывает десятки таких строк, а
        // ошибку видно только в собранном виде ("Вы больше не мужчиной").
        // Файл разбирает tools/live_desc_scan.py -- он прогоняет те же детекторы
        // по ЖИВОМУ тексту, а не по исходным шаблонам.
        private static void DumpConditionDescriptions()
        {
            if (!Diag) return;
            var outPath = Path.Combine(DataDir.Value, "selftest_conditions.txt");
            var sb = new System.Text.StringBuilder();
            try
            {
                sb.AppendLine("=== condition descriptions through the live engine ===");
                sb.AppendLine("t0 " + DateTime.Now.ToString("HH:mm:ss"));

                CondOwner male = null, female = null, nb = null, nonhuman = null;
                int coCount = 0;
                try
                {
                    if (DataHandler.mapCOs != null)
                    {
                        coCount = DataHandler.mapCOs.Count;
                        foreach (var co in DataHandler.mapCOs.Values)
                        {
                            try
                            {
                                if (male == null && co.HasCond("IsMale")) male = co;
                                else if (female == null && co.HasCond("IsFemale")) female = co;
                                else if (nb == null && co.HasCond("IsNB")) nb = co;
                                else if (nonhuman == null && !co.HasCond("IsHuman")) nonhuman = co;
                            }
                            catch { }
                            if (male != null && female != null && nb != null && nonhuman != null) break;
                        }
                    }
                }
                catch (Exception ex) { sb.AppendLine("mapCOs error: " + ex.Message); }
                // На старте игры таблица CondOwner ещё не заполнена (в замере
                // было 107 записей вместо тысяч), и половина вариантов выходила
                // NULL. Пробуем ещё раз через 15 с -- до 20 попыток.
                if ((male == null || female == null || nb == null) && dumpAttempts < 20)
                {
                    dumpAttempts++;
                    Log.LogInfo("[i18n] condition dump: таблица ещё не готова (mapCOs " + coCount
                        + "), попытка " + dumpAttempts);
                    try { Instance.StartCoroutine(DumpConditionRetry(15f)); } catch { }
                    return;
                }
                dumpAttempts = 0;
                CondOwner you = null;
                try { you = CrewSim.coPlayer; } catch { }
                sb.AppendLine("mapCOs " + coCount + " | male " + (male != null ? male.ShortName : "NULL")
                    + " | female " + (female != null ? female.ShortName : "NULL")
                    + " | nb " + (nb != null ? nb.ShortName : "NULL")
                    + " | nonhuman " + (nonhuman != null ? nonhuman.ShortName : "NULL")
                    + " | you " + (you != null ? you.ShortName : "NULL"));

                // Живая сверка: что РЕАЛЬНО лежит в dictConds после оверлея.
                // Без этого нельзя понять, почему подсказка в окне создания
                // персонажа показывает английский текст при русском файле данных.
                try
                {
                    string Probe(string id)
                    {
                        if (DataHandler.dictConds == null) return id + "=<нет словаря>";
                        if (!DataHandler.dictConds.TryGetValue(id, out var jc) || jc == null) return id + "=<нет записи>";
                        return id + "={" + jc.strNameFriendly + " | " + jc.strDesc + "}";
                    }
                    sb.AppendLine("LIVE " + Probe("IsGregarious"));
                    sb.AppendLine("LIVE " + Probe("IsShy"));
                    sb.AppendLine("LIVE " + Probe("IsTidy"));
                }
                catch (Exception ex) { sb.AppendLine("LIVE probe error: " + ex.Message); }
                var src = Path.Combine(DataDir.Value, "langs", LangPack.Code, "data", "conditions.json");
                if (!File.Exists(src)) { sb.AppendLine("ABORT: no " + src); File.WriteAllText(outPath, sb.ToString()); return; }
                var doc = LitJson.JsonMapper.ToObject(File.ReadAllText(src));
                var dict = doc as IDictionary;
                if (dict == null) { sb.AppendLine("ABORT: conditions.json is not an object"); File.WriteAllText(outPath, sb.ToString()); return; }

                int nDesc = 0, nLines = 0, nNeg = 0;
                foreach (string id in dict.Keys)
                {
                    string desc = null;
                    try
                    {
                        var row = doc[id];
                        if (row != null)
                        {
                            var dv = row["strDesc"];
                            if (dv != null) desc = (string)dv;
                        }
                    }
                    catch { }
                    if (string.IsNullOrEmpty(desc) || desc.IndexOf('[') < 0) continue;
                    nDesc++;
                    // «Больше не» пишется ТОЛЬКО в лог снятия условия
                    // (CondOwner.cs: bLogConds && nDisplaySelf|nDisplayOther == 2).
                    // Для остальных условий такая форма в игре не появляется, и
                    // требовать от неё грамматичности -- значит править текст,
                    // который никто не увидит.
                    int nSelf = -1, nOther = -1;
                    try
                    {
                        var cond = DataHandler.GetCond(id);
                        if (cond != null) { nSelf = cond.nDisplaySelf; nOther = cond.nDisplayOther; }
                    }
                    catch { }
                    var canLog = nSelf == 2 || nOther == 2;
                    if (canLog) nNeg++;
                    sb.AppendLine("== " + id + " [" + nSelf + "/" + nOther + "]");
                    AppendLive(sb, desc, "male", male, canLog);
                    AppendLive(sb, desc, "fem", female, canLog);
                    AppendLive(sb, desc, "nb", nb, canLog);
                    AppendLive(sb, desc, "it", nonhuman, canLog);
                    AppendLive(sb, desc, "you", you, canLog);
                    nLines++;
                }
                sb.AppendLine("conditions rendered: " + nLines + " (with tokens: " + nDesc
                    + ", снимаемых с записью в лог: " + nNeg + ")");
            }
            catch (Exception ex) { sb.AppendLine("DUMP ERROR: " + ex); }
            finally
            {
                try { File.WriteAllText(outPath, sb.ToString()); } catch { }
                try { Log.LogInfo("[i18n] condition dump written: " + outPath); } catch { }
            }
        }

        private static int dumpAttempts;

        private static IEnumerator DumpConditionRetry(float seconds)
        {
            yield return new WaitForSeconds(seconds);
            try { DumpConditionDescriptions(); }
            catch (Exception ex) { try { Log.LogError("[i18n] dump retry: " + ex); } catch { } }
        }

        // Каждая строка данных пака (traits, interactions, items...) идёт через
        // тот же движок, что и в игре. Условия проверяются отдельно, здесь --
        // всё остальное: так сверка покрывает не только окно состояний.
        private static void DumpDataStrings()
        {
            try
            {
                var sb = new System.Text.StringBuilder();
                sb.AppendLine("=== data strings through the live engine ===").AppendLine("t0 " + DateTime.Now.ToString("HH:mm:ss"));
                CondOwner male = null, female = null, nb = null, item = null;
                try
                {
                    foreach (var kv in DataHandler.mapCOs)
                    {
                        var co = kv.Value;
                        if (co == null) continue;
                        if (item == null) item = co;
                        if (male == null && co.HasCond("IsMale")) male = co;
                        if (female == null && co.HasCond("IsFemale")) female = co;
                        if (nb == null && co.HasCond("IsNB")) nb = co;
                    }
                }
                catch { }
                var you = male;
                try { if (CrewSim.coPlayer != null) you = CrewSim.coPlayer; } catch { }
                string[] files;
                try
                {
                    var dataDirPath = System.IO.Path.Combine(DataDir.Value, "langs", LangPack.Code, "data");
                    var list = new System.Collections.Generic.List<string>();
                    foreach (var f in System.IO.Directory.GetFiles(dataDirPath, "*.json"))
                    {
                        var name = System.IO.Path.GetFileName(f);
                        if (name.IndexOf("translated", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                        list.Add(name);
                    }
                    list.Sort(StringComparer.Ordinal);
                    files = list.ToArray();
                }
                catch { files = new string[0]; }
                int n = 0;
                foreach (var file in files)
                {
                    var path = System.IO.Path.Combine(DataDir.Value, "langs", LangPack.Code, "data", file);
                    if (!System.IO.File.Exists(path)) continue;
                    LitJson.JsonData root;
                    try { root = LitJson.JsonMapper.ToObject(System.IO.File.ReadAllText(path)); }
                    catch (Exception ex) { sb.AppendLine("!! " + file + ": " + ex.Message); continue; }
                    if (root == null || !root.IsObject) continue;
                    foreach (var key in root.Keys)
                    {
                        var row = root[key];
                        if (row == null || !row.IsObject) continue;
                        foreach (var field in new string[] { "strTitle", "strDesc" })
                        {
                            // LitJson-индексатор бросает KeyNotFoundException на
                            // отсутствующем поле -- сначала проверяем ключ.
                            bool hasField = false;
                            foreach (var k in row.Keys) { if (k == field) { hasField = true; break; } }
                            if (!hasField) continue;
                            var dv = row[field];
                            if (dv == null || !dv.IsString) continue;
                            var text = (string)dv;
                            if (text == null || text.IndexOf('[') < 0) continue;
                            sb.AppendLine("== " + file + " :: " + key + " :: " + field);
                            AppendLive(sb, text, "male", male, false);
                            AppendLive(sb, text, "fem", you, false);
                            AppendLive(sb, text, "nb", nb, false);
                            AppendLive(sb, text, "it", item, false);
                            n++;
                        }
                    }
                }
                var outp = System.IO.Path.Combine(DataDir.Value, "selftest_data.txt");
                System.IO.File.WriteAllText(outp, sb.ToString());
                Log.LogInfo("[i18n] data strings dump: " + n + " -> " + outp);
            }
            catch (Exception ex) { Log.LogError("[i18n] DumpDataStrings: " + ex); }
        }

        private static void AppendLive(System.Text.StringBuilder sb, string desc, string label, CondOwner co, bool canLog)
        {
            if (co == null) return;
            sb.AppendLine("  " + label + " : " + RenderNoLonger(desc, co, false));
            if (canLog) sb.AppendLine("  " + label + "! : " + RenderNoLonger(desc, co, true));
        }

        // noLonger = true -> движок вставляет свой литерал «больше не» перед
        // глаголом/связкой: именно так игра показывает СНЯТОЕ условие.
        private static string RenderNoLonger(string t, CondOwner co, bool noLonger)
        {
            var prev = GrammarUtils.insertNoLonger;
            GrammarUtils.insertNoLonger = noLonger;
            try { return GrammarUtils.GetInflectedString(t, co); }
            catch (Exception ex) { return "ERROR: " + ex.Message; }
            finally { GrammarUtils.insertNoLonger = prev; }
        }
    }

    // Applies every patch defensively: if a target method vanished in a game update,
    // that single patch is skipped (vanilla behavior kept) instead of crashing the game.
    internal static class PatchRunner
    {
        // Resolves a patch method by name without ever throwing AmbiguousMatchException:
        // Type.GetMethod(string) blows up if two patch methods share a name, and that
        // exception used to escape ApplyAll and kill the whole plugin in Awake().
        private static MethodInfo M(string name)
        {
            MethodInfo found = null;
            int count = 0;
            foreach (var m in typeof(Patches).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            {
                if (m.Name != name) continue;
                count++;
                if (found == null) found = m;
            }
            if (count == 0)
            {
                Plugin.Log.LogError("[i18n] patch method not found: Patches." + name);
                return null;
            }
            if (count > 1)
                Plugin.Log.LogError("[i18n] AMBIGUOUS patch method Patches." + name + " (" + count + " overloads) - rename one of them; using the first");
            return found;
        }

        public static void ApplyAll(ref int ok, ref int failed)
        {
            try { ApplyAllCore(ref ok, ref failed); }
            catch (Exception ex) { Plugin.Log.LogError("[i18n] patch pass aborted: " + ex); }
        }

        private static void ApplyAllCore(ref int ok, ref int failed)
        {
            var h = new Harmony(Plugin.GUID);
            var flagsPub = BindingFlags.Public | BindingFlags.Static;
            var flagsPriv = BindingFlags.NonPublic | BindingFlags.Static;
            var flagsInstPriv = BindingFlags.NonPublic | BindingFlags.Instance;

            TryPatch(h, typeof(Localisation), "Get", flagsPub,
                null, M(nameof(Patches.LocalisationGetPostfix)), ref ok, ref failed);
            TryPatch(h, typeof(DataHandler), "UnpackTokens", flagsPriv,
                null, M(nameof(Patches.UnpackTokensPostfix)), ref ok, ref failed);
            // Задача A (сахар автопадежа "[us@у]"): ванильный PrepareToken режет
            // токен по '-' и выбрасывает его, если ни одна часть не алиас и не
            // категория ("token made without output") -- "@" как раз такой случай.
            // Поэтому падеж подставляем ДО ванильного разбора; сигнатура берётся
            // явно, т.к. первый параметр -- ref-структура TokenData.
            TryPatch(h, typeof(DataHandler), "PrepareToken", flagsPriv,
                M(nameof(Patches.PrepareTokenPrepositionPrefix)), null, ref ok, ref failed,
                new Type[] { typeof(TokenData).MakeByRefType(), typeof(string[]) });
            TryPatch(h, typeof(GrammarUtils), "Verb", flagsPub,
                M(nameof(Patches.VerbPrefix)), null, ref ok, ref failed);
            TryPatch(h, typeof(GrammarUtils), "AttemptSubstitution", flagsPub,
                M(nameof(Patches.AttemptSubstitutionPrefix)), null, ref ok, ref failed);
            // Готовая строка: текстовые правила пака (варианты предлогов,
            // пунктуация). Постфикс именно здесь: GetInflectedString --
            // единственный метод, который возвращает уже подставленную строку.
            TryPatch(h, typeof(GrammarUtils), "GetInflectedString", flagsPub,
                M(nameof(Patches.GetInflectedStringPrefix)),
                M(nameof(Patches.GetInflectedStringPostfix)), ref ok, ref failed,
                new Type[] { typeof(string), typeof(object) });
            TryPatch(h, typeof(GrammarUtils), "AttemptProperName", flagsPub,
                M(nameof(Patches.AttemptProperNamePrefix)), null, ref ok, ref failed);
            TryPatch(h, typeof(TMPro.TMP_Settings), "get_instance", flagsPub,
                null, typeof(FontFallback).GetMethod(nameof(FontFallback.AfterSettingsInit)), ref ok, ref failed);
            TryPatch(h, typeof(DataHandler), "GetString", flagsPub,
                null, M(nameof(Patches.GetStringPostfix)), ref ok, ref failed);
            TryPatch(h, typeof(GUIDuties), "SetCrew", flagsInstPriv,
                null, M(nameof(Patches.DutiesSetCrewPostfix)), ref ok, ref failed);
            TryPatch(h, typeof(GUIChargenBody), "Awake", flagsInstPriv,
                null, M(nameof(Patches.ChargenBodyAwakePostfix)), ref ok, ref failed);
            var flagsInstPub = BindingFlags.Public | BindingFlags.Instance;
            TryPatch(h, typeof(GUIData), "Init", flagsInstPub,
                null, M(nameof(Patches.GUIDataInitPostfix)), ref ok, ref failed);
            TryPatch(h, typeof(Ostranauts.Objectives.Objective), "MakeTutorialObjective", flagsPub,
                null, M(nameof(Patches.MakeTutorialObjectivePostfix)), ref ok, ref failed);
            TryPatch(h, typeof(Ostranauts.Objectives.ObjectivePanel), "CompleteObjective", flagsInstPub,
                null, M(nameof(Patches.ObjectivePanelCompleteObjectivePostfix)), ref ok, ref failed);
            TryPatch(h, typeof(Ostranauts.ShipGUIs.ShipBroker.DerelictShipEntry), "SetData", flagsInstPub,
                null, M(nameof(Patches.DerelictShipEntrySetDataPostfix)), ref ok, ref failed,
                new Type[] { typeof(Ship), typeof(float) });
            TryPatch(h, typeof(Interaction), "ApplyEffects", flagsInstPub,
                null, M(nameof(Patches.InteractionApplyEffectsPostfix)), ref ok, ref failed,
                new Type[] { typeof(List<string>), typeof(bool) });
            TryPatch(h, typeof(Ledger), "RecordTransaction", flagsPub,
                M(nameof(Patches.LedgerRecordTransactionPrefix)), null, ref ok, ref failed,
                new Type[] { typeof(CondOwner), typeof(string), typeof(double), typeof(string), typeof(string), typeof(LedgerLI) });
            TryPatch(h, typeof(GUIPAXIntro), "Show", flagsInstPub,
                null, M(nameof(Patches.GUIPAXIntroShowPostfix)), ref ok, ref failed);
            TryPatch(h, typeof(GUIChargenCareer), "PageEvent", flagsInstPriv,
                null, M(nameof(Patches.GUIChargenCareerPageEventPostfix)), ref ok, ref failed,
                new Type[] { typeof(JsonLifeEvent) });
            TryPatch(h, typeof(GUIRosterRow), "SetOwner", flagsInstPub,
                null, M(nameof(Patches.GUIRosterRowSetOwnerPostfix)), ref ok, ref failed,
                new Type[] { typeof(string), typeof(JsonCompanyRules) });
            TryPatch(h, typeof(Ship), "LogGetHeader", flagsInstPub,
                null, M(nameof(Patches.ShipLogGetHeaderPostfix)), ref ok, ref failed);
            TryPatch(h, typeof(ShipStatus), "PrintStatus", flagsPub,
                null, M(nameof(Patches.ShipStatusPrintStatusPostfix)), ref ok, ref failed,
                new Type[] { typeof(CondOwner), typeof(string[]).MakeByRefType() });
            TryPatch(h, typeof(Ostranauts.ShipGUIs.MFD.MFDPage), "UpdateDisplay", flagsInstPriv,
                M(nameof(Patches.MFDUpdateDisplayPrefix)), null, ref ok, ref failed);
            TryPatch(h, typeof(Ostranauts.ShipGUIs.NavStation.NavModBase), "Start", flagsInstPriv,
                null, M(nameof(Patches.NavModBaseStartPostfix)), ref ok, ref failed);
            TryPatch(h, typeof(Ostranauts.ShipGUIs.MFD.GUIMFDDisplay), "ShowMenu", flagsInstPriv,
                null, M(nameof(Patches.GUIMFDDisplayShowMenuPostfix)), ref ok, ref failed);
            // Game update 18.11.2026 (Unity 6000.3.27f2): GUITooltip2.SetToolTip was split into
            //   SetToolTip(string strTitle, string strBody, bool show)                       (3 params)
            //   SetToolTip_1(string strSubtitle, string strTitle, string strBody, bool show) (4 params)
            // The old 4-arg (string,string,bool,bool) is gone, so this patch silently dropped out
            // ("MISSING GUITooltip2.SetToolTip") and rough/precise value tooltips stayed English.
            TryPatch(h, typeof(GUITooltip2), "SetToolTip", flagsPub,
                M(nameof(Patches.TooltipSetToolTipPrefix)), null, ref ok, ref failed,
                new Type[] { typeof(string), typeof(string), typeof(bool) });
            TryPatch(h, typeof(GUITooltip2), "SetToolTip_1", flagsPub,
                M(nameof(Patches.TooltipSetToolTipV1Prefix)), null, ref ok, ref failed,
                new Type[] { typeof(string), typeof(string), typeof(string), typeof(bool) });
            TryPatch(h, typeof(GUITooltip), "TooltipTextFormat4", flagsPriv | BindingFlags.Static,
                null, M(nameof(Patches.TooltipTextFormat4Postfix)), ref ok, ref failed,
                new Type[] { typeof(Interaction) });
            TryPatch(h, typeof(GUIPDA), "ShowJobPaintUI", flagsInstPriv,
                null, M(nameof(Patches.ShowJobPaintUIPostfix)), ref ok, ref failed);
            TryPatch(h, typeof(Interaction), "ApplyEffects", flagsInstPub,
                M(nameof(Patches.InteractionApplyEffectsPrefix)),
                M(nameof(Patches.InteractionApplyEffectsCtxPostfix)), ref ok, ref failed,
                new Type[] { typeof(List<string>), typeof(bool) });
            TryPatch(h, typeof(CondOwner), "AddCO", flagsInstPub,
                M(nameof(Patches.CondOwnerAddCOPrefix)), null, ref ok, ref failed);
            TryPatch(h, typeof(CondOwner), "DropCO", flagsInstPub,
                M(nameof(Patches.CondOwnerDropCOPrefix)), null, ref ok, ref failed);
            TryPatch(h, typeof(CondOwner), "LogMessage", flagsInstPub,
                M(nameof(Patches.CondOwnerLogMessagePrefix)), null, ref ok, ref failed,
                new Type[] { typeof(string), typeof(string), typeof(string), typeof(string) });
            TryPatch(h, typeof(Ostranauts.Objectives.ObjectivePanel), "SetData", flagsInstPub,
                null, M(nameof(Patches.ObjectivePanelSetDataPostfix)), ref ok, ref failed,
                new Type[] { typeof(Ostranauts.Objectives.Objective), typeof(bool) });
            TryPatch(h, typeof(Ostranauts.Objectives.ObjectivePanel), "RefreshText", flagsInstPriv,
                null, M(nameof(Patches.ObjectivePanelRefreshTextPostfix)), ref ok, ref failed);
            TryPatch(h, typeof(Ostranauts.Objectives.ObjectivePlotPanel), "SetData", flagsInstPub,
                null, M(nameof(Patches.ObjectivePlotPanelSetDataPostfix)), ref ok, ref failed,
                new Type[] { typeof(Ostranauts.Objectives.Objective), typeof(bool), typeof(bool) });
            TryPatch(h, typeof(Interaction), "FailReasons", flagsInstPub,
                null, M(nameof(Patches.FailReasonsPostfix)), ref ok, ref failed,
                new Type[] { typeof(bool), typeof(bool), typeof(bool) });
            TryPatch(h, typeof(GUIReactor), "Awake", flagsInstPriv,
                null, M(nameof(Patches.GUIReactorAwakePostfix)), ref ok, ref failed);
            TryPatch(h, typeof(GUISaveIndicator), "EstablishSave", flagsInstPub,
                null, M(nameof(Patches.SaveIndicatorEstablishSavePostfix)), ref ok, ref failed,
                new Type[] { typeof(bool) });
            TryPatch(h, typeof(GUISaveIndicator), "Reset", flagsInstPub,
                null, M(nameof(Patches.SaveIndicatorResetPostfix)), ref ok, ref failed);
            TryPatch(h, typeof(Ostranauts.ShipGUIs.NavStation.GUIMessageDisplay), "PreSetup", flagsInstPriv,
                M(nameof(Patches.GUIMessageDisplayPreSetupPrefix)), null, ref ok, ref failed,
                new Type[] { typeof(string) });
            TryPatch(h, typeof(Ostranauts.ShipGUIs.NavStation.GUIMessageDisplay), "Update", flagsInstPriv,
                null, M(nameof(Patches.GUIMessageDisplayUpdatePostfix)), ref ok, ref failed);
            TryPatch(h, typeof(Ostranauts.ShipGUIs.NavStation.GUIMessageDisplay), "AddMessage", flagsInstPub,
                M(nameof(Patches.GUIMessageDisplayAddMessagePrefix)), null, ref ok, ref failed,
                new Type[] { typeof(Ostranauts.Ships.Comms.ShipMessage) });
            TryPatch(h, typeof(Ostranauts.Trading.ShipMarket), "GetMarketDescription", flagsInstPub,
                null, M(nameof(Patches.ShipMarketGetMarketDescriptionPostfix)), ref ok, ref failed);
            TryPatch(h, typeof(Ostranauts.Core.Tutorials.RestoreNavStation), "OnQuickActionButton", flagsInstPriv,
                null, M(nameof(Patches.RestoreNavStationOnQuickActionButtonPostfix)), ref ok, ref failed,
                new Type[] { typeof(GUIQuickActionButton) });
            TryPatch(h, typeof(GUIGameCredits), "Init", flagsPriv,
                null, M(nameof(Patches.GUIGameCreditsInitPostfix)), ref ok, ref failed);
            TryPatch(h, typeof(Ostranauts.Objectives.ObjectiveTracker), "LoadObjectives", flagsInstPub,
                null, M(nameof(Patches.ObjectiveTrackerLoadObjectivesPostfix)), ref ok, ref failed,
                new Type[] { typeof(JsonGameSave) });
        }

        private static void TryPatch(Harmony h, Type type, string method, BindingFlags flags,
            MethodInfo prefix, MethodInfo postfix, ref int ok, ref int failed, Type[] paramTypes = null)
        {
            try
            {
                var target = paramTypes != null
                    ? type.GetMethod(method, flags, null, paramTypes, null)
                    : type.GetMethod(method, flags);
                if (target == null)
                {
                    failed++;
                    Plugin.Log.LogWarning("[i18n] MISSING " + type.Name + "." + method + " (game update?) - patch skipped, vanilla kept");
                    return;
                }
                h.Patch(target,
                    prefix == null ? null : new HarmonyMethod(prefix),
                    postfix == null ? null : new HarmonyMethod(postfix));
                ok++;
                Plugin.Log.LogInfo("[i18n] patched " + type.Name + "." + method);
            }
            catch (Exception ex)
            {
                failed++;
                Plugin.Log.LogError("[i18n] FAILED " + type.Name + "." + method + ": " + ex);
            }
        }

    }

    // Detects game updates by hashing Assembly-CSharp.dll; on change logs a warning
    // so the user knows patches were re-validated against a new build.
    internal static class VersionGuard
    {
        public static void CheckAndLog(ManualLogSource log)
        {
            try
            {
                var dll = typeof(DataHandler).Assembly.Location;
                string hash;
                using (var sha = System.Security.Cryptography.SHA1.Create())
                    hash = Convert.ToBase64String(sha.ComputeHash(File.ReadAllBytes(dll)));
                var stamp = Path.Combine(Paths.PluginPath, "OstraI18n", "last_hash.txt");
                var prev = File.Exists(stamp) ? File.ReadAllText(stamp).Trim() : "";
                if (prev != hash)
                {
                    log.LogWarning("[i18n] Assembly-CSharp.dll changed (update or first run). Hash=" + hash.Substring(0, 12) + " - patches re-validated this launch");
                    Directory.CreateDirectory(Path.GetDirectoryName(stamp));
                    File.WriteAllText(stamp, hash);
                }
                else log.LogInfo("[i18n] game binary unchanged since last run");
            }
            catch (Exception ex) { log.LogWarning("[i18n] version check failed: " + ex.Message); }
        }
    }
}

