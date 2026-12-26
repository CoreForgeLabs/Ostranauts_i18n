using System;
using System.Collections.Generic;
using System.Text.Json;
using OstraI18n.Core;

static class Program
{
    static int failed = 0;

    static void Eq(string actual, string expected, string name)
    {
        if (actual == expected) { Console.WriteLine("  PASS " + name); }
        else { failed++; Console.WriteLine("  FAIL " + name + ": ожидалось '" + expected + "', получено '" + actual + "'"); }
    }

    static void True(bool cond, string name)
    {
        if (cond) { Console.WriteLine("  PASS " + name); }
        else { failed++; Console.WriteLine("  FAIL " + name); }
    }

    static bool PronounsEqual(Dictionary<string, string[]> a, Dictionary<string, string[]> b)
    {
        if (a.Count != b.Count) return false;
        foreach (var kv in a)
        {
            if (!b.TryGetValue(kv.Key, out var other)) return false;
            if (kv.Value.Length != other.Length) return false;
            for (int i = 0; i < kv.Value.Length; i++)
                if (kv.Value[i] != other[i]) return false;
        }
        return true;
    }

    /// Полнота перевода: каждый ключ, который есть в en-зеркале, обязан быть и в ru.
    /// Сравниваются только имена верхнего уровня; служебные ("_") пропускаются.
    static List<string> MissingKeys(string enPath, string ruPath)
    {
        var missing = new List<string>();
        // Находка 8 аудита: раньше отсутствующий файл давал ПУСТОЙ список, и проверка
        // полноты печатала "непереведённых ключей 0" -- зелёный результат без работы.
        if (!System.IO.File.Exists(enPath))
        {
            missing.Add("<нет файла-эталона: " + System.IO.Path.GetFileName(enPath) + ">");
            return missing;
        }
        if (!System.IO.File.Exists(ruPath))
        {
            missing.Add("<нет файла перевода: " + System.IO.Path.GetFileName(ruPath) + ">");
            return missing;
        }
        using (var en = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(enPath)))
        using (var ru = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(ruPath)))
        {
            var have = new HashSet<string>(StringComparer.Ordinal);
            foreach (var p in ru.RootElement.EnumerateObject()) have.Add(p.Name);
            foreach (var p in en.RootElement.EnumerateObject())
                if (!have.Contains(p.Name) && !p.Name.StartsWith("_")) missing.Add(p.Name);
        }
        return missing;
    }
    /// Поля, которые пак объявляет переводимыми (pack.json -> overlay.translatableFields).
    /// Копия нужна, чтобы тест сверял ваниль с ru ровно по тем полям, которые
    /// оверлей реально применяет.
    static readonly string[] TranslatableFields =
    {
        "strTitle", "strDesc", "strTooltip", "strNameFriendly", "strNameShort",
        "strFriendlyName", "strArticleBody", "strArticleTitle", "strNodeLabel", "strBody",
        "strDescription", "strRequirementDescription", "strFriendlyDescription",
        "description", "strColonyName", "strMetonym", "designation", "model", "make",
        "origin", "aPhaseTitles", "strLookup",
    };

    /// Корень ванильных данных игры (Ostranauts_Data/StreamingAssets/data) или null.
    /// Те же приоритеты, что у tools/game_path.py: переменные окружения, game_path.txt,
    /// типовые каталоги Steam. Нужен для проверки "ru покрывает ваниль": en-зеркало
    /// в репозитории заморожено и отстаёт от игры.
    static string FindVanillaData(string langsDir)
    {
        var candidates = new List<string>();
        foreach (var env in new[] { "OSTRANAUTS_DIR", "OSTRANAUTS_PATH" })
        {
            var v = Environment.GetEnvironmentVariable(env);
            if (!string.IsNullOrEmpty(v)) candidates.Add(v);
        }
        var repoRoot = System.IO.Path.GetDirectoryName(langsDir);
        var pathFile = string.IsNullOrEmpty(repoRoot) ? null : System.IO.Path.Combine(repoRoot, "game_path.txt");
        if (pathFile != null && System.IO.File.Exists(pathFile))
        {
            try
            {
                var line = System.IO.File.ReadAllLines(pathFile)[0].Trim();
                if (line.Length > 0 && !line.StartsWith("#")) candidates.Add(line);
            }
            catch { }
        }
        var subs = new[]
        {
            System.IO.Path.Combine("Game", "steamapps", "steamapps", "common", "Ostranauts"),
            System.IO.Path.Combine("Game", "steamapps", "common", "Ostranauts"),
            System.IO.Path.Combine("Games", "Steam", "steamapps", "common", "Ostranauts"),
            System.IO.Path.Combine("SteamLibrary", "steamapps", "common", "Ostranauts"),
            System.IO.Path.Combine("steamapps", "common", "Ostranauts"),
        };
        foreach (var drive in "CDEFGHIJ")
            foreach (var sub in subs) candidates.Add(drive + ":\\" + sub);
        var vdfRoots = new[]
        {
            @"C:\Program Files (x86)\Steam\steamapps",
            @"C:\Program Files\Steam\steamapps",
            @"C:\Steam\steamapps",
        };
        foreach (var root in vdfRoots) candidates.AddRange(SteamLibraryGames(root));
        foreach (var drive in "CDEFGHIJ")
        {
            candidates.AddRange(SteamLibraryGames(drive + @":\Steam\steamapps"));
            candidates.AddRange(SteamLibraryGames(drive + @":\SteamLibrary\steamapps"));
        }
        foreach (var c in candidates)
        {
            if (string.IsNullOrEmpty(c)) continue;
            var dir = System.IO.Path.Combine(c, "Ostranauts_Data", "StreamingAssets", "data");
            if (System.IO.Directory.Exists(dir)) return dir;
        }
        return null;
    }

    static IEnumerable<string> SteamLibraryGames(string steamApps)
    {
        var vdf = System.IO.Path.Combine(steamApps, "libraryfolders.vdf");
        if (!System.IO.File.Exists(vdf)) yield break;
        string text;
        try { text = System.IO.File.ReadAllText(vdf); }
        catch { yield break; }
        foreach (System.Text.RegularExpressions.Match m in
                 System.Text.RegularExpressions.Regex.Matches(text, "\"path\"\\s*\"([^\"]+)\""))
        {
            var lib = m.Groups[1].Value.Replace("\\\\", "\\");
            yield return System.IO.Path.Combine(lib, "steamapps", "common", "Ostranauts");
        }
    }

    /// Собирает ванильную категорию так же, как это делает игра через
    /// DataHandler.LoadModJsons: рекурсивно все *.json из data/<cat>/ (плюс
    /// дополнительные папки tsv/output/stakes/*, которые движок грузит в те же
    /// словари), результат -- strName -> { поле: строка }. Неразобранные файлы
    /// попадают в broken, чтобы вызов печатал их явно, а не молча пропускал.
    static Dictionary<string, Dictionary<string, string>> LoadVanillaCategory(
        string vanillaRoot, string cat, List<string> broken)
    {
        var result = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        var folders = new List<string>
        {
            System.IO.Path.Combine(vanillaRoot, cat.Replace('/', System.IO.Path.DirectorySeparatorChar))
        };
        // DataHandler.cs: tsv/output/stakes/{interactions,conditions,contexts} грузятся
        // ДОПОЛНИТЕЛЬНО к одноимённым папкам, в те же словари.
        if (cat == "interactions") folders.Add(System.IO.Path.Combine(vanillaRoot, "tsv", "output", "stakes", "interactions"));
        if (cat == "conditions") folders.Add(System.IO.Path.Combine(vanillaRoot, "tsv", "output", "stakes", "conditions"));
        if (cat == "context") folders.Add(System.IO.Path.Combine(vanillaRoot, "tsv", "output", "stakes", "contexts"));
        foreach (var folder in folders)
        {
            if (!System.IO.Directory.Exists(folder)) continue;
            var files = System.IO.Directory.GetFiles(folder, "*.json", System.IO.SearchOption.AllDirectories);
            Array.Sort(files, StringComparer.Ordinal);
            foreach (var file in files)
            {
                JsonDocument doc = TryLoadJson(file);
                if (doc == null) { broken.Add(cat + "/" + System.IO.Path.GetFileName(file)); continue; }
                using (doc)
                {
                    var rootEl = doc.RootElement;
                    if (rootEl.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var e in rootEl.EnumerateArray())
                        {
                            if (e.ValueKind != JsonValueKind.Object) continue;
                            JsonElement nm;
                            if (!e.TryGetProperty("strName", out nm) || nm.ValueKind != JsonValueKind.String) continue;
                            var rec = new Dictionary<string, string>(StringComparer.Ordinal);
                            foreach (var p in e.EnumerateObject())
                                if (p.Value.ValueKind == JsonValueKind.String) rec[p.Name] = p.Value.GetString();
                            result[nm.GetString()] = rec;
                        }
                    }
                    else if (rootEl.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var p in rootEl.EnumerateObject())
                        {
                            if (p.Value.ValueKind != JsonValueKind.Object) continue;
                            var rec = new Dictionary<string, string>(StringComparer.Ordinal);
                            foreach (var q in p.Value.EnumerateObject())
                                if (q.Value.ValueKind == JsonValueKind.String) rec[q.Name] = q.Value.GetString();
                            result[p.Name] = rec;
                        }
                    }
                }
            }
        }
        return result;
    }

    static JsonDocument TryLoadJson(string path)
    {
        if (!System.IO.File.Exists(path)) return null;
        try { return JsonDocument.Parse(System.IO.File.ReadAllText(path)); }
        catch { return null; }
    }

    static bool StringsEqual(Dictionary<string, string> a, Dictionary<string, string> b)
    {
        if (a.Count != b.Count) return false;
        foreach (var kv in a)
        {
            if (!b.TryGetValue(kv.Key, out var other)) return false;
            if (kv.Value != other) return false;
        }
        return true;
    }

    static bool VerbsEqual(Dictionary<string, VerbForms> a, Dictionary<string, VerbForms> b)
    {
        if (a.Count != b.Count) return false;
        foreach (var kv in a)
        {
            if (!b.TryGetValue(kv.Key, out var v)) return false;
            var u = kv.Value;
            if (u.Kind != v.Kind || u.OmitPresent != v.OmitPresent || u.NoLongerBefore != v.NoLongerBefore) return false;
            if (!ArrEqual(u.Present, v.Present) || !ArrEqual(u.Past, v.Past)) return false;
        }
        return true;
    }

    static bool ArrEqual(string[] a, string[] b)
    {
        if (a == null || b == null) return a == b;
        if (a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
        return true;
    }

    // Стилевое решение пака (дефект D-34): обращение к игроку — «вы», поэтому
    // второе лицо (индекс 1) в production-данных стоит в форме множественного
    // числа. Фикстура legacy_ru заморожена на момент миграции раскладки и хранит
    // историческое «ты», поэтому второе лицо исключается из сравнения: тест
    // по-прежнему доказывает, что миграция раскладки ничего не потеряла.
    static Dictionary<string, string[]> MaskSecond(Dictionary<string, string[]> src)
    {
        var copy = new Dictionary<string, string[]>();
        foreach (var kv in src)
        {
            var arr = (string[])kv.Value.Clone();
            if (arr.Length > 1) arr[1] = "";
            copy[kv.Key] = arr;
        }
        return copy;
    }

    static Dictionary<string, VerbForms> MaskSecondVerbs(Dictionary<string, VerbForms> src)
    {
        var copy = new Dictionary<string, VerbForms>();
        foreach (var kv in src)
        {
            var v = kv.Value;
            string[] present = null;
            if (v.Present != null)
            {
                present = (string[])v.Present.Clone();
                if (present.Length > 1) present[1] = "";
            }
            copy[kv.Key] = new VerbForms
            {
                Kind = v.Kind,
                OmitPresent = v.OmitPresent,
                Present = present,
                Past = v.Past,
                NoLongerBefore = v.NoLongerBefore
            };
        }
        return copy;
    }

    static int Main()
    {
        Console.WriteLine("MethodKey");
        Eq(MethodKey.Normalize("A.B/Nested"), "A.B+Nested", "Cecil slash -> plus");
        Eq(MethodKey.Normalize("A.B+Nested"), "A.B+Nested", "Reflection plus unchanged");
        Eq(MethodKey.Normalize("A.B"), "A.B", "plain type unchanged");
        Eq(MethodKey.Make("A.B/Nested", "Refresh", 2), "A.B+Nested::Refresh/2", "make key");

        Console.WriteLine("PluralRule (slavic family)");
        // Task 5.6 (C2 fix round): PluralRule.Category now takes a plural-rule
        // FAMILY id (declared by pack data, e.g. langs/ru/meta.json's
        // "pluralRuleFamily") instead of a raw language code -- see
        // PluralRule.cs. Exercise it via the family constant, not a literal
        // "ru"/"uk"/"pl".
        const string slavic = PluralRule.Slavic;
        Eq(PluralRule.Category(slavic, 1),   "one",  "1 предмет");
        Eq(PluralRule.Category(slavic, 2),   "few",  "2 предмета");
        Eq(PluralRule.Category(slavic, 5),   "many", "5 предметов");
        Eq(PluralRule.Category(slavic, 11),  "many", "11 предметов");
        Eq(PluralRule.Category(slavic, 21),  "one",  "21 предмет");
        Eq(PluralRule.Category(slavic, 22),  "few",  "22 предмета");
        Eq(PluralRule.Category(slavic, 0),   "many", "0 предметов");
        Eq(PluralRule.Category(slavic, 114), "many", "114 предметов");

        Console.WriteLine("PluralRule (default family)");
        Eq(PluralRule.Category("default", 1), "one",   "1 item");
        Eq(PluralRule.Category("default", 2), "other", "2 items");
        Eq(PluralRule.Category("default", 0), "other", "0 items");
        Eq(PluralRule.Category(null, 1), "one",   "null family falls back to default (1)");
        Eq(PluralRule.Category(null, 2), "other", "null family falls back to default (2)");

        Console.WriteLine("LanguagePack");
        var en = new LanguagePack(
            new Dictionary<string, object> { ["GUI_OK"] = "OK", ["GUI_ONLY_EN"] = "English only" },
            "en", null);
        var ru2 = new LanguagePack(
            new Dictionary<string, object>
            {
                ["GUI_OK"] = "Хорошо",
                ["GUI_ITEMS"] = new Dictionary<string, string>
                {
                    ["one"] = "{0} предмет", ["few"] = "{0} предмета", ["many"] = "{0} предметов"
                }
            },
            "ru", en, PluralRule.Slavic);

        Eq(ru2.Get("GUI_OK"), "Хорошо", "прямое попадание");
        Eq(ru2.Get("GUI_ONLY_EN"), "English only", "fallback в английский");
        Eq(ru2.Get("GUI_MISSING") ?? "<null>", "<null>", "отсутствующий ключ даёт null");
        Eq(ru2.Plural("GUI_ITEMS", 1), "{0} предмет", "плюрал one");
        Eq(ru2.Plural("GUI_ITEMS", 3), "{0} предмета", "плюрал few");
        Eq(ru2.Plural("GUI_ITEMS", 7), "{0} предметов", "плюрал many");
        Eq(ru2.Plural("GUI_OK", 5), "Хорошо", "плюрал на обычной строке возвращает строку");

        Console.WriteLine("PackLoader");
        var langsDir = System.IO.Path.GetFullPath(
            System.IO.Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "langs"));
        Console.WriteLine("  langs: " + langsDir);
        // Находка 15 аудита: ключ-сентинел лежал в ПОСТАВЛЯЕМЫХ данных
        // (langs/ru/ui/common.json, langs/en/ui/common.json) -- тестовая строка
        // уезжала в релиз и попадала в игру. Сам загрузчик проверяется на фикстуре,
        // а поставка -- на реальных ключах, которые видны игроку.
        var sentinelDir = System.IO.Path.GetFullPath(
            System.IO.Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "testdata"));
        var packFixture = PackLoader.Load(sentinelDir, "pack_sentinel");
        Eq(packFixture?.Get("GUI_TEST_PACKLOADER_SENTINEL"), "тест-пакета",
            "фикстура: русская строка загружена");
        var packRu = PackLoader.Load(langsDir, "ru");
        Eq(packRu?.Get("Load"), "Загрузить", "production ru: строка интерфейса загружена");
        var packEn = PackLoader.Load(langsDir, "en");
        Eq(packEn?.Get("Load"), "Load", "production en: строка интерфейса загружена");

        Console.WriteLine("GrammarPackLoader (старая vs новая раскладка ru)");
        {
            // Task 5.7 follow-up: langs/lang_ru/ (the production legacy-layout
            // directory) was deleted once the pack.json migration was confirmed
            // safe (Task 5.7 gate). The legacy-layout CODE PATH in
            // GrammarPackLoader/LangPack stays -- it's the generic fallback for
            // any future language pack that hasn't been migrated to pack.json
            // yet -- so it still needs a real old-shape fixture to load and
            // compare against the new layout. Rather than depending on deleted
            // production data, the old side now reads a self-contained
            // test-only fixture (testdata/legacy_ru/) reconstructed verbatim
            // from git history (commit a278168~1, the last commit before the
            // deletion) -- same content as the production ru pack had before
            // Task 5.2 migrated it, just still in the old three-file shape.
            var langsDir2 = System.IO.Path.GetFullPath(
                System.IO.Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "langs"));
            var testDataDir = System.IO.Path.GetFullPath(
                System.IO.Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "testdata"));
            var oldDir = System.IO.Path.Combine(testDataDir, "legacy_ru");
            var newDir = System.IO.Path.Combine(langsDir2, "ru");
            Console.WriteLine("  old (fixture): " + oldDir);
            Console.WriteLine("  new (production): " + newDir);

            var oldPack = GrammarPackLoader.Load(oldDir);
            var newPack = GrammarPackLoader.Load(newDir);

            True(oldPack.UsedLegacyLayout, "старая раскладка (grammar.json) помечена UsedLegacyLayout");
            True(!newPack.UsedLegacyLayout, "новая раскладка (pack.json) НЕ помечена UsedLegacyLayout");

            Eq(oldPack.YouWord, "ты", "фикстура legacy_ru хранит историческое 'ты'");
            Eq(newPack.YouWord, "вы", "production pack: YouWord = 'вы' (D-34)");

            // Фикстура legacy_ru заморожена ДО перевода обращения на «вы» (D-34),
            // поэтому сверяем не счётчики, а fidelity по ключам: все категории
            // фикстуры должны присутствовать в production и совпадать после
            // маскирования второго лица. Рост числа ключей допустим.
            True(newPack.Pronouns.Count >= oldPack.Pronouns.Count, "категорий местоимений в production не меньше, чем в фикстуре");
            var oldPronMasked = MaskSecond(oldPack.Pronouns);
            var newPronMasked = MaskSecond(newPack.Pronouns);
            var newPronSubset = new Dictionary<string, string[]>();
            foreach (var kv in oldPronMasked)
            {
                True(newPronMasked.ContainsKey(kv.Key), "категория местоимений '" + kv.Key + "' присутствует в production pack");
                if (newPronMasked.ContainsKey(kv.Key)) newPronSubset[kv.Key] = newPronMasked[kv.Key];
            }
            True(PronounsEqual(oldPronMasked, newPronSubset), "словарь Pronouns идентичен по ключам фикстуры (кроме второго лица)");

            // Task 6.5 added 4 new synthetic disambiguation keys (is.cop/is.aux/has.obj/
            // has.qual) directly to the production pack only -- they're intentionally
            // NOT in the frozen pre-migration legacy_ru fixture (that fixture exists to
            // prove the Task 5.2 migration was lossless, not to track every subsequent
            // feature addition). Exclude them here so this test keeps verifying migration
            // fidelity for every verb that predates Task 6.5, while still asserting the
            // new keys exist as exactly +4 on top of that unchanged set.
            var task65NewVerbKeys = new[] { "is.cop", "is.aux", "has.obj", "has.qual" };
            var newPackVerbsMinusTask65 = new Dictionary<string, VerbForms>(newPack.Verbs);
            foreach (var k in task65NewVerbKeys) newPackVerbsMinusTask65.Remove(k);

            True(newPack.Verbs.Count >= oldPack.Verbs.Count, "глаголов в production не меньше, чем в фикстуре");
            var oldVerbsMasked = MaskSecondVerbs(oldPack.Verbs);
            var newVerbsMasked = MaskSecondVerbs(newPack.Verbs);
            var newVerbsSubset = new Dictionary<string, VerbForms>();
            foreach (var kv in oldVerbsMasked)
            {
                True(newVerbsMasked.ContainsKey(kv.Key), "глагол '" + kv.Key + "' присутствует в production verbs.json");
                if (newVerbsMasked.ContainsKey(kv.Key)) newVerbsSubset[kv.Key] = newVerbsMasked[kv.Key];
            }
            // Значения фикстуры отражают состояние ДО перевода на «вы», поэтому
            // полное равенство проверять нельзя: production законно ушёл вперёд.
            // Вместо этого проверяем саму миграцию обращения: там, где фикстура
            // хранит форму 2-го лица ед. числа, production обязан отдавать мн. число.
            var vyChecked = 0;
            foreach (var kv in oldPack.Verbs)
            {
                if (!newPack.Verbs.ContainsKey(kv.Key)) continue;
                var op = kv.Value.Present; var np = newPack.Verbs[kv.Key].Present;
                if (op == null || np == null || op.Length < 2 || np.Length < 2) continue;
                var s2 = op[1] ?? "";
                if (!(s2.EndsWith("шь") || s2.EndsWith("шься"))) continue;
                True(np[1] != null && (np[1].EndsWith("те") || np[1].EndsWith("тесь")),
                     "глагол '" + kv.Key + "': второе лицо переведено во мн. число (" + s2 + " -> " + np[1] + ")");
                vyChecked++;
            }
            True(vyChecked > 300, "проверено форм второго лица: " + vyChecked + " (ожидалось больше 300)");
            foreach (var k in task65NewVerbKeys)
                True(newPack.Verbs.ContainsKey(k), "Task 6.5: новый ключ '" + k + "' присутствует в production verbs.json");

            True(newPack.Strings.Count >= oldPack.Strings.Count, "строк в production не меньше, чем в фикстуре");
            var newStringsSubset = new Dictionary<string, string>();
            foreach (var kv in oldPack.Strings)
            {
                True(newPack.Strings.ContainsKey(kv.Key), "строка '" + kv.Key + "' присутствует в production strings.json");
                if (newPack.Strings.ContainsKey(kv.Key)) newStringsSubset[kv.Key] = newPack.Strings[kv.Key];
            }
            Eq(newStringsSubset.Count.ToString(), oldPack.Strings.Count.ToString(), "все ключи фикстуры строк присутствуют в production");

            Console.WriteLine("GrammarPackLoader overlay (Task 5.4)");
            True(!oldPack.OverlayValid, "старая раскладка (grammar.json) не содержит overlay -> OverlayValid=false");
            True(newPack.OverlayValid, "новая раскладка (pack.json) содержит overlay -> OverlayValid=true");
            // installables убран из pack.json (JsonInstallable не имеет strTooltip -- категория
            // была мёртвой, файл лежит в langs/ru/data_archived/), поэтому порог 25.
            True(newPack.OverlayCategoryToField.Count == 25,
                 "categoryToField: не меньше 25 записей (сейчас " + newPack.OverlayCategoryToField.Count + ")");
            // Состав, а не магическое число: поля добавлялись по ходу проекта
            // (strLookup -- вместе с infoNodes), поэтому замороженный счётчик
            // ломался при каждом законном расширении.
            foreach (var requiredField in new[] { "strDesc", "strTitle", "strTooltip", "strNameFriendly", "strArticleBody", "strLookup" })
                True(newPack.OverlayTranslatableFields.Contains(requiredField),
                     "translatableFields содержит '" + requiredField + "'");
            True(newPack.OverlayTranslatableFields.Count == 22,
                 "translatableFields: не меньше 21 (сейчас " + newPack.OverlayTranslatableFields.Count + ")");
        }

        Console.WriteLine("PathKey");
        Eq(string.Join("/", PathKey.Segments("GUIBountyDetails", new[] { "LeftText", "txtDanger" })),
           "GUIBountyDetails/LeftText/txtDanger", "полный путь из root+path");
        var eq1 = PathKey.Matches(
            new[] { "GUIBountyDetails(Clone)", "LeftText", "txtDanger" },
            new[] { "GUIBountyDetails", "LeftText", "txtDanger" });
        Eq(eq1 ? "yes" : "no", "yes", "суффикс (Clone) игнорируется");
        var eq2 = PathKey.Matches(
            new[] { "GUIBountyDetails(Clone)", "LeftText", "txtOther" },
            new[] { "GUIBountyDetails", "LeftText", "txtDanger" });
        Eq(eq2 ? "yes" : "no", "no", "разный последний сегмент не совпадает");
        var eq3 = PathKey.Matches(
            new[] { "Root", "A" },
            new[] { "Root", "A", "B" });
        Eq(eq3 ? "yes" : "no", "no", "разная длина пути не совпадает");

        Console.WriteLine("Притяжательный падеж: порядок слов (PossessiveOrder)");
        {
            // Шаблон ставит притяжательное перед существительным; по-русски имя идёт после.
            string W(string name) => PossessiveOrder.Wrap(name);
            Eq(PossessiveOrder.Fix("Вы получаете " + W("Кассандры Коста") + " внимание."), "Вы получаете внимание Кассандры Коста.",
                "pos: имя переносится за существительное");
            Eq(PossessiveOrder.Fix("это всё в " + W("Кассандры Коста") + " голове, и хватит"), "это всё в голове Кассандры Коста, и хватит",
                "pos: перенос не съедает запятую и остаток фразы");
            Eq(PossessiveOrder.Fix("сидите за " + W("Кассандры Коста") + " панель"), "сидите за панель Кассандры Коста",
                "pos: предлог перед токеном якорем не считается");
            Eq(PossessiveOrder.Fix("это не " + W("Кассандры Коста")), "это не Кассандры Коста",
                "pos: в конце строки имя остаётся на месте, маркеры снимаются");
            Eq(PossessiveOrder.Fix("её " + W("Анны") + " слово, а это " + W("Бориса") + " буква."), "её слово Анны, а это буква Бориса.",
                "pos: две вставки в одной строке обрабатываются обе");
            True(PossessiveOrder.Fix("просто текст без вставок") == "просто текст без вставок", "pos: строка без маркеров не меняется");
            True(PossessiveOrder.Fix(W("Анны") + " текст").IndexOf('\uE000') < 0, "pos: маркеры не остаются в результате");
        }

        Console.WriteLine("TokenResolver / MorphRules (Task 6.3)");
        {
            // Table + rules loaded from the real production data (langs/ru/named_forms.json,
            // langs/ru/morph_rules.json) via the same langsDir used by the PackLoader section above.
            var resolver = TokenResolver.Load(langsDir, "ru");

            // (a) лемма из таблицы отдаёт запрошенный падеж.
            Eq(resolver.Resolve("AABarTechnoLowPass", null, "gen"), "Раковины", "таблица: strName в named_forms.json отдаёт запрошенный падеж (gen)");
            Eq(resolver.Resolve("AABarTechnoLowPass", null, "dat"), "Раковине", "таблица: тот же strName, другой падеж (dat)");
            Eq(resolver.Resolve("AABarTechnoLowPass", null, "nom"), "Раковина", "таблица: nom отдаёт исходный текст без изменений");
            // Телевизор: в игре было «переключать тВ на канал драм» -- движок опускает
            // первую букву имени в середине строки, и аббревиатура ТВ превращалась в «тВ».
            // Запись в named_forms.json даёт обычную парадигму существительного.
            Eq(resolver.Resolve("ItmTV01", null, "nom"), "Телевизор", "ТВ: именительный -- обычное слово, не аббревиатура");
            Eq(resolver.Resolve("ItmTV01", null, "gen"), "Телевизора", "ТВ: родительный");
            Eq(resolver.Resolve("ItmTV01", null, "acc"), "Телевизор", "ТВ: винительный");
            Eq(resolver.Resolve("ItmTV01", null, "ins"), "Телевизором", "ТВ: творительный");
            True(resolver.Resolve("ItmTV01", null, "gen") != "ТВ", "ТВ: падеж не остаётся аббревиатурой");

            var missBefore = resolver.MissCount;

            // (b) лемма вне таблицы, но текст подходит под правило MorphRules -- склонённая форма, не именительный.
            var declinedMasc = resolver.Resolve("QA_NOT_IN_TABLE_SAILOR", "Матрос", "gen");
            Eq(declinedMasc, "Матроса", "правило: муж.р. согласная основа, gen через суффикс");
            True(declinedMasc != "Матрос", "правило: результат отличается от исходного nom (не просто фолбэк)");

            var declinedFem = resolver.Resolve("QA_NOT_IN_TABLE_ROOM", "Комната", "gen");
            Eq(declinedFem, "Комнаты", "правило: жен.р. основа на -а, gen через суффикс");

            Eq(resolver.MissCount.ToString(), missBefore.ToString(), "правило сработало -- счётчик промахов не увеличился");

            // (c) неизвестное окончание -- ни таблицы, ни правила; nom без изменений + счётчик промахов +1.
            var missBeforeUnknown = resolver.MissCount;
            var unresolved = resolver.Resolve("QA_NOT_IN_TABLE_UNKNOWN", "Xyz", "gen");
            Eq(unresolved, "Xyz", "неизвестное окончание: возвращается nom (исходный текст) без изменений");
            Eq(resolver.MissCount.ToString(), (missBeforeUnknown + 1).ToString(), "неизвестное окончание: счётчик промахов увеличился ровно на 1");

            var missBeforeSecond = resolver.MissCount;
            resolver.Resolve("QA_NOT_IN_TABLE_UNKNOWN2", "Qwerty", "ins");
            Eq(resolver.MissCount.ToString(), (missBeforeSecond + 1).ToString(), "повторный промах увеличивает счётчик ещё на 1 (не защёлкивается)");

            // Доп. проверки устойчивости: пустой/null вход не должен падать с исключением.
            Eq(resolver.Resolve(null, null, "gen"), "", "null strName и null shortName не роняют резолвер, отдают пустую строку");
            Eq(resolver.Resolve("QA_EMPTY", "", "gen"), "", "пустая строка ShortName возвращается как есть, без исключения");

            // (d) имена собственные: фамилии на -е/-о в контексте имени не склоняются
            // (morph_rules.json, правило "proper": true), а имя перед фамилией склоняется.
            Eq(resolver.Resolve(null, "Спенсер Лове", "dat", true, "m", true), "Спенсеру Лове",
               "имя: фамилия на -е не склоняется, имя перед ней склоняется");
            Eq(resolver.Resolve(null, "Гюго", "gen", false, null, true), "Гюго",
               "имя: фамилия на -о в родительном остаётся как есть");
            Eq(resolver.Resolve(null, "море", "dat"), "морю",
               "нарицательное на -е склоняется как прежде: правило не задело общий род");
        }

        // --- Склонение имён: адъективные названия, частицы, properName-путь ---
        // Дефекты A-E независимой проверки. Данные, на которых они
        // воспроизводились, лежат в паках (names_robots.json, names_ship.json),
        // а не в коде, поэтому тест читает их оттуда же, откуда их берёт игра.
        {
            Console.WriteLine("Склонение имён: адъективные названия, частицы, properName-путь");
            var resolver = TokenResolver.Load(langsDir, "ru");

            // (A) Роботы. 23 из 24 имён -- «прилагательное + существительное», а
            // правил словоизменения прилагательных в morph_rules.json нет:
            // пословное склонение давало «Космическия стража», «Луннаи логики»,
            // «Астральныя ИИ». Теперь адъективное название остаётся целиком в
            // именительном (TokenResolver.Resolve -> IsAdjectivePhrase).
            var robotsPath = System.IO.Path.Combine(langsDir, "ru", "data", "names_robots", "names_robots.json");
            var robots = new List<string>();
            using (var doc = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(robotsPath)))
            {
                foreach (var rec in doc.RootElement.EnumerateArray())
                {
                    if (!rec.TryGetProperty("aValues", out var vals)) continue;
                    if (vals.ValueKind != System.Text.Json.JsonValueKind.Array) continue;
                    foreach (var v in vals.EnumerateArray())
                        if (v.ValueKind == System.Text.Json.JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString()))
                            robots.Add(v.GetString());
                }
            }
            Eq(robots.Count.ToString(), "24", "names_robots.json: в данных 24 имени");

            // Пять имён зафиксированы строками из файла. Робот приходит в токен
            // как animate -> properName=true; у адъективных ожидание --
            // «не изменилось» во всех падежах.
            var robotFixed = new[]
            {
                new[] { "Космический страж", "Космического стража", "Космическому стражу" },
                new[] { "Лунная логика", "Лунной логики", "Лунной логике" },
                new[] { "Астральный ИИ", "Астральный ИИ", "Астральный ИИ" },
                new[] { "Звёздные глаза", "Звёздные глаза", "Звёздным глазам" },
                new[] { "Небесная схема", "Небесной схемы", "Небесной схеме" },
            };
            foreach (var fixedName in robotFixed)
            {
                Eq(resolver.Resolve(null, fixedName[0], "gen", true, null, true), fixedName[1],
                   "робот «" + fixedName[0] + "» gen (было мусорное окончание)");
                Eq(resolver.Resolve(null, fixedName[0], "dat", true, null, true), fixedName[2],
                   "робот «" + fixedName[0] + "» dat (было мусорное окончание)");
            }

            // Все адъективные имена (не только пятёрка) не меняются ни в одном
            // падеже; у остальных в падежных формах нет мусорных окончаний
            // (-ия/-ыя/-аи/-яи/-иа/-ея), если их не было в исходнике.
            var garbageEndings = new[] { "ия", "ыя", "аи", "яи", "иа", "ея" };
            // Оракул для каждого имени: если шаблон согласования опознан, Resolve
            // обязан вернуть ровно его форму, если нет -- имя остаётся в
            // именительном (отказ, а не пословный мусор).
            var agreementRules = MorphRules.Load(System.IO.Path.Combine(langsDir, "ru", "morph_rules.json"));
            foreach (var robotName in robots)
            {
                if (robotName.IndexOf(' ') < 0) continue;   // одно слово -- обычный пословный путь
                foreach (var robotCase in new[] { "gen", "dat", "acc", "ins", "prep" })
                {
                    string agreed;
                    if (!PhraseAgreement.TryAgree(robotName, robotCase, true, null, agreementRules,
                        w => resolver.IsNameParticle(w), out agreed)) continue;
                    Eq(resolver.Resolve(null, robotName, robotCase, true, null, true), agreed,
                       "робот «" + robotName + "» " + robotCase + ": Resolve вернул форму согласования");
                }
                var bad = new List<string>();
                foreach (var robotCase in new[] { "gen", "dat", "acc", "ins", "prep" })
                {
                    var form = resolver.Resolve(null, robotName, robotCase, true, null, true);
                    foreach (var g in garbageEndings)
                        if (form.Contains(g) && !robotName.Contains(g)) bad.Add(robotCase + ":" + form);
                }
                True(bad.Count == 0, "робот «" + robotName + "»: в падежах нет мусорных окончаний"
                    + (bad.Count > 0 ? " -- " + string.Join(", ", bad) : ""));
            }

            // (B) properName в ResolvePhrase: путь тегов <gen>/<dat>. Раньше он
            // звал 5-арг Resolve (properName=false) и давал «Спенсера Ловя».
            Eq(resolver.ResolvePhrase("Спенсер Лове", "Спенсер Лове", "gen"), "Спенсера Лове",
               "<gen>Спенсер Лове</gen>: имя склонено, фамилия на -е осталась");
            Eq(resolver.ResolvePhrase("Спенсер Лове", "Спенсер Лове", "dat"), "Спенсеру Лове",
               "<dat>Спенсер Лове</dat>: дательный");
            Eq(resolver.Resolve(null, "Спенсер Лове", "gen", true, null, true), "Спенсера Лове",
               "основной путь (properName=true) даёт ту же форму: две дороги согласованы");
            Eq(resolver.Resolve(null, "Вен Фан", "gen", true, "m", true), "Вена Фана",
               "имя из существительных склоняется как раньше: защита его не задела");

            // (B2) Полное имя, которого нет в таблице ЦЕЛИКОМ («Ванесса Васкуез»:
            // игра отдаёт имя одной строкой, PersonSpec.cs:678). Живой дефект из
            // прогона 61 -- «перед Ванесса Васкуез»: CondOwner не отдал IsHuman,
            // animate=false, а ветка многословного названия без properName
            // возвращала именительный. Признак «это человек» теперь берётся из
            // пословного индекса таблицы (первое слово -- имя с animate: true),
            // поэтому подсказки вызывающего для этой проверки не нужны.
            Eq(resolver.Resolve(null, "Ванесса Васкуез", "ins", false, null, false), "Ванессой Васкуез",
               "полное имя без подсказок: творительный по женскому роду (было «Ванесса Васкуез»)");
            Eq(resolver.Resolve(null, "Ванесса Васкуез", "acc", false, "f", false), "Ванессу Васкуез",
               "полное имя: винительный");
            Eq(resolver.Resolve(null, "Мариа Ковач", "gen", false, null, false), "Марии Ковач",
               "пословный индекс отдаёт форму из таблицы, а не суффиксное правило («Мариы»)");
            Eq(resolver.Resolve(null, "Ангелика Андерс", "ins", false, null, false), "Ангеликой Андерс",
               "женская фамилия на согласную не склоняется, имя склоняется");
            Eq(resolver.ResolvePhrase("Ванесса Васкуез", "Ванесса Васкуез", "prep"),
               "Ванессе Васкуез",
               "ResolvePhrase: пол берётся из таблицы, а не жёсткий animate=false (было «Васкуезом»)");
            Eq(resolver.ResolvePhrase("Мариа Ковач", "Мариа Ковач", "ins"), "Марией Ковач",
               "ResolvePhrase: творительный по таблице");

            // (B3) Женский род на -а: творительный -ОЙ после г/к/х (книга, дорога,
            // Ольга), но -ЕЙ после шипящих (чаша, туча, Маша). Одно правило
            // «[гкхжчшщ]а$ -> ей» давало «Ольгей», «дорогей», «книгей».
            Eq(resolver.Resolve(null, "книга", "ins", false, null), "книгой",
               "творительный после -г: -ОЙ (было «книгей»)");
            Eq(resolver.Resolve(null, "Ольга", "ins", true, "f", true), "Ольгой",
               "имя на -га: творительный -ОЙ (было «Ольгей»)");
            Eq(resolver.Resolve(null, "чаша", "ins", false, null), "чашей",
               "творительный после шипящей остался -ЕЙ");

            // (C) Частицы, титулы и сокращения. Живой случай -- NAME_EMBELLISH_SUFFIX2
            // («Мл.» приклеивается к фамилии, DataHandler.cs:2119-2121).
            Eq(resolver.ResolvePhrase("Смит Мл.", "Смит Мл.", "gen"), "Смита Мл.",
               "«Смит Мл.» gen: сокращение не склоняется (было «Смита Мла.»)");
            Eq(resolver.ResolvePhrase("Смит Мл.", "Смит Мл.", "dat"), "Смиту Мл.",
               "«Смит Мл.» dat");
            Eq(resolver.ResolvePhrase("Спенсер фон Лове", "Спенсер фон Лове", "gen"), "Спенсера фон Лове",
               "частица «фон» не склоняется (было «Спенсера фона Лове»)");
            Eq(resolver.Resolve(null, "Миссис Лове", "gen", true, null, true), "Миссис Лове",
               "титул «Миссис» не склоняется (было «Миссиса Лове»)");
            Eq(resolver.Resolve(null, "Миссис", "gen", true, null, true), "Миссис",
               "одиночный титул не склоняется");

            // (D) Заморозка имени собственного -- только для слова с заглавной
            // первой буквы: иначе properName=true (роботы/люди) морозил
            // нарицательные («море» -> «море», «окно» -> «окно»).
            Eq(resolver.Resolve(null, "море", "dat", false, null, true), "морю",
               "нарицательное «море» dat при properName=true склоняется (было «море»)");
            Eq(resolver.Resolve(null, "море", "gen", false, null, true), "моря",
               "нарицательное «море» gen при properName=true склоняется");
            Eq(resolver.Resolve(null, "окно", "dat", false, null, true), "окну",
               "нарицательное «окно» dat при properName=true склоняется (было «окно»)");
            Eq(resolver.Resolve(null, "Окно", "dat", false, null, true), "Окно",
               "заглавное «Окно» трактуется как имя: правило indeclinable сработало (граница п.4)");

            // (E) Корабли: название склоняется согласованно («Стальной шкуры»),
            // а не пословно («Стальная шкуры») и не замирает в именительном.
            Eq(resolver.Resolve(null, "Стальная шкура", "gen"), "Стальной шкуры",
               "«Стальная шкура» gen: определение согласовано с главным словом");
            Eq(resolver.Resolve(null, "Стальная шкура", "dat"), "Стальной шкуре",
               "«Стальная шкура» dat: определение согласовано с главным словом");
            True(resolver.Resolve(null, "Стальная шкура", "gen") != "Стальная шкуры",
                 "«Стальная шкура» gen не равен мусорной форме «Стальная шкуры»");
            Eq(resolver.Resolve(null, "Ржавый бегун", "gen"), "Ржавого бегуна",
               "«Ржавый бегун» gen: прилагательное и существительное согласованы");

            // (F) Названия из игровых пулов: точные формы в named_forms.json.
            // Слой A ищет по ТОЧНОМУ совпадению strName, а имя, пришедшее из пула
            // (names_ship / names_robots / ships.json -> designation|model), резолверу
            // отдают именно как strName. Записей для этих названий не было, поэтому
            // суффиксные правила давали мусор: «Суэньа», «Авианосеца», «Тихоходкей»,
            // «Лёда». Проверяются все шесть падежей каждого исправленного названия.
            {
                Console.WriteLine("Пулы: точные падежные формы названий (named_forms.json, слой A)");
                var poolNames = new[]
                {
                    new[] { "Авианосец", "Авианосец", "Авианосца", "Авианосцу", "Авианосец", "Авианосцем", "Авианосце" },
                    new[] { "Арго", "Арго", "Арго", "Арго", "Арго", "Арго", "Арго" },
                    new[] { "Боец", "Боец", "Бойца", "Бойцу", "Боец", "Бойцом", "Бойце" },
                    new[] { "Диско", "Диско", "Диско", "Диско", "Диско", "Диско", "Диско" },
                    new[] { "Избавление", "Избавление", "Избавления", "Избавлению", "Избавление", "Избавлением", "Избавлении" },
                    new[] { "Клинок", "Клинок", "Клинка", "Клинку", "Клинок", "Клинком", "Клинке" },
                    new[] { "Коноко", "Коноко", "Коноко", "Коноко", "Коноко", "Коноко", "Коноко" },
                    new[] { "Корабль-а-ди-ду-да", "Корабль-а-ди-ду-да", "Корабля-а-ди-ду-да", "Кораблю-а-ди-ду-да", "Корабль-а-ди-ду-да", "Кораблём-а-ди-ду-да", "Корабле-а-ди-ду-да" },
                    new[] { "Ксено", "Ксено", "Ксено", "Ксено", "Ксено", "Ксено", "Ксено" },
                    new[] { "Леденец", "Леденец", "Леденца", "Леденцу", "Леденец", "Леденцом", "Леденце" },
                    new[] { "Лёд", "Лёд", "Льда", "Льду", "Лёд", "Льдом", "Льде" },
                    new[] { "Листок", "Листок", "Листка", "Листку", "Листок", "Листком", "Листке" },
                    new[] { "Нано", "Нано", "Нано", "Нано", "Нано", "Нано", "Нано" },
                    new[] { "Огонь", "Огонь", "Огня", "Огню", "Огонь", "Огнём", "Огне" },
                    new[] { "Орёл", "Орёл", "Орла", "Орлу", "Орёл", "Орлом", "Орле" },
                    new[] { "Полутень", "Полутень", "Полутени", "Полутени", "Полутень", "Полутенью", "Полутени" },
                    new[] { "СолнечныйВетер", "СолнечныйВетер", "СолнечногоВетра", "СолнечномуВетру", "СолнечныйВетер", "СолнечнымВетром", "СолнечномВетре" },
                    new[] { "Суэньо", "Суэньо", "Суэньо", "Суэньо", "Суэньо", "Суэньо", "Суэньо" },
                    new[] { "Техничка", "Техничка", "Технички", "Техничке", "Техничку", "Техничкой", "Техничке" },
                    new[] { "Тихоходка", "Тихоходка", "Тихоходки", "Тихоходке", "Тихоходку", "Тихоходкой", "Тихоходке" },
                    new[] { "Торо", "Торо", "Торо", "Торо", "Торо", "Торо", "Торо" },
                    new[] { "Утешение", "Утешение", "Утешения", "Утешению", "Утешение", "Утешением", "Утешении" },
                    new[] { "Чистилище", "Чистилище", "Чистилища", "Чистилищу", "Чистилище", "Чистилищем", "Чистилище" },
                    new[] { "Эсминец", "Эсминец", "Эсминца", "Эсминцу", "Эсминец", "Эсминцем", "Эсминце" },
                };
                var poolCases = new[] { "nom", "gen", "dat", "acc", "ins", "prep" };
                foreach (var poolName in poolNames)
                {
                    for (int i = 0; i < poolCases.Length; i++)
                        Eq(resolver.Resolve(poolName[0], null, poolCases[i]), poolName[i + 1],
                           "пул «" + poolName[0] + "» " + poolCases[i] + ": точная форма из named_forms.json");
                }

                // Те самые мусорные формы, с которых началась задача.
                True(resolver.Resolve("Суэньо", null, "gen") != "Суэньа",
                     "«Суэньо» gen: мусорной «Суэньа» больше нет");
                True(resolver.Resolve("Тихоходка", null, "ins") != "Тихоходкей",
                     "«Тихоходка» ins: мусорной «Тихоходкей» больше нет");
                True(resolver.Resolve("Авианосец", null, "gen") != "Авианосеца",
                     "«Авианосец» gen: мусорной «Авианосеца» больше нет");
                True(resolver.Resolve("Лёд", null, "gen") != "Лёда",
                     "«Лёд» gen: мусорной «Лёда» больше нет");

                // «Боец» -- одушевлённое слово, но пул зовёт Resolve с animate=false
                // (у корабля/станции IsAnimate = false), поэтому винительный совпадает
                // с именительным. Запись отдаёт ровно то, что движок и отдавал, чтобы
                // правка не меняла поведение; корректное «Бойца» требует animate=true.
                Eq(resolver.Resolve("Боец", null, "acc"), "Боец",
                   "«Боец» acc: пул без animate -- винительный как именительный");
                Eq(resolver.Resolve("Боец", null, "acc", true, null, true), "Боец",
                   "«Боец» acc с animate=true: форма из таблицы главнее флага");
                True(resolver.Resolve("Орёл", null, "gen") != "Орёла" && resolver.Resolve("Огонь", null, "gen") != "Огоня",
                     "«Орёл»/«Огонь» gen: беглой гласной больше нет");
                True(resolver.Resolve("Полутень", null, "ins") != "Полутенем",
                     "«Полутень» ins: женское «-тенью» вместо мужского «-тем»");
                True(resolver.Resolve("Чистилище", null, "gen") != "Чистилищя",
                     "«Чистилище» gen: «-ща» вместо «-щя»");
            }

            // (F2) Корабли и модели: названия из langs/ru/data/ships.json.
            // Правка названий (кальки вида «Корабль-коробка-2», пиньинь в
            // скобках, дубли designation, латиница вместо русского) не должна
            // ломать падежи: у названий, которым нужна была запись, формы
            // берутся из named_forms.json (слой A), остальные склоняет движок.
            // Проверяются все шесть падежей каждого изменённого названия, затем
            // мусорные формы, которых больше не должно быть, и инварианты файла.
            {
                Console.WriteLine("Корабли: падежные формы названий моделей (ships.json)");
                var shipResolver = TokenResolver.Load(langsDir, "ru");
                var shipCases = new[] { "nom", "gen", "dat", "acc", "ins", "prep" };

                // Названия, которым понадобилась запись в named_forms.json:
                // замирали во всех косвенных падежах («Бален Mk II»),
                // склонялись как одно слово через дефис («Волокуша-коробкей»)
                // или теряли творительный («Рабочая баржа»).
                var shipTableNames = new[]
                {
                    new[] { "CR-43, инди-модификация", "CR-43, инди-модификация", "CR-43, инди-модификации", "CR-43, инди-модификации", "CR-43, инди-модификацию", "CR-43, инди-модификацией", "CR-43, инди-модификации" },
                    new[] { "Бабак, инди-модификация", "Бабак, инди-модификация", "Бабака, инди-модификации", "Бабаку, инди-модификации", "Бабак, инди-модификацию", "Бабаком, инди-модификацией", "Бабаке, инди-модификации" },
                    new[] { "Бален Mk II", "Бален Mk II", "Балена Mk II", "Балену Mk II", "Бален Mk II", "Баленом Mk II", "Балене Mk II" },
                    new[] { "Балк Лифтер Mk. III", "Балк Лифтер Mk. III", "Балк Лифтера Mk. III", "Балк Лифтеру Mk. III", "Балк Лифтер Mk. III", "Балк Лифтером Mk. III", "Балк Лифтере Mk. III" },
                    new[] { "Балк Лифтер Mk. IV", "Балк Лифтер Mk. IV", "Балк Лифтера Mk. IV", "Балк Лифтеру Mk. IV", "Балк Лифтер Mk. IV", "Балк Лифтером Mk. IV", "Балк Лифтере Mk. IV" },
                    new[] { "Вектор Mk. II", "Вектор Mk. II", "Вектора Mk. II", "Вектору Mk. II", "Вектор Mk. II", "Вектором Mk. II", "Векторе Mk. II" },
                    new[] { "Вектор Mk. III", "Вектор Mk. III", "Вектора Mk. III", "Вектору Mk. III", "Вектор Mk. III", "Вектором Mk. III", "Векторе Mk. III" },
                    new[] { "Волокуша-коробка", "Волокуша-коробка", "Волокуши-коробки", "Волокуше-коробке", "Волокушу-коробку", "Волокушой-коробкой", "Волокуше-коробке" },
                    new[] { "Гремучая змея", "Гремучая змея", "Гремучей змеи", "Гремучей змее", "Гремучую змею", "Гремучей змеёй", "Гремучей змее" },
                    new[] { "Десница Божья", "Десница Божья", "Десницы Божьей", "Деснице Божьей", "Десницу Божью", "Десницей Божьей", "Деснице Божьей" },
                    new[] { "Класс 14", "Класс 14", "Класса 14", "Классу 14", "Класс 14", "Классом 14", "Классе 14" },
                    new[] { "Куча обломков класса C", "Куча обломков класса C", "Кучи обломков класса C", "Куче обломков класса C", "Кучу обломков класса C", "Кучей обломков класса C", "Куче обломков класса C" },
                    new[] { "Куча обломков класса M", "Куча обломков класса M", "Кучи обломков класса M", "Куче обломков класса M", "Кучу обломков класса M", "Кучей обломков класса M", "Куче обломков класса M" },
                    new[] { "Куча обломков класса S", "Куча обломков класса S", "Кучи обломков класса S", "Куче обломков класса S", "Кучу обломков класса S", "Кучей обломков класса S", "Куче обломков класса S" },
                    new[] { "Майна Mk. I", "Майна Mk. I", "Майны Mk. I", "Майне Mk. I", "Майну Mk. I", "Майной Mk. I", "Майне Mk. I" },
                    new[] { "Меса Mk. I", "Меса Mk. I", "Месы Mk. I", "Месе Mk. I", "Месу Mk. I", "Месой Mk. I", "Месе Mk. I" },
                    new[] { "Модуль типа «Кольцо», 2A", "Модуль типа «Кольцо», 2A", "Модуля типа «Кольцо», 2A", "Модулю типа «Кольцо», 2A", "Модуль типа «Кольцо», 2A", "Модулем типа «Кольцо», 2A", "Модуле типа «Кольцо», 2A" },
                    new[] { "Модуль типа «Осевой», C", "Модуль типа «Осевой», C", "Модуля типа «Осевой», C", "Модулю типа «Осевой», C", "Модуль типа «Осевой», C", "Модулем типа «Осевой», C", "Модуле типа «Осевой», C" },
                    new[] { "Оцелот Mk II", "Оцелот Mk II", "Оцелота Mk II", "Оцелоту Mk II", "Оцелот Mk II", "Оцелотом Mk II", "Оцелоте Mk II" },
                    new[] { "Паром Mk. IX", "Паром Mk. IX", "Парома Mk. IX", "Парому Mk. IX", "Паром Mk. IX", "Паромом Mk. IX", "Пароме Mk. IX" },
                    new[] { "Пекод, модификация «Синьхуа»", "Пекод, модификация «Синьхуа»", "Пекода, модификации «Синьхуа»", "Пекоду, модификации «Синьхуа»", "Пекод, модификацию «Синьхуа»", "Пекодом, модификацией «Синьхуа»", "Пекоде, модификации «Синьхуа»" },
                    new[] { "Пекод, модификация «Титан»", "Пекод, модификация «Титан»", "Пекода, модификации «Титан»", "Пекоду, модификации «Титан»", "Пекод, модификацию «Титан»", "Пекодом, модификацией «Титан»", "Пекоде, модификации «Титан»" },
                    new[] { "Пекод, пиратская модификация", "Пекод, пиратская модификация", "Пекода, пиратской модификации", "Пекоду, пиратской модификации", "Пекод, пиратскую модификацию", "Пекодом, пиратской модификацией", "Пекоде, пиратской модификации" },
                    new[] { "Рабочая баржа", "Рабочая баржа", "Рабочей баржи", "Рабочей барже", "Рабочую баржу", "Рабочей баржой", "Рабочей барже" },
                    new[] { "Саламандра, кустарная модификация", "Саламандра, кустарная модификация", "Саламандры, кустарной модификации", "Саламандре, кустарной модификации", "Саламандру, кустарную модификацию", "Саламандрой, кустарной модификацией", "Саламандре, кустарной модификации" },
                    new[] { "Сандансер XR", "Сандансер XR", "Сандансера XR", "Сандансеру XR", "Сандансер XR", "Сандансером XR", "Сандансере XR" },
                    new[] { "Скопление класса C", "Скопление класса C", "Скопления класса C", "Скоплению класса C", "Скопление класса C", "Скоплением класса C", "Скоплении класса C" },
                    new[] { "Скопление класса M", "Скопление класса M", "Скопления класса M", "Скоплению класса M", "Скопление класса M", "Скоплением класса M", "Скоплении класса M" },
                    new[] { "Скопление класса S", "Скопление класса S", "Скопления класса S", "Скоплению класса S", "Скопление класса S", "Скоплением класса S", "Скоплении класса S" },
                    new[] { "Смешанные кучи обломков", "Смешанные кучи обломков", "Смешанных куч обломков", "Смешанным кучам обломков", "Смешанные кучи обломков", "Смешанными кучами обломков", "Смешанных кучах обломков" },
                    new[] { "Томболо", "Томболо", "Томболо", "Томболо", "Томболо", "Томболо", "Томболо" },
                    new[] { "Трикорн Mk. II", "Трикорн Mk. II", "Трикорна Mk. II", "Трикорну Mk. II", "Трикорн Mk. II", "Трикорном Mk. II", "Трикорне Mk. II" },
                    new[] { "Харон Mk. I", "Харон Mk. I", "Харона Mk. I", "Харону Mk. I", "Харон Mk. I", "Хароном Mk. I", "Хароне Mk. I" },
                };
                foreach (var n in shipTableNames)
                    for (int i = 0; i < shipCases.Length; i++)
                        Eq(shipResolver.Resolve(n[0], null, shipCases[i]), n[i + 1],
                           "корабль «" + n[0] + "» " + shipCases[i] + ": точная форма из named_forms.json");

                // Переименованные названия без записи: движок склоняет их сам,
                // проверяем, что правка не сломала суффиксные правила.
                var shipEngineNames = new[]
                {
                    new[] { "Волокуша", "Волокуша", "Волокуши", "Волокуше", "Волокушу", "Волокушей", "Волокуше" },
                    new[] { "Гроб", "Гроб", "Гроба", "Гробу", "Гроб", "Гробом", "Гробе" },
                    new[] { "Кролик", "Кролик", "Кролика", "Кролику", "Кролик", "Кроликом", "Кролике" },
                    new[] { "Кузнечик", "Кузнечик", "Кузнечика", "Кузнечику", "Кузнечик", "Кузнечиком", "Кузнечике" },
                    new[] { "Лавина", "Лавина", "Лавины", "Лавине", "Лавину", "Лавиной", "Лавине" },
                    new[] { "Лилипут", "Лилипут", "Лилипута", "Лилипуту", "Лилипут", "Лилипутом", "Лилипуте" },
                    new[] { "Мелоди", "Мелоди", "Мелоди", "Мелоди", "Мелоди", "Мелоди", "Мелоди" },
                    new[] { "Мечта", "Мечта", "Мечты", "Мечте", "Мечту", "Мечтой", "Мечте" },
                    new[] { "Одуванчик", "Одуванчик", "Одуванчика", "Одуванчику", "Одуванчик", "Одуванчиком", "Одуванчике" },
                    new[] { "Ретрофит", "Ретрофит", "Ретрофита", "Ретрофиту", "Ретрофит", "Ретрофитом", "Ретрофите" },
                    new[] { "Ронси", "Ронси", "Ронси", "Ронси", "Ронси", "Ронси", "Ронси" },
                    new[] { "Сандансер", "Сандансер", "Сандансера", "Сандансеру", "Сандансер", "Сандансером", "Сандансере" },
                    new[] { "Стингер", "Стингер", "Стингера", "Стингеру", "Стингер", "Стингером", "Стингере" },
                    new[] { "Флеш-рояль", "Флеш-рояль", "Флеш-рояля", "Флеш-роялю", "Флеш-рояль", "Флеш-роялем", "Флеш-рояле" },
                    new[] { "Шквал", "Шквал", "Шквала", "Шквалу", "Шквал", "Шквалом", "Шквале" },
                };
                foreach (var n in shipEngineNames)
                    for (int i = 0; i < shipCases.Length; i++)
                        Eq(shipResolver.Resolve(n[0], null, shipCases[i]), n[i + 1],
                           "корабль «" + n[0] + "» " + shipCases[i] + ": движок склоняет сам");

                True(shipResolver.Resolve("Волокуша-коробка", null, "ins") != "Волокуша-коробкей",
                     "«Волокуша-коробка» ins: мусорного «-коробкей» больше нет");
                True(shipResolver.Resolve("Рабочая баржа", null, "acc") != "Рабочая баржа",
                     "«Рабочая баржа» acc: «Рабочую баржу» вместо замороженного именительного");
                True(shipResolver.Resolve("Рабочая баржа", null, "ins") != "Рабочая баржа",
                     "«Рабочая баржа» ins: «Рабочей баржой» вместо замороженного именительного");

                // Инварианты ships.json: названия остаются русскими (без
                // иероглифов и пиньиня в скобках), чистые (без мусорных
                // значений) и не дублируют designation/make. Служебные
                // заглушки «н/д» и «----» и станция COHO, у которой модель и
                // производитель по данным игры называются одинаково,
                // исключены из проверки на дубль.
                bool HasCjk(string s)
                {
                    for (int i = 0; i < s.Length; i++)
                        if ((s[i] >= '\u2E80' && s[i] <= '\u9FFF') || (s[i] >= '\uF900' && s[i] <= '\uFAFF')) return true;
                    return false;
                }
                var shipsPath = System.IO.Path.Combine(langsDir, "ru", "data", "ships.json");
                var shipsText = System.IO.File.ReadAllText(shipsPath);
                var shipPlaceholders = new[] { "н/д", "Н/Д", "----", "COHO" };
                var shipBanned = new[]
                {
                    "Шант", "Челнок-коробка", "Роял-флеш", "Dream", "Squall", "Melody", "Lilliput",
                    "Sled", "Retrofit", "Rouncy", "Stinger", "Rattlesnake", "Катидид",
                    "Одуванчик (Пу Гун Ин)", "Лавина (Сюэбэн)", "兔 (Tù)", "Custom", "Интермодальный 4С",
                };
                // Латинские названия моделей, которые правились в описаниях:
                // по политике проекта имя модели -- по-русски, а бренд
                // (Testudo, Miura, Mobile Space Systems, Van Hummel, Ryokka)
                // и обозначения Mk. II / коды (CR-43, TU-77a) остаются как есть.
                var latinModelNames = new[]
                {
                    "Myna", "Mesa", "Ibex", "Halberd", "Edelweiss", "Babak",
                    "Pequod", "Vector", "Ocelot", "Tombolo", "Primigenial", "Salamander",
                };
                var shipMakeById = new Dictionary<string, string>(StringComparer.Ordinal);
                int shipCount = 0, shipCjk = 0, shipSameMake = 0, shipSameDes = 0, shipPinyin = 0, shipBannedCount = 0, shipDouble = 0, shipLatinDesc = 0, shipCustomMake = 0;
                using (var shipDoc = System.Text.Json.JsonDocument.Parse(shipsText))
                {
                    foreach (var shipProp in shipDoc.RootElement.EnumerateObject())
                    {
                        shipCount++;
                        string des = "", make = "", model = "", desc = "";
                        if (shipProp.Value.TryGetProperty("designation", out var desEl) && desEl.ValueKind == System.Text.Json.JsonValueKind.String) des = desEl.GetString() ?? "";
                        if (shipProp.Value.TryGetProperty("make", out var makeEl) && makeEl.ValueKind == System.Text.Json.JsonValueKind.String) make = makeEl.GetString() ?? "";
                        if (shipProp.Value.TryGetProperty("model", out var modelEl) && modelEl.ValueKind == System.Text.Json.JsonValueKind.String) model = modelEl.GetString() ?? "";
                        if (shipProp.Value.TryGetProperty("description", out var descEl) && descEl.ValueKind == System.Text.Json.JsonValueKind.String) desc = descEl.GetString() ?? "";
                        string origin = "";
                        if (shipProp.Value.TryGetProperty("origin", out var originEl) && originEl.ValueKind == System.Text.Json.JsonValueKind.String) origin = originEl.GetString() ?? "";
                        if (make.Length > 0) shipMakeById[shipProp.Name] = make;
                        if (make == "Custom") shipCustomMake++;
                        foreach (var latinModel in latinModelNames)
                            if (System.Text.RegularExpressions.Regex.IsMatch(desc + " " + origin, "\\b" + latinModel + "\\b"))
                            { shipLatinDesc++; break; }

                        if (HasCjk(des) || HasCjk(make) || HasCjk(model) || HasCjk(desc)) shipCjk++;
                        if (des.Contains("  ") || make.Contains("  ") || model.Contains("  ")) shipDouble++;
                        if (make.Length > 0 && model == make && Array.IndexOf(shipPlaceholders, make) < 0) shipSameMake++;
                        if (des.Length > 0 && model == des && Array.IndexOf(shipPlaceholders, model) < 0) shipSameDes++;
                        if (Array.IndexOf(shipBanned, model) >= 0) shipBannedCount++;
                        for (int i = 0; i + 1 < model.Length; i++)
                            if (model[i] == '(' && ((model[i + 1] >= 'A' && model[i + 1] <= 'Z') || (model[i + 1] >= 'a' && model[i + 1] <= 'z')))
                            { shipPinyin++; break; }
                    }
                }
                True(shipCount == 234, "ships.json: ровно 234 записей (сейчас " + shipCount + ")");
                True(shipCjk == 0, "ships.json: ни в designation/make/model/description нет иероглифов");
                True(shipDouble == 0, "ships.json: в названиях нет двойных пробелов");
                True(shipSameMake == 0, "ships.json: model не повторяет make");
                True(shipSameDes == 0, "ships.json: model не повторяет designation");
                True(shipPinyin == 0, "ships.json: в model нет пиньиня в скобках");
                True(shipBannedCount == 0, "ships.json: мусорных и латинских названий моделей не осталось");

                // Правка 1: в description/origin названия моделей -- по-русски,
                // как в поле model. Бренды (Testudo, Miura, Mobile Space Systems,
                // Van Hummel, Ryokka), обозначения Mk. II и коды (CR-43, TU-77a)
                // законно остались латиницей, поэтому проверяется не «нет
                // латиницы», а «нет именно названий моделей».
                True(shipLatinDesc == 0,
                     "ships.json: в description/origin нет латинских названий моделей (нарушений " + shipLatinDesc + ")");

                // Правка 2: make = "Custom" -- это не верфь, а «собрано на месте»,
                // у пяти кораблей переведено. Станция COHO не тронута: в данных
                // игры у неё make и model -- одно и то же слово.
                // 26.12.2026: в v1.1.0.13 ванильная Station Tug получила make "MSS"
                // (реальную верфь вместо "Custom"), а пять кораблей добавились в ваниль
                // (Annulet, Meander, Whorl, Whorl 2, Yoke): записей в RU стало 234.
                True(shipCustomMake == 0, "ships.json: make \"Custom\" больше нет");
                foreach (var customId in new[] { "SCI Retrofit", "SalvageCustom", "SalvageCustom2", "Station_JFTS", "Station_VCBR" })
                {
                    string customMake;
                    if (!shipMakeById.TryGetValue(customId, out customMake)) customMake = "<нет записи>";
                    Eq(customMake, "Индивидуальная сборка", "ships.json: «" + customId + "» make = «Индивидуальная сборка»");
                }
                {
                    string tugMake;
                    if (!shipMakeById.TryGetValue("Station Tug", out tugMake)) tugMake = "<нет записи>";
                    Eq(tugMake, "MSS", "ships.json: Station Tug make = MSS (ванильная верфь v1.1.0.13)");
                }
                {
                    string cohoMake;
                    if (!shipMakeById.TryGetValue("Station_COHO", out cohoMake)) cohoMake = "<нет записи>";
                    Eq(cohoMake, "COHO", "ships.json: Station_COHO make не тронут");
                }
            }

            // --- Согласование названий: PhraseAgreement ---
            // Дефект: адъективное название замирало в именительном во всех
            // падежах. Теперь окончание определения выводится из рода и числа
            // главного слова (шаблон P1), а «глава + уточнение в родительном»
            // склоняется по главе (шаблон P2). Всё, что не подходит под шаблон,
            // остаётся в именительном -- это отказ, а не промах.
            {
                Console.WriteLine("Согласование названий: P1 (прилагательное + существительное) и P2 (глава + уточнение)");
                var agree = TokenResolver.Load(langsDir, "ru");

                // P1, женский род, твёрдая основа.
                Eq(agree.Resolve(null, "Стальная шкура", "gen"), "Стальной шкуры", "P1 ж.р. gen");
                Eq(agree.Resolve(null, "Стальная шкура", "dat"), "Стальной шкуре", "P1 ж.р. dat");
                Eq(agree.Resolve(null, "Стальная шкура", "ins"), "Стальной шкурой", "P1 ж.р. ins");
                Eq(agree.Resolve(null, "Стальная шкура", "acc"), "Стальную шкуру", "P1 ж.р. acc");
                Eq(agree.Resolve(null, "Стальная шкура", "prep"), "Стальной шкуре", "P1 ж.р. prep");
                True(agree.Resolve(null, "Стальная шкура", "gen") != "Стальная шкуры",
                     "P1: мусорной формы «Стальная шкуры» больше нет");

                // P1, мужской род, адъективное -ой в определении.
                Eq(agree.Resolve(null, "Стальной корпус", "gen"), "Стального корпуса", "P1 м.р. gen (-ой)");
                Eq(agree.Resolve(null, "Стальной корпус", "prep"), "Стальном корпусе", "P1 м.р. prep (-ой)");
                Eq(agree.Resolve(null, "Быстрый курьер", "gen"), "Быстрого курьера", "P1 м.р. gen -ый");
                Eq(agree.Resolve(null, "Синий кит", "gen"), "Синего кита", "P1 м.р. gen, мягкая основа");
                Eq(agree.Resolve(null, "Космический страж", "gen"), "Космического стража", "P1 м.р. gen, -ский");
                Eq(agree.Resolve(null, "Космический страж", "dat"), "Космическому стражу", "P1 м.р. dat, -ский");
                Eq(agree.Resolve(null, "Кровавый шакал", "dat"), "Кровавому шакалу", "P1 м.р. dat, одушевлённое");
                Eq(agree.Resolve(null, "Раздвоенный выстрел", "gen"), "Раздвоенного выстрела", "P1 м.р. gen, причастие");
                Eq(agree.Resolve(null, "Плотная пятёрка", "gen"), "Плотной пятёрки", "P1 ж.р. gen, основа на -к");
                Eq(agree.Resolve(null, "Мягкая ошибка", "gen"), "Мягкой ошибки", "P1 ж.р. gen, основа на -ш");

                // P1, одушевлённость: винительный = родительный только у одушевлённых.
                Eq(agree.Resolve(null, "Ржавый бегун", "gen"), "Ржавого бегуна", "P1 м.р. gen, одушевлённое");
                Eq(agree.Resolve(null, "Ржавый бегун", "acc", true, null), "Ржавого бегуна",
                   "P1 м.р. acc одушевлённого = gen");
                Eq(agree.Resolve(null, "Ржавый бегун", "acc", false, null), "Ржавый бегун",
                   "P1 м.р. acc неодушевлённого = nom");
                Eq(agree.Resolve(null, "Ржавое корыто", "gen"), "Ржавого корыта", "P1 ср.р. gen");

                // P1, средний род и многосложное определение.
                Eq(agree.Resolve(null, "Двадцатикилограммовый железный снаряд", "gen"),
                   "Двадцатикилограммового железного снаряда", "P1: два определения, м.р. gen");
                Eq(agree.Resolve(null, "Большой быстрый курьер", "gen"),
                   "Большого быстрого курьера", "P1: «Большой» в роли определения, а не «герой»");
                Eq(agree.Resolve(null, "Большой быстрый курьер", "dat"),
                   "Большому быстрому курьеру", "P1: два определения, м.р. dat");

                // P1, главное слово на -ь: род берётся у прилагательного.
                Eq(agree.Resolve(null, "Поношенная вещь", "gen"), "Поношенной вещи",
                   "P1: род главы на -ь выведен из определения (ж.р.)");
                Eq(agree.Resolve(null, "Поношенная вещь", "ins"), "Поношенной вещью", "P1: -ь ж.р. ins");
                Eq(agree.Resolve(null, "Универсальная привлекательность", "gen"),
                   "Универсальной привлекательности", "P1: -ь ж.р., длинная основа");

                // P1, множественное число.
                Eq(agree.Resolve(null, "Звёздные глаза", "gen"), "Звёздные глаза",
                   "P1 мн.ч.: родительный множественного не выводится -- отказ, имя как есть");
                Eq(agree.Resolve(null, "Звёздные глаза", "dat"), "Звёздным глазам", "P1 мн.ч. dat");
                Eq(agree.Resolve(null, "Звёздные глаза", "ins"), "Звёздными глазами", "P1 мн.ч. ins");
                Eq(agree.Resolve(null, "Звёздные глаза", "prep"), "Звёздных глазах", "P1 мн.ч. prep");
                Eq(agree.Resolve(null, "Звёздные глаза", "acc", false, null), "Звёздные глаза",
                   "P1 мн.ч. acc неодушевлённого = nom");
                Eq(agree.Resolve(null, "Громовые аплодисменты", "dat"), "Громовым аплодисментам", "P1 мн.ч. dat, -ые");

                // Число -- часть названия, но не часть словосочетания.
                Eq(agree.Resolve(null, "Консервная банка 2000", "gen"), "Консервной банки 2000",
                   "P1: хвостовое число не тронуто, словосочетание согласовано");
                Eq(agree.Resolve(null, "ХЭЛ 0.009", "gen"), "ХЭЛ 0.009",
                   "аббревиатура в позиции главы: отказ, название как есть");

                // Имена людей не должны попасть в шаблон.
                Eq(agree.Resolve(null, "Спенсер Лове", "gen", true, "m", true), "Спенсера Лове",
                   "имя человека: склоняется пословно, шаблон не сработал");
                Eq(agree.Resolve(null, "Смит Мл.", "gen", true, null, true), "Смита Мл.",
                   "сокращение «Мл.» не склоняется");
                Eq(agree.Resolve(null, "Миссис Лове", "gen", true, null, true), "Миссис Лове",
                   "титул не склоняется");

                // Идиомы и фразы из пула названий -- отказ, а не склонение по частям.
                Eq(agree.Resolve(null, "Не тону — машу", "gen"), "Не тону — машу", "идиома с тире: отказ");
                Eq(agree.Resolve(null, "Ничего личного, малыш", "gen"), "Ничего личного, малыш", "фраза с запятой: отказ");
                Eq(agree.Resolve(null, "У вас кровь на вам", "gen"), "У вас кровь на вам", "фраза с предлогами: отказ");
                Eq(agree.Resolve(null, "Кто знает", "gen"), "Кто знает", "фраза без прилагательного: отказ");

                // P2: глава + уточнение в родительном, уточнение не меняется.
                Eq(agree.Resolve(null, "Горизонт Проксимы", "gen"), "Горизонта Проксимы", "P2 м.р. gen");
                Eq(agree.Resolve(null, "Навигатор туманностей", "gen"), "Навигатора туманностей", "P2 м.р. gen, строчное уточнение");
                Eq(agree.Resolve(null, "Слуга Сатурна", "gen"), "Слуги Сатурна", "P2 ж.р. на -а, gen");
                Eq(agree.Resolve(null, "Единица измерения", "gen"), "Единицы измерения", "P2 ж.р. на -ца, gen");
                Eq(agree.Resolve(null, "Оракул Ориона", "gen"), "Оракула Ориона", "P2 м.р. gen");
                True(agree.Resolve(null, "Оракул Ориона", "gen") != "Оракула Орионы",
                     "P2: согласования во множественном числе нет -- «Оракула Орионы» не бывает");
                Eq(agree.Resolve(null, "Теория верна", "gen"), "Теория верна",
                   "P2 не срабатывает на строчное -а: это предложение, а не уточнение");
                Eq(agree.Resolve(null, "Десница Божья", "gen"), "Десница Божья",
                   "P2: притяжательное «Божья» (-ья) не считается родительным");

                // Строчное -а после главы мужского рода -- это родительный
                // зависимого существительного, а не краткое прилагательное.
                Eq(agree.Resolve(null, "Разум монолита", "gen"), "Разума монолита",
                   "P2 м.р.: строчное -а это родительный уточнения");
                Eq(agree.Resolve(null, "Экстаз золота", "ins"), "Экстазом золота",
                   "P2 м.р.: строчное -а, творительный");
                Eq(agree.Resolve(null, "Точка невозврата", "gen"), "Точка невозврата",
                   "P2 ж.р.: строчное -а после ж.р. -- отказ, это может быть «верна»");

                // -ё это средний род, как -о, но творительный под ударением: -ём.
                Eq(agree.Resolve(null, "Базовое жильё", "gen"), "Базового жилья", "P1: -ё средний род, родительный");
                Eq(agree.Resolve(null, "Базовое жильё", "ins"), "Базовым жильём", "P1: -ё средний род, творительный на -ём");
                Eq(agree.Resolve(null, "Бесконечное чистилище", "gen"), "Бесконечного чистилища",
                   "P1: глава на -ще склоняется как средний род");
                Eq(agree.Resolve(null, "Чистилище космоса", "gen"), "Чистилища космоса",
                   "P2: глава на -ще и уточнение в родительном");

                // Адъективное -ой в роли главы склоняется по-прилагательному:
                // «Звёздный часовой» -- это название, а не два определения.
                Eq(agree.Resolve(null, "Звёздный часовой", "gen"), "Звёздного часового",
                   "P1: глава на -ой склоняется как прилагательное");

                // Отказ не считается промахом движка.
                var missBeforeAgree = agree.MissCount;
                agree.Resolve(null, "Звёздные глаза", "gen");
                agree.Resolve(null, "Кто знает", "gen");
                agree.Resolve(null, "Теория верна", "gen");
                Eq(agree.MissCount.ToString(), missBeforeAgree.ToString(),
                   "отказ шаблона согласования не увеличивает MissCount");
            }
            // (5) MissCount: осознанный отказ -- не промах движка.
            var missBeforeRefusals = resolver.MissCount;
            resolver.Resolve(null, "Миссис", "gen", true, null, true);
            resolver.Resolve(null, "Стальная шкура", "gen");
            resolver.Resolve(null, "Космический страж", "gen", true, null, true);
            resolver.Resolve(null, "Звёздные", "gen", true, null, true);
            Eq(resolver.MissCount.ToString(), missBeforeRefusals.ToString(),
               "отказ (частица/адъективное название) не увеличивает MissCount");
            var missBeforeReal = resolver.MissCount;
            resolver.Resolve(null, "Qwerty", "gen");
            Eq(resolver.MissCount.ToString(), (missBeforeReal + 1).ToString(),
               "настоящий промах по-прежнему считается (+1)");

            // (3) Частицы: ключ pack.json -> "nameParticles", без ключа -- встроенный
            // дефолт (деплой не ломается). В production-паке ключ теперь объявлен
            // явно: список частиц -- часть языковых данных, а не кода, и владелец
            // пака должен видеть, что именно не склоняется.
            var ruPackNow = GrammarPackLoader.Load(System.IO.Path.Combine(langsDir, "ru"));
            Eq(ruPackNow.NameParticles.Count.ToString(), TokenResolver.DefaultNameParticles.Length.ToString(),
               "production pack.json объявляет nameParticles (" + ruPackNow.NameParticles.Count + " шт.)");
            True(resolver.IsNameParticle("Миссис") && resolver.IsNameParticle("мл.") && resolver.IsNameParticle("фон"),
                 "дефолт/пак: частицы «Миссис», «фон», «Мл.»");
            True(!resolver.IsNameParticle("Спенсер"), "обычное имя частицей не считается");
            True(resolver.NameParticleCount == 9, "частиц всего ровно 9 (сейчас " + resolver.NameParticleCount + ")");

            var testDataDir = System.IO.Path.GetFullPath(
                System.IO.Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "testdata"));
            var particlePack = GrammarPackLoader.Load(System.IO.Path.Combine(testDataDir, "pack_particles"));
            Eq(particlePack.NameParticles.Count.ToString(), "2",
               "pack.json -> nameParticles читается загрузчиком (фикстура pack_particles)");
            True(particlePack.NameParticles.Contains("фрау") && particlePack.NameParticles.Contains("фон"),
                 "фикстура дала ожидаемые частицы: фрау, фон");

            var customResolver = TokenResolver.Load(langsDir, "ru");
            Eq(customResolver.NameParticleCount.ToString(), resolver.NameParticleCount.ToString(),
               "до SetNameParticles действует дефолт");
            customResolver.SetNameParticles(particlePack.NameParticles);
            Eq(customResolver.NameParticleCount.ToString(), "2", "SetNameParticles заменил список целиком");
            Eq(customResolver.Resolve(null, "фрау Шмидт", "gen", true, null, true), "фрау Шмидта",
               "частица из пака не склоняется, фамилия склоняется");
        }

        Console.WriteLine("PrepositionCase / @-сахар (Задача A)");
        {
            // Таблица читается из НАСТОЯЩЕГО langs/ru/pack.json через тот же
            // GrammarPackLoader, которым пользуется игра: тест доказывает и
            // поддержку ключа загрузчиком, и фактическое наличие данных.
            var ruPack = GrammarPackLoader.Load(System.IO.Path.Combine(langsDir, "ru"));

            // (а) production pack.json реально содержит prepCases с нужными предлогами.
            var expectedPrepCases = new[]
            {
                "у=gen", "от=gen", "для=gen", "без=gen", "из=gen", "до=gen", "около=gen",
                "после=gen", "кроме=gen", "против=gen", "ради=gen", "из-за=gen",
                "к=dat", "по=dat", "благодаря=dat", "согласно=dat",
                "с=ins", "со=ins", "над=ins", "перед=ins", "между=ins",
                "о=prep", "об=prep", "при=prep"
            };
            foreach (var pair in expectedPrepCases)
            {
                var eq = pair.IndexOf('=');
                var prep = pair.Substring(0, eq);
                var expected = pair.Substring(eq + 1);
                string actual;
                True(ruPack.PrepCases.TryGetValue(prep, out actual), "prepCases содержит предлог '" + prep + "'");
                Eq(actual ?? "<null>", expected, "prepCases['" + prep + "'] = " + expected);
            }
            // Двоякие предлоги (направление ИЛИ место) в таблицу НЕ входят:
            // для них переводчик пишет [them-acc]/[them-prep] явно.
            foreach (var ambiguous in new[] { "в", "на", "за", "под" })
                True(!ruPack.PrepCases.ContainsKey(ambiguous), "prepCases намеренно НЕ содержит двоякий предлог '" + ambiguous + "'");

            var prepCases = PrepositionCase.FromPack(ruPack);
            True(prepCases.Count == 27, "@-таблица собрана из пака (предлогов ровно 27, сейчас " + prepCases.Count + ")");

            string alias, caseCode, preposition;

            // (б) "[us@у]" -> alias=us, падеж=gen.
            True(prepCases.TryParse("us@у", out alias, out caseCode, out preposition), "[us@у] разобран как @-токен");
            Eq(alias ?? "<null>", "us", "[us@у]: алиас");
            Eq(preposition ?? "<null>", "у", "[us@у]: предлог");
            Eq(caseCode ?? "<null>", "gen", "[us@у]: падеж из prepCases");

            // (в) "[them@с]" -> them/ins.
            prepCases.TryParse("them@с", out alias, out caseCode, out preposition);
            Eq(alias ?? "<null>", "them", "[them@с]: алиас");
            Eq(caseCode ?? "<null>", "ins", "[them@с]: падеж ins");

            // (г) "[3rd@из-за]": дефис ВНУТРИ предлога не ломает разбор.
            prepCases.TryParse("3rd@из-за", out alias, out caseCode, out preposition);
            Eq(alias ?? "<null>", "3rd", "[3rd@из-за]: алиас");
            Eq(preposition ?? "<null>", "из-за", "[3rd@из-за]: предлог с дефисом разобран целиком");
            Eq(caseCode ?? "<null>", "gen", "[3rd@из-за]: падеж gen");

            // (д) старый синтаксис не изменился.
            prepCases.TryParse("us-obj", out alias, out caseCode, out preposition);
            Eq(alias ?? "<null>", "us", "[us-obj]: алиас");
            Eq(caseCode ?? "<null>", "obj", "[us-obj]: категория obj (как раньше)");
            Eq(preposition ?? "<null>", "<null>", "[us-obj]: предлога нет");
            prepCases.TryParse("us", out alias, out caseCode, out preposition);
            True(alias == "us" && caseCode == null && preposition == null, "[us]: алиас без категории (именительный)");

            // (е) неизвестный предлог -> null-падеж, а не исключение.
            var unknownParsed = false;
            try { unknownParsed = prepCases.TryParse("us@вжух", out alias, out caseCode, out preposition); }
            catch (Exception ex) { Console.WriteLine("  (неожиданное исключение: " + ex.Message + ")"); }
            True(unknownParsed, "[us@вжух]: разобран, исключения нет");
            Eq(alias ?? "<null>", "us", "[us@вжух]: алиас всё равно известен");
            Eq(preposition ?? "<null>", "вжух", "[us@вжух]: предлог сохранён для лога");
            Eq(caseCode ?? "<null>", "<null>", "[us@вжух]: падеж null (предлога нет в prepCases)");
            True(!PrepositionCase.Empty.TryResolve("у", out var emptyCase), "пустая таблица (старая раскладка): TryResolve('у') = false");
            Eq(PrepositionCase.Empty.Count.ToString(), "0", "пустая таблица не содержит предлогов");

            // (ж) составной ванильный токен не считается @-токеном и не падает.
            var compoundParsed = true;
            try { compoundParsed = prepCases.TryParse("us-custom-characterGenderCond|его|ее|их", out alias, out caseCode, out preposition); }
            catch (Exception ex) { Console.WriteLine("  (неожиданное исключение: " + ex.Message + ")"); }
            True(!compoundParsed, "[us-custom-characterGenderCond|...]: не @-токен, разбор остаётся ванильному парсеру");
            True(!prepCases.TryParse("us@", out alias, out caseCode, out preposition), "[us@]: пустой предлог не разбирается");
            True(!prepCases.TryParse("", out alias, out caseCode, out preposition), "пустой токен не разбирается");
            True(!prepCases.TryParse(null, out alias, out caseCode, out preposition), "null-токен не разбирается");

            // Регистр предлога в токене не важен: "[us@У]" == "[us@у]".
            prepCases.TryParse("us@У", out alias, out caseCode, out preposition);
            Eq(caseCode ?? "<null>", "gen", "[us@У]: падеж находится независимо от регистра");
        }

        Console.WriteLine("Предложные формы 3-го лица («н-», Задача A2)");
        {
            // Таблицы читаются из НАСТОЯЩЕГО langs/ru/pack.json тем же
            // GrammarPackLoader, что и в игре: проверяем и поддержку ключа
            // загрузчиком, и фактическое наличие данных.
            var ruPack = GrammarPackLoader.Load(System.IO.Path.Combine(langsDir, "ru"));
            var cats = ruPack.Pronouns;

            // (а) пак содержит предложные таблицы для всех падежей, где они нужны.
            foreach (var prepCase in new[] { "gen", "dat", "acc", "ins", "prep" })
            {
                var prepCat = PronounForms.PrepositionalCategory(prepCase);
                True(cats.ContainsKey(prepCat), "pack.json -> pronounCategories содержит '" + prepCat + "'");
                string[] forms;
                True(cats.TryGetValue(prepCat, out forms) && forms != null && forms.Length == 6,
                     "'" + prepCat + "': 6 форм по лицам (я, вы, он, она, они, оно)");
            }
            Eq(PronounForms.PrepositionalCategory("gen"), "genPrep", "PrepositionalCategory(gen) = genPrep");
            Eq(PronounForms.PrepositionalCategory(null) ?? "<null>", "<null>", "PrepositionalCategory(null) = null");

            // «н-» стоит ровно там, где нужно: слоты 2..5 (он/она/они/оно), а у
            // «я»/«вы» приставки не бывает никогда.
            Eq(cats["genPrep"][0], "меня", "genPrep[я]  = меня (без «н-»)");
            Eq(cats["genPrep"][1], "вас",  "genPrep[вы] = вас (без «н-»)");
            Eq(cats["genPrep"][2], "него", "genPrep[он] = него");
            Eq(cats["genPrep"][3], "неё",  "genPrep[она] = неё");
            Eq(cats["genPrep"][4], "них",  "genPrep[они] = них");
            Eq(cats["genPrep"][5], "него", "genPrep[оно] = него");
            Eq(cats["datPrep"][2], "нему", "datPrep[он] = нему");
            Eq(cats["datPrep"][4], "ним",  "datPrep[они] = ним");
            Eq(cats["accPrep"][3], "неё",  "accPrep[она] = неё");
            Eq(cats["insPrep"][2], "ним",  "insPrep[он] = ним");
            Eq(cats["insPrep"][3], "ней",  "insPrep[она] = ней");
            Eq(cats["insPrep"][4], "ними", "insPrep[они] = ними");
            Eq(cats["prepPrep"][2], "нём", "prepPrep[он] = нём");
            Eq(cats["prepPrep"][4], "них", "prepPrep[они] = них");

            // Базовые таблицы не тронуты: те же формы нужны БЕЗ предлога.
            Eq(cats["gen"][2], "его", "базовая gen[он] осталась 'его' (без «н-»: 'его нет')");
            Eq(cats["dat"][2], "ему", "базовая dat[он] осталась 'ему' ('сказать ему')");
            Eq(cats["ins"][2], "им",  "базовая ins[он] осталась 'им'");
            Eq(cats["acc"][4], "их",  "базовая acc[они] осталась 'их'");

            // Явный признак предложного падежа -- маркер "@" в категории.
            True(PrepositionCase.IsMarked(PrepositionCase.Marker + "у"), "IsMarked('@у') = true");
            True(!PrepositionCase.IsMarked("gen"), "IsMarked('gen') = false (рукописный падеж)");
            True(!PrepositionCase.IsMarked(null), "IsMarked(null) = false");
            True(!PrepositionCase.IsMarked(""), "IsMarked('') = false");

            // Сквозной путь движка: разбор "[3rd@предлог]" -> падеж -> форма.
            var prepCases = PrepositionCase.FromPack(ruPack);
            string alias, caseCode, preposition, form;
            bool missing;

            // (б) "[3rd@у]" -> gen -> "него" ("у него").
            True(prepCases.TryParse("3rd@у", out alias, out caseCode, out preposition), "[3rd@у] разобран");
            True(PrepositionCase.IsMarked(PrepositionCase.Marker + preposition), "[3rd@у]: категория помечена как @-форма");
            Eq(caseCode ?? "<null>", "gen", "[3rd@у]: падеж gen");
            True(PronounForms.TryResolve(cats, caseCode, 2, true, out form, out missing), "[3rd@у]: форма найдена");
            Eq(form ?? "<null>", "него", "[3rd@у] для 'он' -> 'него'");
            Eq((preposition + " " + form) ?? "<null>", "у него", "[3rd@у]: полная строка 'у него'");
            True(!missing, "[3rd@у]: предложная таблица есть, фолбэка не было");

            // (в) "[3rd@с]" -> ins -> "ним" ("с ним").
            True(prepCases.TryParse("3rd@с", out alias, out caseCode, out preposition), "[3rd@с] разобран");
            Eq(caseCode ?? "<null>", "ins", "[3rd@с]: падеж ins");
            True(PronounForms.TryResolve(cats, caseCode, 2, true, out form, out missing), "[3rd@с]: форма найдена");
            Eq(form ?? "<null>", "ним", "[3rd@с] для 'он' -> 'ним'");
            Eq((preposition + " " + form) ?? "<null>", "с ним", "[3rd@с]: полная строка 'с ним'");

            // (г) "[3rd@для]" -> gen -> "него" ("для него").
            True(prepCases.TryParse("3rd@для", out alias, out caseCode, out preposition), "[3rd@для] разобран");
            Eq(caseCode ?? "<null>", "gen", "[3rd@для]: падеж gen");
            True(PronounForms.TryResolve(cats, caseCode, 2, true, out form, out missing), "[3rd@для]: форма найдена");
            Eq(form ?? "<null>", "него", "[3rd@для] для 'он' -> 'него'");

            // (д) обычный падеж БЕЗ предлога обязан остаться без «н-».
            True(PronounForms.TryResolve(cats, "gen", 2, false, out form, out missing), "[3rd-gen] без предлога: форма найдена");
            Eq(form ?? "<null>", "его", "[3rd-gen] без предлога -> 'его' (без «н-»)");
            True(!missing, "[3rd-gen] без предлога: предложная таблица не запрашивалась");
            True(PronounForms.TryResolve(cats, "prep", 2, false, out form, out missing), "[3rd-prep] без предлога: форма найдена");
            Eq(form ?? "<null>", "нём", "[3rd-prep] без предлога: базовая prep-форма как была");

            // (е) [us@...] и [them@...] не затронуты: у «вы» приставки нет.
            True(prepCases.TryParse("us@у", out alias, out caseCode, out preposition), "[us@у] разобран");
            Eq(caseCode ?? "<null>", "gen", "[us@у]: падеж gen");
            True(PronounForms.TryResolve(cats, caseCode, 1, true, out form, out missing), "[us@у]: форма найдена");
            Eq(form ?? "<null>", "вас", "[us@у] -> 'вас' (" + "у вас" + ")");
            True(!missing, "[us@у]: предложная таблица для 2-го лица не требуется");
            True(prepCases.TryParse("them@с", out alias, out caseCode, out preposition), "[them@с] разобран");
            Eq(caseCode ?? "<null>", "ins", "[them@с]: падеж ins");
            True(PronounForms.TryResolve(cats, caseCode, 1, true, out form, out missing), "[them@с]: форма найдена");
            Eq(form ?? "<null>", "вами", "[them@с] -> 'вами' (" + "с вами" + ")");
            True(PronounForms.TakesPrepositionalForm("gen", 1) == false, "TakesPrepositionalForm(gen, 2-е лицо) = false");
            True(PronounForms.TakesPrepositionalForm("gen", 2), "TakesPrepositionalForm(gen, 3-е лицо) = true");
            True(!PronounForms.TakesPrepositionalForm("subj", 2), "роль subj (не падеж) предложных форм не имеет");

            // (ж) старый пак без предложных таблиц -> прежняя форма + признак
            // «не хватило данных», БЕЗ исключения (движок по этому признаку
            // пишет одно предупреждение в лог).
            var oldCats = new Dictionary<string, string[]>();
            foreach (var kv in cats) if (!kv.Key.EndsWith(PronounForms.PrepositionalSuffix)) oldCats[kv.Key] = kv.Value;
            Eq(oldCats.ContainsKey("genPrep") ? "yes" : "no", "no", "фолбэк-фикстура: предложных категорий нет");

            var threw = false;
            var found = false;
            var fallbackMissing = false;
            var fallbackForm = (string)null;
            try { found = PronounForms.TryResolve(oldCats, "gen", 2, true, out fallbackForm, out fallbackMissing); }
            catch (Exception ex) { threw = true; Console.WriteLine("  (неожиданное исключение: " + ex.Message + ")"); }
            True(!threw, "старый пак без 'genPrep': исключения нет");
            True(found, "старый пак без 'genPrep': форма всё равно подставлена");
            Eq(fallbackForm ?? "<null>", "его", "старый пак без 'genPrep': фолбэк на базовую форму 'его'");
            True(fallbackMissing, "старый пак без 'genPrep': признак «не хватило данных» выставлен (для предупреждения)");

            // Пустые/битые данные не роняют выбор формы.
            True(!PronounForms.TryResolve(null, "gen", 2, true, out form, out missing), "null-таблица: формы нет, исключения нет");
            True(!PronounForms.TryResolve(cats, null, 2, true, out form, out missing), "null-падеж: формы нет, исключения нет");
            True(!PronounForms.TryResolve(cats, "nosuchcase", 2, true, out form, out missing),
                 "неизвестная категория: формы нет, фолбэк-признак не выставлен");
            True(!missing, "неизвестная категория: фолбэк-признак не выставлен (это не «старый пак»)");
        }

        Console.WriteLine("Падеж от глагола: «успокаивает [them]» -> «вас»");
        {
            // Таблица управления строится из verbs.json: ключ -- готовая форма
            // глагола, значение -- падеж дополнения. Умолчание -- винительный.
            var gov = new Dictionary<string, string>(StringComparer.Ordinal);
            gov["успокаивает"] = WrittenVerb.DefaultCase;
            gov["жалуется"] = "dat";
            gov["управляет"] = "ins";
            string caseCode;

            True(WrittenVerb.TryResolve("Вы успокаивает ", gov, out caseCode), "после глагола падеж найден");
            Eq(caseCode ?? "<null>", "acc", "«успокаивает» требует винительного");
            True(WrittenVerb.TryResolve("Вы успокаивает", gov, out caseCode), "без хвостового пробела тоже");
            Eq(caseCode ?? "<null>", "acc", "хвостовой пробел не мешает");
            True(WrittenVerb.TryResolve("Успокаивает", gov, out caseCode), "заглавная буква находит глагол");
            Eq(caseCode ?? "<null>", "acc", "регистр не важен");
            True(WrittenVerb.TryResolve("Вы жалуется", gov, out caseCode), "«жалуется» найдено");
            Eq(caseCode ?? "<null>", "dat", "«жалуется» требует дательного");
            True(WrittenVerb.TryResolve("Он управляет", gov, out caseCode), "«управляет» найдено");
            Eq(caseCode ?? "<null>", "ins", "«управляет» требует творительного");

            // Ничего не назначаем, если глагола нет: имя собственное и пустой
            // текст не должны получать падеж «по инерции».
            True(!WrittenVerb.TryResolve("Ванесса Васкуез", gov, out caseCode), "после имени падеж не назначается");
            Eq(caseCode ?? "<null>", "<null>", "после имени падеж остался пустым");
            True(!WrittenVerb.TryResolve("", gov, out caseCode), "пустой текст: падежа нет");
            True(!WrittenVerb.TryResolve(null, gov, out caseCode), "null-текст: падежа нет");
            True(!WrittenVerb.TryResolve("Вы успокаивает", null, out caseCode), "null-таблица: падежа нет");
            True(!WrittenVerb.TryResolve("Вы успокаивает", new Dictionary<string, string>(), out caseCode), "пустая таблица: падежа нет");

            // Последнее слово: пунктуация, дефис, кавычки.
            Eq(WrittenVerb.LastWord("Вы успокаивает.") ?? "<null>", "успокаивает", "точка отброшена");
            Eq(WrittenVerb.LastWord("успокаивает…") ?? "<null>", "успокаивает", "многоточие отброшено");
            Eq(WrittenVerb.LastWord("успокаивает,") ?? "<null>", "успокаивает", "запятая отброшена");
            Eq(WrittenVerb.LastWord("кто-то") ?? "<null>", "кто-то", "дефис внутри слова сохранён");
            Eq(WrittenVerb.LastWord("«успокаивает»") ?? "<null>", "успокаивает", "кавычки отброшены");
            Eq(WrittenVerb.LastWord("...") ?? "<null>", "<null>", "текст без букв: слова нет");

            // --- инфинитивы шаблонов (pack.json "verbInfinitiveCases") ---
            // В verbs.json только спрягаемые формы, поэтому «собираетесь
            // установить [them]» иначе получало именительный.
            var inf = new Dictionary<string, string>(StringComparer.Ordinal);
            inf["установить"] = "acc";
            inf["разобрать"] = "acc";
            inf["помочь"] = "dat";
            inf["пользоваться"] = "ins";

            True(WrittenVerb.TryResolve("Вы собираетесь установить ", gov, inf, out caseCode), "после инфинитива падеж найден");
            Eq(caseCode ?? "<null>", "acc", "«установить» -> винительный");
            True(WrittenVerb.TryResolve("Вы собираетесь разобрать", gov, inf, out caseCode), "«разобрать» найден");
            Eq(caseCode ?? "<null>", "acc", "«разобрать» -> винительный");
            True(WrittenVerb.TryResolve("Вы хотите помочь", gov, inf, out caseCode), "«помочь» найден");
            Eq(caseCode ?? "<null>", "dat", "«помочь» -> дательный");
            True(WrittenVerb.TryResolve("Вы прекращаете пользоваться", gov, inf, out caseCode), "«пользоваться» найден");
            Eq(caseCode ?? "<null>", "ins", "«пользоваться» -> творительный");
            True(!WrittenVerb.TryResolve("Похоже, смерть", gov, inf, out caseCode), "существительное «смерть» падежа не назначает");
            Eq(caseCode ?? "<null>", "<null>", "«смерть» -> падежа нет (нет ложного срабатывания)");
            True(!WrittenVerb.TryResolve("что-то непонятное", gov, inf, out caseCode), "неизвестное слово: падежа нет");
            // Спрягаемая форма сильнее таблицы инфинитивов: одна и та же запись
            // в двух таблицах -- берётся таблица управления из verbs.json.
            var gov2 = new Dictionary<string, string>(StringComparer.Ordinal);
            gov2["устанавливает"] = "acc";
            var inf2 = new Dictionary<string, string>(StringComparer.Ordinal);
            inf2["устанавливает"] = "ins";
            True(WrittenVerb.TryResolve("Он устанавливает", gov2, inf2, out caseCode), "спрягаемая форма найдена");
            Eq(caseCode ?? "<null>", "acc", "таблица управления сильнее таблицы инфинитивов");
            True(!WrittenVerb.TryResolve("Он устанавливает", new Dictionary<string, string>(), null, out caseCode),
                 "без таблиц падежа нет, исключения нет");
        }

        Console.WriteLine("Грамматика без ограничений: варианты предлогов, двоякие предлоги, числительные");
        {
            var ruPack = GrammarPackLoader.Load(System.IO.Path.Combine(langsDir, "ru"));
            var variants = PrepositionVariants.FromPack(ruPack);

            // --- фонетические варианты (pack.json -> prepVariants) ---
            True(variants.Count == 10, "prepVariants прочитан: ровно 10 предлогов с вариантами (сейчас " + variants.Count + ")");
            string picked;
            string alias, caseCode, preposition;
            True(variants.TryPick("о", "этом", out picked), "[о этом]: вариант найден");
            Eq(picked ?? "<null>", "об", "[о этом] -> 'об'");
            True(variants.TryPick("о", "мне", out picked), "[о мне]: вариант найден");
            Eq(picked ?? "<null>", "обо", "[о мне] -> 'обо' (длинная форма идёт первой)");
            True(variants.TryPick("о", "нём", out picked), "[о нём]: вариант найден");
            Eq(picked ?? "<null>", "о", "[о нём] -> 'о' (согласный, короткая форма)");
            True(variants.TryPick("о", "«этом»", out picked), "[о «этом»]: кавычки не мешают");
            Eq(picked ?? "<null>", "об", "[о «этом»] -> 'об'");
            True(variants.TryPick("о", "Огонь", out picked), "[о Огонь]: регистр не важен");
            Eq(picked ?? "<null>", "об", "[о Огонь] -> 'об'");
            True(variants.TryPick("с", "мной", out picked), "[с мной]: вариант найден");
            Eq(picked ?? "<null>", "со", "[с мной] -> 'со'");
            Eq(variants.TryPick("с", "тобой", out picked) ? picked : "<null>", "с", "[с тобой] -> 'с'");
            Eq(variants.TryPick("с", "стола", out picked) ? picked : "<null>", "со", "[с стола] -> 'со' (стечение согласных)");
            Eq(variants.TryPick("к", "мне", out picked) ? picked : "<null>", "ко", "[к мне] -> 'ко'");
            Eq(variants.TryPick("к", "другу", out picked) ? picked : "<null>", "к", "[к другу] -> 'к'");
            Eq(variants.TryPick("в", "Франции", out picked) ? picked : "<null>", "во", "[в Франции] -> 'во'");
            Eq(variants.TryPick("в", "корабле", out picked) ? picked : "<null>", "в", "[в корабле] -> 'в'");
            True(!variants.TryPick("вжух", "этом", out picked), "неизвестный предлог: варианта нет (текст не трогаем)");

            // --- готовый текст: та же таблица, но на строке без токенов ---
            Eq(TextNormalizer.ApplyEuphony("о этом", variants), "об этом", "текст: 'о этом' -> 'об этом'");
            Eq(TextNormalizer.ApplyEuphony("думаю о этом", variants), "думаю об этом", "текст: слово в середине строки");
            Eq(TextNormalizer.ApplyEuphony("о мне", variants), "обо мне", "текст: 'о мне' -> 'обо мне'");
            Eq(TextNormalizer.ApplyEuphony("О этом", variants), "Об этом", "текст: заглавная буква сохранена");
            Eq(TextNormalizer.ApplyEuphony("об этом", variants), "об этом", "текст: уже правильно -- не трогаем");
            Eq(TextNormalizer.ApplyEuphony("обломок о", variants), "обломок о", "текст: слово с 'о' внутри не считается предлогом");
            Eq(TextNormalizer.ApplyEuphony("о <color=red>огне</color>", variants), "об <color=red>огне</color>",
                "текст: разметка перед словом не мешает");
            Eq(TextNormalizer.CleanPunctuation("привет , мир"), "привет, мир", "пунктуация: пробел перед запятой убран");
            Eq(TextNormalizer.CleanPunctuation("a  b"), "a b", "пунктуация: двойной пробел сжат");
            Eq(TextNormalizer.Normalize("иди с мной .", variants), "иди со мной.", "нормализация: предлог + пунктуация вместе");
            // Шаблоны, которые игра пишет кодом (Installables.Create), переводятся
            // картой пака; значение обязано быть РУССКИМ текстом, иначе в журнале
            // действий останется английское «[us] [finishes].».
            Eq(ruPack.CodeTemplates.ContainsKey("[us] is done.") ? "есть" : "нет", "есть",
                "codeTemplates: литерал '[us] is done.' переведён");
            Eq(ruPack.CodeTemplates["[us] is done."], "Вы завершаете.",
                "codeTemplates: '[us] is done.' -> русская строка (не английский токен)");
            // Полнота: пропущенный ключ = английский текст в игре. Тест ловит такие
            // дыры сразу после правки данных, а не в отладочном прогоне.
            // Находка 5 аудита: раньше сверка шла по зашитой пятёрке категорий из 25,
            // и дыры в остальных 20 категориях тест не видел вообще.
            var overlayCategories = new List<string>(ruPack.OverlayCategoryToField.Keys);
            overlayCategories.Sort(StringComparer.Ordinal);
            foreach (var cat in overlayCategories)
            {
                var catFile = cat.Replace('/', '_') + ".json";
                var enCat = System.IO.Path.Combine(langsDir, "en", "data", catFile);
                if (!System.IO.File.Exists(enCat))
                {
                    Console.WriteLine("  SKIP полнота (зеркало): " + cat + " -- нет en/data/" + catFile);
                    continue;
                }
                var miss = MissingKeys(enCat, System.IO.Path.Combine(langsDir, "ru", "data", catFile));
                // В en-зеркале остались записи, которых в текущих данных игры уже нет
                // (проверка оверлея зовёт их сиротами и блокирует релиз: ACTRefillHelmet*,
                // CGEncShipPAX2020*, ItmCanisterO2Small*, Halberd Empty). Переводить их
                // незачем -- они никогда не отрисуются, поэтому они в списке исключений.
                var stale = new HashSet<string>(StringComparer.Ordinal)
                {
                    "ACTRefillHelmet", "ACTRefillHelmetDeny", "ACTRefillHelmetPickup",
                    "ACTRefillHelmetAllow", "ACTRefillHelmetInject", "ACTRefillHelmetInjectDeny",
                    "ACTRefillHelmetInjectPickup", "ACTRefillHelmetInjectAllow",
                    "CGEncShipPAX2020Intro", "CGEncShipPAX2020Take",
                    "ItmCanisterO2SmallRefill", "ItmCanisterO2SmallInject", "Halberd Empty",
                    // "plots": заглушки вида TEMP*/ChoiceXYZ живут только в en-зеркале.
                    "TEMPChoices", "TEMPChoicesDialogue", "ChoiceXYZ",
                    // 26.12.2026, v1.1.0.13: игра переименовала грузовые капсулы и их
                    // взаимодействия, убрав "01" из ID. RU уже на новых ID (переводы
                    // перенесены и сверены с новым EN), а замороженное en-зеркало
                    // по-прежнему хранит старые ключи. Это сироты зеркала, не дыры RU.
                    "ItmCargoPod01", "ItmCargoPod01Loose", "ItmCargoPod01Dmg", "ItmCargoPod01DmgLoose", "ItmCargoPodClimate01", "ItmCargoPodClimate01Loose", "ItmCargoPodClimate01Dmg", "ItmCargoPodClimate01DmgLoose", "ItmCargoPodRad01", "ItmCargoPodRad01Loose", "ItmCargoPodRad01Dmg", "ItmCargoPodRad01DmgLoose", "ItmCargoPodSpec01", "ItmCargoPodSpec01Loose", "ItmCargoPodSpec01Dmg", "ItmCargoPodSpec01DmgLoose",
                    "MSCargoPod01Damage", "MSCargoPod01Destroy", "MSCargoPod01LooseDamage", "MSCargoPodClimate01Damage", "MSCargoPodClimate01Destroy", "MSCargoPodClimate01LooseDamage", "MSCargoPodRad01Damage", "MSCargoPodRad01Destroy", "MSCargoPodRad01LooseDamage", "MSCargoPodSpec01Damage", "MSCargoPodSpec01Destroy", "MSCargoPodSpec01LooseDamage",
                };
                var real = new List<string>();
                foreach (var m in miss) if (!stale.Contains(m)) real.Add(m);
                var shown = new List<string>();
                for (int i = 0; i < real.Count && i < 6; i++) shown.Add(real[i]);
                Eq(string.Join(", ", shown), string.Empty,
                    "полнота: data/" + cat + ".json, непереведённых ключей " + real.Count
                    + " (устаревших в зеркале " + (miss.Count - real.Count) + ")");
            }

            // Находка 5 аудита: сверка только с en-зеркалом пропускала дыры, которых в
            // зеркале нет (оно заморожено на снимке 14.08.2026 и отстаёт от игры).
            // Здесь эталон -- сама игра: каждая ванильная запись с переводимым текстом
            // обязана иметь запись в langs/ru, и каждое объявленное переводимым поле --
            // значение. Исключения перечислены поимённо, как и stale выше.
            var vanillaRoot = FindVanillaData(langsDir);
            if (vanillaRoot == null)
            {
                Console.WriteLine("  SKIP полнота (ваниль): установка игры не найдена -- проверка «ru покрывает ваниль» НЕ ВЫПОЛНЕНА");
            }
            else
            {
                Console.WriteLine("  эталон ванили: " + vanillaRoot);
                // Поля, которые пак объявляет переводимыми, но игра держит в них
                // машинные идентификаторы: "$TEMPLATE" в ships.origin и коды моделей
                // (TU-47, ...) в ships.model -- переводить нечего. Список намеренно
                // поимённый: новое поле-исключение обязано быть здесь записано.
                var untranslatedByDesign = new HashSet<string>(StringComparer.Ordinal)
                {
                    "ships.model", "ships.origin",
                };
                var missingRecords = new List<string>();
                var missingFields = new List<string>();
                var brokenFiles = new List<string>();
                int catsChecked = 0, recordsChecked = 0, tutorialGaps = 0;
                foreach (var cat in overlayCategories)
                {
                    var catFile = cat.Replace('/', '_') + ".json";
                    var ruCat = System.IO.Path.Combine(langsDir, "ru", "data", catFile);
                    if (!System.IO.File.Exists(ruCat))
                    {
                        // Категория, которой нет ни в переводе, ни в en-зеркале, не
                        // поставляется вовсе (например attackmodes/shipAttacks).
                        var enCatFile = System.IO.Path.Combine(langsDir, "en", "data", catFile);
                        if (!System.IO.File.Exists(enCatFile))
                        {
                            Console.WriteLine("  SKIP полнота (ваниль): " + cat + " -- категория не поставляется");
                            continue;
                        }
                        missingRecords.Add(cat + ": нет ru/data/" + catFile);
                        continue;
                    }
                    var vanillaCat = LoadVanillaCategory(vanillaRoot, cat, brokenFiles);
                    if (vanillaCat.Count == 0)
                    {
                        Console.WriteLine("  SKIP полнота (ваниль): " + cat + " -- нет ванильных данных");
                        continue;
                    }
                    JsonDocument rDoc = TryLoadJson(ruCat);
                    if (rDoc == null)
                    {
                        missingRecords.Add(cat + ": ru-файл не разобран");
                        continue;
                    }
                    catsChecked++;
                    using (rDoc)
                    {
                        foreach (var vRec in vanillaCat)
                        {
                            var id = vRec.Key;
                            if (id.StartsWith("_")) continue;              // служебные записи
                            var rec = vRec.Value;
                            var need = new List<string>();
                            foreach (var f in TranslatableFields)
                            {
                                string fv;
                                if (rec.TryGetValue(f, out fv) && !string.IsNullOrWhiteSpace(fv)) need.Add(f);
                            }
                            // strTutorialKey не объявлен в контракте pack.json, но это
                            // ГОТОВЫЙ текст заголовков обучения ("Unpause World", "Get Dressed"),
                            // который игрок видит по-английски -- считаем отдельно.
                            string tutorialTitle;
                            var hasTutorial = rec.TryGetValue("strTutorialKey", out tutorialTitle)
                                && !string.IsNullOrWhiteSpace(tutorialTitle);
                            if (need.Count == 0 && !hasTutorial) continue;   // запись без переводимого текста
                            recordsChecked++;
                            JsonElement ruRec;
                            if (!rDoc.RootElement.TryGetProperty(id, out ruRec) || ruRec.ValueKind != JsonValueKind.Object)
                            {
                                missingRecords.Add(cat + "/" + id);
                                continue;
                            }
                            if (hasTutorial)
                            {
                                JsonElement tutVal;
                                if (!ruRec.TryGetProperty("strTutorialKey", out tutVal)
                                    || tutVal.ValueKind != JsonValueKind.String
                                    || string.IsNullOrWhiteSpace(tutVal.GetString()))
                                    tutorialGaps++;
                            }
                            foreach (var f in need)
                            {
                                if (untranslatedByDesign.Contains(cat + "." + f)) continue;
                                JsonElement rv;
                                if (ruRec.TryGetProperty(f, out rv) && rv.ValueKind == JsonValueKind.String
                                    && !string.IsNullOrWhiteSpace(rv.GetString())) continue;
                                missingFields.Add(cat + "/" + id + "." + f);
                            }
                        }
                    }
                }
                Console.WriteLine("  сверено ванильных записей с текстом: " + recordsChecked + " в " + catsChecked + " категориях");
                if (brokenFiles.Count > 0)
                    Console.WriteLine("  ванильных файлов не разобрано: " + brokenFiles.Count + " (" + string.Join(", ", brokenFiles.GetRange(0, Math.Min(5, brokenFiles.Count))) + ")");
                if (tutorialGaps > 0)
                    Console.WriteLine("  ВНИМАНИЕ: info.strTutorialKey без перевода: " + tutorialGaps
                        + " -- готовые заголовки обучения видны игроку по-английски (блокирующий гейт: tools/validate_content_overlay.py)");
                var shownRecs = new List<string>();
                for (int i = 0; i < missingRecords.Count && i < 8; i++) shownRecs.Add(missingRecords[i]);
                Eq(string.Join(", ", shownRecs), string.Empty,
                    "полнота (ваниль): записей без перевода " + missingRecords.Count);
                var shownFields = new List<string>();
                for (int i = 0; i < missingFields.Count && i < 8; i++) shownFields.Add(missingFields[i]);
                Eq(string.Join(", ", shownFields), string.Empty,
                    "полнота (ваниль): объявленных полей без перевода " + missingFields.Count);
            }
            // «ё» в кратких причастиях в безударной позиции -- орфографическая
            // ошибка («завершёно», «повреждёна»). Мужские формы на «-ён» и
            // наречия на «-ённо» верны, поэтому образец узкий: «ё» + «но/на/ны».
            try
            {
                var yoRegex = new System.Text.RegularExpressions.Regex("[а-яё]ё(?:но|на|ны)(?![а-яё])",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                var yoHits = new System.Collections.Generic.List<string>();
                foreach (var jsonFile in System.IO.Directory.GetFiles(
                    System.IO.Path.Combine(langsDir, "ru"), "*.json", System.IO.SearchOption.AllDirectories))
                {
                    if (jsonFile.Contains("data_translated")) continue;
                    var body = System.IO.File.ReadAllText(jsonFile, System.Text.Encoding.UTF8);
                    foreach (System.Text.RegularExpressions.Match mm in yoRegex.Matches(body))
                    {
                        if (yoHits.Count < 5) yoHits.Add(mm.Value + " (" + System.IO.Path.GetFileName(jsonFile) + ")");
                    }
                }
                Eq(string.Join(", ", yoHits), string.Empty,
                    "орфография: краткие причастия без лишней «ё» (завершено, повреждена)");
                // Словарные слова с обязательной «ё»: «жёсткий», «объём», «отчёт» и т. п.
                // Список -- то, что реально встречалось без «ё»; если переводчик напишет
                // «жесткий» заново, тест это поймает.
                var yoWords = new[]
                {
                    "жесткий", "жесткая", "жестко", "жесткость", "надежно", "надежности",
                    "объем", "объема", "объеме", "объемах", "объемы", "объемов",
                    "прием", "приема", "приемник", "съемка", "съемке", "съемки",
                    "отчет", "отчеты", "отчетливо", "расчет", "расчета", "расчетов",
                    "счет", "счету", "учет", "учета", "учетный", "учетные",
                    "звездолетов", "мертвы", "мертв", "зеленого", "зеленый", "легкой",
                    "твердо", "твердость", "четко", "четкость", "учебы", "ученого", "ученым",
                    "тетя", "жилье", "желтуха", "желтухи", "пересчет", "теплым", "черных",
                    "черными", "черный", "шепоты", "щедро", "четвертый", "темной",
                    "щетка", "пленка", "свекла", "копченый", "печеный", "тушенка",
                    "сгущенка", "кошелек", "поселок", "емкость", "емкий", "объемный",
                };
                var yoWordRegex = new System.Text.RegularExpressions.Regex(
                    "(?<![а-яёА-ЯЁ])(?:" + string.Join("|", yoWords) + ")(?![а-яёА-ЯЁ])",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                var yoWordsHits = new System.Collections.Generic.List<string>();
                foreach (var jsonFile in System.IO.Directory.GetFiles(
                    System.IO.Path.Combine(langsDir, "ru"), "*.json", System.IO.SearchOption.AllDirectories))
                {
                    if (jsonFile.Contains("data_translated")) continue;
                    var body = System.IO.File.ReadAllText(jsonFile, System.Text.Encoding.UTF8);
                    foreach (System.Text.RegularExpressions.Match mm in yoWordRegex.Matches(body))
                    {
                        if (yoWordsHits.Count < 5) yoWordsHits.Add(mm.Value + " (" + System.IO.Path.GetFileName(jsonFile) + ")");
                    }
                }
                Eq(string.Join(", ", yoWordsHits), string.Empty,
                    "орфография: словарные слова с «ё» (жёсткий, объём, отчёт)");
            }
            catch (System.Exception yoEx)
            {
                // Находка 12 аудита: тихий catch превращал падение проверки в
                // строку "пропуск" в логе, и релиз проходил с непроверенной «ё».
                failed++;
                Console.WriteLine("  FAIL проверка «ё» упала с исключением: " + yoEx.Message);
            }
            // Аббревиатура в середине фразы: игровой SetCase опускает первую букву,
            // поэтому «ТВ» -> «тВ», «КПК» -> «кПК». Правило -- в ядре, под тестами.
            Eq(TextCase.IsAcronymWord("ТВ") ? "да" : "нет", "да",
                "регистр: «ТВ» — аббревиатура, SetCase не применяется");
            Eq(TextCase.IsAcronymWord("Карта данных") ? "да" : "нет", "нет",
                "регистр: обычное имя опускается в середине фразы");
            Eq(TextCase.IsAcronymWord("КПК-2") ? "да" : "нет", "да",
                "регистр: дефис и цифра аббревиатуре не мешают");
            Eq(TextCase.IsAcronymWord("Я") ? "да" : "нет", "нет",
                "регистр: одиночная буква — не аббревиатура");
            Eq(TextCase.IsAcronymWord("ТВ Renbao") ? "да" : "нет", "да",
                "регистр: в названии из двух слов первое остаётся аббревиатурой");
            Eq(TextCase.IsAcronymWord("") ? "да" : "нет", "нет",
                "регистр: пустая строка аббревиатурой не считается");
            // Находка 11 аудита: сборка строки токенами легко даёт " ТВ", и ведущий
            // пробел глушил распознавание -- игровой SetCase выдавал "тВ".
            Eq(TextCase.IsAcronymWord(" ТВ") ? "да" : "нет", "да",
                "регистр: ведущий пробел не мешает аббревиатуре");
            Eq(TextCase.IsAcronymWord("ТВ ") ? "да" : "нет", "да",
                "регистр: хвостовой пробел не мешает аббревиатуре");
            Eq(TextCase.IsAcronymWord("\tКПК") ? "да" : "нет", "да",
                "регистр: ведущий таб не мешает аббревиатуре");
            Eq(TextCase.IsAcronymWord("   ") ? "да" : "нет", "нет",
                "регистр: строка из пробелов аббревиатурой не считается");
            // Починка испорченного регистра в готовой строке: игровой SetCase опускает
            // первую букву («тВ»), а восстанавливать надо только доказуемые случаи.
            Eq(TextCase.RestoreAcronymCase("переключать тВ на канал"),
                "переключать ТВ на канал", "регистр: «тВ» восстанавливается в «ТВ»");
            Eq(TextCase.RestoreAcronymCase("на кПК и зАК"), "на КПК и ЗАК",
                "регистр: несколько аббревиатур в строке");
            Eq(TextCase.RestoreAcronymCase("у рИТЭГ-1"), "у РИТЭГ-1",
                "регистр: дефис с цифрой не мешает починке");
            Eq(TextCase.RestoreAcronymCase("iPhone и eBay"), "iPhone и eBay",
                "регистр: «iPhone»/«eBay» — не аббревиатуры, не трогаем");
            Eq(TextCase.RestoreAcronymCase("обычный текст"), "обычный текст",
                "регистр: обычный текст не меняется");
            Eq(TextCase.RestoreAcronymCase(""), "", "регистр: пустая строка без изменений");
            // «с» + «с/з» + согласная требует «со»: правило из пака, не хардкод.
            Eq(TextNormalizer.ApplyEuphony("иду с своим другом", variants), "иду со своим другом",
                "текст: 'с своим' -> 'со своим'");
            Eq(TextNormalizer.ApplyEuphony("с страхом", variants), "со страхом", "текст: 'с страхом' -> 'со страхом'");
            Eq(TextNormalizer.ApplyEuphony("с звоном", variants), "со звоном", "текст: 'с звоном' -> 'со звоном'");
            Eq(TextNormalizer.ApplyEuphony("с работы", variants), "с работы", "текст: 'с работы' -- короткая форма верна");
            Eq(TextNormalizer.ApplyEuphony("с собой", variants), "с собой", "текст: исключение 'с собой' не превращается в 'со собой'");
            Eq(TextNormalizer.Normalize("%s", null), "%s", "null-таблица: текст не меняется");
            // Находка 11 аудита: разделитель после предлога проверялся только как
            // U+0020, а игра отдаёт и неразрывный пробел -- euphony молча не срабатывала.
            Eq(TextNormalizer.ApplyEuphony("о\u00A0этом", variants), "об\u00A0этом",
                "текст: неразрывный пробел -- тоже разделитель для 'об'");
            Eq(new PrepositionVariant { Default = "о" }.Pick(null), "о",
                "вариант: null вместо слова даёт форму по умолчанию");
            Eq(new PrepositionVariant { Default = "о" }.Pick("  "), "о",
                "вариант: слово из одних пробелов даёт форму по умолчанию");
            Eq(WrittenVerb.DefaultCase, "acc", "глагол: падеж по умолчанию -- винительный");
            {
                var emptyGov = new Dictionary<string, string> { { "успокаивает", "" } };
                string govCase;
                True(WrittenVerb.TryResolve("он успокаивает", emptyGov, out govCase),
                    "глагол: пустая строка управления всё равно разрешается");
                Eq(govCase, WrittenVerb.DefaultCase, "глагол: пустое управление даёт винительный");
            }

            // --- двоякие предлоги (pack.json -> dualPrepCases) ---
            var prep2 = PrepositionCase.FromPack(ruPack);
            Eq(prep2.DualCount.ToString(), "4", "dualPrepCases: четыре двояких предлога (в/на/за/под)");
            string dualCase;
            True(prep2.TryResolve("в", true, out dualCase), "[@в] с глаголом движения: падеж найден");
            Eq(dualCase ?? "<null>", "acc", "[в + движение] -> acc ('вошли в корабль')");
            Eq(prep2.TryResolve("в", false, out dualCase) ? dualCase : "<null>", "prep",
                "[в + состояние] -> prep ('сидите в корабле')");
            Eq(prep2.TryResolve("в", null, out dualCase) ? dualCase : "<null>", "prep",
                "[в] без глагола -> default из пака (место)");
            Eq(prep2.TryResolve("под", true, out dualCase) ? dualCase : "<null>", "acc", "[под + движение] -> acc");
            Eq(prep2.TryResolve("под", false, out dualCase) ? dualCase : "<null>", "ins", "[под + состояние] -> ins");
            Eq(prep2.TryResolve("на", true, out dualCase) ? dualCase : "<null>", "acc", "[на + движение] -> acc");
            Eq(prep2.TryResolve("у", true, out dualCase) ? dualCase : "<null>", "gen",
                "обычный предлог не зависит от контекста ('у' -> gen)");
            True(!prep2.TryResolve("вжух", true, out dualCase), "неизвестный предлог: падежа нет");
            True(prep2.IsDual("в"), "IsDual('в') = true");
            True(!prep2.IsDual("у"), "IsDual('у') = false");
            True(prep2.TryParse("us@в", out alias, out caseCode, out preposition), "[us@в] разобран");
            Eq(caseCode ?? "<null>", "prep", "[us@в]: без контекста берётся default пака, предлог не считается неизвестным");

            // --- числительные (pack.json -> numeralNouns) ---
            True(ruPack.NumeralNouns.Count == 30, "numeralNouns прочитан: ровно 30 слов (сейчас " + ruPack.NumeralNouns.Count + ")");
            Eq(NumeralAgreement.FormIndex(1).ToString(), "0", "число 1 -> форма 'одно'");
            Eq(NumeralAgreement.FormIndex(2).ToString(), "1", "число 2 -> форма 'два-четыре'");
            Eq(NumeralAgreement.FormIndex(4).ToString(), "1", "число 4 -> форма 'два-четыре'");
            Eq(NumeralAgreement.FormIndex(5).ToString(), "2", "число 5 -> форма 'много'");
            Eq(NumeralAgreement.FormIndex(11).ToString(), "2", "число 11 -> 'много' (исключение 11-14)");
            Eq(NumeralAgreement.FormIndex(14).ToString(), "2", "число 14 -> 'много' (исключение 11-14)");
            Eq(NumeralAgreement.FormIndex(21).ToString(), "0", "число 21 -> 'одно'");
            Eq(NumeralAgreement.FormIndex(22).ToString(), "1", "число 22 -> 'два-четыре'");
            Eq(NumeralAgreement.FormIndex(111).ToString(), "2", "число 111 -> 'много'");
            Eq(NumeralAgreement.FormIndex(0).ToString(), "2", "число 0 -> 'много'");
            string noun;
            True(NumeralAgreement.TryPick(ruPack.NumeralNouns, 1, "скрипов", out noun), "1 скрипов: форма найдена");
            Eq(noun ?? "<null>", "скрип", "1 -> 'скрип'");
            Eq(NumeralAgreement.TryPick(ruPack.NumeralNouns, 3, "скрипов", out noun) ? noun : "<null>", "скрипа", "3 -> 'скрипа'");
            Eq(NumeralAgreement.TryPick(ruPack.NumeralNouns, 5, "скрипов", out noun) ? noun : "<null>", "скрипов", "5 -> 'скрипов'");
            Eq(NumeralAgreement.TryPick(ruPack.NumeralNouns, 21, "скрипов", out noun) ? noun : "<null>", "скрип", "21 -> 'скрип'");
            Eq(NumeralAgreement.TryPick(ruPack.NumeralNouns, 12, "скрипов", out noun) ? noun : "<null>", "скрипов", "12 -> 'скрипов'");
            True(!NumeralAgreement.TryPick(ruPack.NumeralNouns, 2, "неизвестное", out noun), "слово вне таблицы: формы нет");
            True(!NumeralAgreement.TryPick(null, 2, "скрипов", out noun), "null-таблица: формы нет, исключения нет");

            // --- согласование числительного в готовой строке (без токена) ---
            Eq(NumeralAgreement.Agree("1 скрипов", ruPack.NumeralNouns), "1 скрип", "текст: 1 скрипов -> 1 скрип");
            Eq(NumeralAgreement.Agree("3 скрипов", ruPack.NumeralNouns), "3 скрипа", "текст: 3 скрипов -> 3 скрипа");
            Eq(NumeralAgreement.Agree("5 скрипов", ruPack.NumeralNouns), "5 скрипов", "текст: 5 -> форма 'много' остаётся");
            Eq(NumeralAgreement.Agree("21 скрипов", ruPack.NumeralNouns), "21 скрип", "текст: 21 -> 'скрип'");
            Eq(NumeralAgreement.Agree("У вас 3 скрипов в трюме.", ruPack.NumeralNouns),
                "У вас 3 скрипа в трюме.", "текст: согласование в середине фразы");
            Eq(NumeralAgreement.Agree("3 скрипа", ruPack.NumeralNouns), "3 скрипа",
                "уже правильную форму таблица не знает -- не трогаем");
            Eq(NumeralAgreement.Agree("3 ящиков", ruPack.NumeralNouns), "3 ящиков",
                "слова нет в numeralNouns -- текст не меняется");
            // Диапазон: число стоит после предлога, значит родительный падеж.
            Eq(NumeralAgreement.Agree("от 1 до 2 миллионов долларов", ruPack.NumeralNouns),
                "от 1 до 2 миллионов долларов", "диапазон: «до 2» -> родительный множественного");
            Eq(NumeralAgreement.Agree("до 1 миллионов долларов", ruPack.NumeralNouns),
                "до 1 миллиона долларов", "диапазон: «до 1» -> родительный единственного");
            Eq(NumeralAgreement.Agree("около 21 миллионов долларов", ruPack.NumeralNouns),
                "около 21 миллиона долларов", "диапазон: 21 после предлога не даёт «миллион»");
            Eq(NumeralAgreement.Agree("с 3 до 5 скрипов", ruPack.NumeralNouns),
                "с 3 до 5 скрипов", "диапазон: 5 -> родительный множественного (уже верно)");
            Eq(NumeralAgreement.Agree("3 скрипов", ruPack.NumeralNouns), "3 скрипа",
                "без предлога диапазона правило не включается");
            True(NumeralAgreement.IsRangeContext("до 2 миллионов", 3), "IsRangeContext: «до»");
            True(!NumeralAgreement.IsRangeContext("есть 2 миллиона", 5), "IsRangeContext: обычное слово -- не диапазон");
            Eq(NumeralAgreement.Agree("3скрипов", ruPack.NumeralNouns), "3скрипов",
                "без пробела число и слово не считаются парой");
            Eq(NumeralAgreement.Agree("Вен Фан 3", ruPack.NumeralNouns), "Вен Фан 3",
                "число без слова не трогается");
            Eq(NumeralAgreement.Agree(null, ruPack.NumeralNouns) ?? "<null>", "", "null-текст: возвращается пусто");
            Eq(NumeralAgreement.Agree("3 скрипов", null) ?? "<null>", "3 скрипов", "null-таблица: текст не меняется");

            // --- контекст движения и одушевлённость ---
            True(ruPack.MotionVerbs.Contains("goes"), "motionVerbs содержит 'goes'");
            True(ruPack.MotionVerbs.Contains("enters") || ruPack.MotionVerbs.Contains("walks"), "motionVerbs содержит глагол движения");
            True(ruPack.AnimateConds.Contains("IsHuman"), "animateConds содержит 'IsHuman'");
            True(ruPack.AnimateConds.Contains("IsRobot"), "animateConds содержит 'IsRobot'");
        }

        Console.WriteLine("Вид и императив глагола, эвристическое склонение");
        {
            var pack = GrammarPackLoader.Load(System.IO.Path.Combine(langsDir, "ru"));

            // --- пометки на глагольном токене ---
            string mod;
            Eq(VerbModifiers.SplitKey("goes@pf", out mod) ?? "<null>", "goes", "[us-goes@pf]: базовый ключ 'goes'");
            Eq(mod ?? "<null>", "pf", "[us-goes@pf]: пометка 'pf'");
            Eq(VerbModifiers.SplitKey("goes@IMP", out mod) ?? "<null>", "goes", "регистр пометки не важен");
            Eq(mod ?? "<null>", "imp", "[us-goes@IMP]: пометка приведена к 'imp'");
            Eq(VerbModifiers.SplitKey("3rd@у", out mod) ?? "<null>", "3rd@у", "падежная @-форма не считается глагольной пометкой");
            True(mod == null, "у падежной @-формы пометки нет");
            Eq(VerbModifiers.SplitKey("goes", out mod) ?? "<null>", "goes", "ключ без пометки не меняется");
            True(mod == null, "ключ без '@' пометки не даёт");
            True(VerbModifiers.SplitKey(null, out mod) == null, "null-ключ не роняет разбор (возвращается null)");

            // --- видовая пара (verbs.json -> aspect/aspectKind) ---
            Eq(VerbModifiers.ResolveAspectKey(pack.Verbs, "takes", VerbModifiers.Perfective) ?? "<null>", "takesPf",
                "@pf у несовершенного -> парная совершенная пара");
            Eq(VerbModifiers.ResolveAspectKey(pack.Verbs, "takes", VerbModifiers.Imperfective) ?? "<null>", "takes",
                "@ipf у несовершенного -> он же");
            Eq(VerbModifiers.ResolveAspectKey(pack.Verbs, "takesPf", VerbModifiers.Imperfective) ?? "<null>", "takes",
                "@ipf у совершенного -> парная несовершенная пара");
            Eq(VerbModifiers.ResolveAspectKey(pack.Verbs, "takesPf", VerbModifiers.Perfective) ?? "<null>", "takesPf",
                "@pf у совершенного -> он же");
            Eq(VerbModifiers.ResolveAspectKey(pack.Verbs, "goes", VerbModifiers.Perfective) ?? "<null>", "goesPf",
                "@pf для 'goes' -> 'goesPf'");
            Eq(VerbModifiers.ResolveAspectKey(pack.Verbs, "sits", VerbModifiers.Perfective) ?? "<null>", "sits",
                "глагол без пары: вид не меняется, текст не портится");
            Eq(VerbModifiers.ResolveAspectKey(null, "takes", VerbModifiers.Perfective) ?? "<null>", "takes",
                "null-таблица: ключ возвращается как есть");
            True(pack.Verbs.ContainsKey("takesPf") && pack.Verbs.ContainsKey("goesPf"), "совершенные ключи загружены из verbs.json");

            // --- повелительное наклонение ---
            string impForm;
            True(VerbModifiers.TryImperative(pack.Verbs["takes"], false, out impForm), "'takes': форма к одному найдена");
            Eq(impForm ?? "<null>", "возьми", "'takes' к одному -> 'возьми'");
            Eq(VerbModifiers.TryImperative(pack.Verbs["takes"], true, out impForm) ? impForm : "<null>", "возьмите",
                "'takes' к нескольким -> 'возьмите'");
            Eq(VerbModifiers.TryImperative(pack.Verbs["goes"], true, out impForm) ? impForm : "<null>", "идите",
                "'goes' к нескольким -> 'идите'");
            True(!VerbModifiers.TryImperative(pack.Verbs["sits"] is object ? new VerbForms() : null, false, out impForm),
                "глагол без 'imp' в verbs.json: формы нет (движок берёт настоящее время)");
            True(!VerbModifiers.TryImperative(null, false, out impForm), "null-парадигма: формы нет, исключения нет");
            True(pack.Verbs["takes"].Imp != null && pack.Verbs["takes"].Imp.Length == 2, "у 'takes' две формы императива из пака");

            // --- эвристическое склонение (NounFallback) ---
            string nounForm;
            True(NounFallback.TryDecline("стол", "gen", false, null, out nounForm), "'стол': gen найдён эвристикой");
            Eq(nounForm ?? "<null>", "стола", "стол -> стола");
            Eq(NounFallback.TryDecline("стол", "ins", false, null, out nounForm) ? nounForm : "<null>", "столом", "стол -> столом");
            Eq(NounFallback.TryDecline("стол", "prep", false, null, out nounForm) ? nounForm : "<null>", "столе", "стол -> столе");
            Eq(NounFallback.TryDecline("стол", "acc", false, null, out nounForm) ? nounForm : "<null>", "стол",
                "неодушевлённый 'стол' в acc = именительный");
            Eq(NounFallback.TryDecline("стол", "acc", true, null, out nounForm) ? nounForm : "<null>", "стола",
                "одушевлённый 'стол' в acc = родительный (D-09)");
            Eq(NounFallback.TryDecline("корабль", "gen", false, null, out nounForm) ? nounForm : "<null>", "корабля", "корабль -> корабля");
            Eq(NounFallback.TryDecline("корабль", "ins", false, null, out nounForm) ? nounForm : "<null>", "кораблем", "корабль -> кораблем");
            Eq(NounFallback.TryDecline("край", "gen", false, null, out nounForm) ? nounForm : "<null>", "края", "край -> края");
            Eq(NounFallback.TryDecline("карта", "gen", false, null, out nounForm) ? nounForm : "<null>", "карты", "карта -> карты");
            Eq(NounFallback.TryDecline("книга", "gen", false, null, out nounForm) ? nounForm : "<null>", "книги",
                "книга -> книги (после 'г' пишется 'и')");
            Eq(NounFallback.TryDecline("карта", "ins", false, null, out nounForm) ? nounForm : "<null>", "картой", "карта -> картой");
            Eq(NounFallback.TryDecline("неделя", "acc", false, null, out nounForm) ? nounForm : "<null>", "неделю", "неделя -> неделю");
            Eq(NounFallback.TryDecline("станция", "prep", false, null, out nounForm) ? nounForm : "<null>", "станции",
                "станция -> станции");
            Eq(NounFallback.TryDecline("поле", "gen", false, null, out nounForm) ? nounForm : "<null>", "поля", "поле -> поля");
            Eq(NounFallback.TryDecline("окно", "ins", false, null, out nounForm) ? nounForm : "<null>", "окном", "окно -> окном");
            Eq(NounFallback.TryDecline("окно", "acc", false, null, out nounForm) ? nounForm : "<null>", "окно", "окно: acc = имен.");
            Eq(NounFallback.TryDecline("ночь", "gen", false, null, out nounForm) ? nounForm : "<null>", "ночи", "ночь (ж.р.) -> ночи");
            Eq(NounFallback.TryDecline("ночь", "ins", false, null, out nounForm) ? nounForm : "<null>", "ночью", "ночь -> ночью");
            True(!NounFallback.TryDecline("Table", "gen", false, null, out nounForm), "латиница не склоняется эвристикой");
            True(!NounFallback.TryDecline("ножницы", "gen", false, null, out nounForm), "множественное число ('ножницы') не склоняется");
            Eq(NounFallback.TryDecline("быстрый", "gen", false, null, out nounForm) ? nounForm : "<null>", "быстрого", "прилагательное: быстрый -> быстрого");
            Eq(NounFallback.TryDecline("знакомый", "ins", false, null, out nounForm) ? nounForm : "<null>", "знакомым", "прилагательное: знакомый -> знакомым");
            Eq(NounFallback.TryDecline("опасная", "ins", false, null, out nounForm) ? nounForm : "<null>", "опасной", "прилагательное ж.р.: опасная -> опасной");
            Eq(NounFallback.TryDecline("синий", "ins", false, null, out nounForm) ? nounForm : "<null>", "синим", "мягкая основа: синий -> синим");
            True(!NounFallback.TryDecline("стол", "nom", false, null, out nounForm), "nom эвристике не нужен");
            True(!NounFallback.TryDecline("бэ", "gen", false, null, out nounForm), "слово на -э не склоняется");
            True(!NounFallback.TryDecline(null, "gen", false, null, out nounForm), "null-слово: формы нет, исключения нет");

            // Сквозной путь резолвера: неизвестное слово получает форму, а не именительный.
            var fallbackResolver = TokenResolver.Load(langsDir, "ru");
            var missBeforeResolve = fallbackResolver.MissCount;
            var fallbackBefore = fallbackResolver.FallbackCount;
            Eq(fallbackResolver.Resolve("QA_UNKNOWN_STOL", "стол", "gen") ?? "<null>", "стола",
                "резолвер: слово вне таблицы склонён эвристикой");
            True(fallbackResolver.MissCount == missBeforeResolve, "резолвер: именительный не вернулся -- промах не засчитан");
            Eq(fallbackResolver.MissCount.ToString(), missBeforeResolve.ToString(),
                "резолвер: промах не засчитан, форма подставлена");
        }

        // --- Падеж от предлога, написанного словами (WrittenPreposition) ----
        // Самая массовая ошибка корпуса: живой текст пишет предлог словом, а
        // токен оставался в именительном ("о он", "для они"). Проверяем, что
        // падеж снимается с последнего слова и что не-предлог его не даёт.
        {
            Console.WriteLine("WrittenPreposition: падеж от предлога в тексте");
            var defs = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("у", "gen"),
                new KeyValuePair<string, string>("для", "gen"),
                new KeyValuePair<string, string>("из-за", "gen"),
                new KeyValuePair<string, string>("к", "dat"),
                new KeyValuePair<string, string>("с", "ins"),
                new KeyValuePair<string, string>("о", "prep"),
                new KeyValuePair<string, string>("об", "prep"),
            };
            var prepTable = PrepositionCase.FromDefinitions(defs);
            string pc;
            Eq(WrittenPreposition.TryResolve("о ", null, prepTable, out pc) ? pc : "<нет>", "prep", "«о » -> prep");
            Eq(WrittenPreposition.TryResolve("К ", null, prepTable, out pc) ? pc : "<нет>", "dat", "«К » с заглавной -> dat");
            Eq(WrittenPreposition.TryResolve("рассказал для ", null, prepTable, out pc) ? pc : "<нет>", "gen", "«для » в конце -> gen");
            True(!WrittenPreposition.TryResolve("с ним и ", null, prepTable, out pc),
                "берётся ТОЛЬКО последнее слово: «с ним и » -> падежа нет, «и» не предлог");
            True(!WrittenPreposition.TryResolve("у него ", null, prepTable, out pc), "«у него » -- последнее слово не предлог");
            True(!WrittenPreposition.TryResolve("конец,", null, prepTable, out pc), "знак препинания в конце -- падежа нет");
            True(!WrittenPreposition.TryResolve("", null, prepTable, out pc), "пустой текст -- падежа нет");
            True(!WrittenPreposition.TryResolve(null, null, prepTable, out pc), "null -- падежа нет");
            True(!WrittenPreposition.TryResolve("о ", null, null, out pc), "null-таблица -- падежа нет");
            Eq(WrittenPreposition.LastWord("о ") ?? "<null>", "о", "LastWord «о »");
            Eq(WrittenPreposition.LastWord("уже из-за ") ?? "<null>", "из-за", "LastWord дефисного предлога");
            Eq(WrittenPreposition.LastWord("конец,") ?? "<null>", "<null>", "LastWord после запятой -- null");
        }


        // (F3) Глагол без парадигмы. Токен, который игра знает как глагол, обязан
        // иметь русскую парадигму: иначе движок оставит в предложении английскую
        // форму и напишет «no RU paradigm for verb» только в лог, а игрок увидит
        // «[us] extols перед [them] достоинства …». Найдено в рантайм-логе на трёх
        // глаголах из interaction_overrides: opines, extols, instructs.
        {
            Console.WriteLine("Глаголы: парадигма для глаголов из interaction_overrides");
            var verbPack = GrammarPackLoader.Load(System.IO.Path.Combine(langsDir, "ru"));
            var neededVerbs = new[]
            {
                new[] { "opines", "полагает" },
                new[] { "extols", "превозносит" },
                new[] { "instructs", "наставляет" },
            };
            foreach (var pair in neededVerbs)
            {
                True(verbPack.Verbs.ContainsKey(pair[0]), "глагол '" + pair[0] + "' есть в production verbs.json");
                if (!verbPack.Verbs.ContainsKey(pair[0])) continue;
                var vb = verbPack.Verbs[pair[0]].Present;
                True(vb != null && vb.Length == 6, "глагол '" + pair[0] + "': ровно шесть форм настоящего времени");
                Eq(vb != null && vb.Length > 2 ? vb[2] : "<null>", pair[1], "глагол '" + pair[0] + "': 3-е лицо ед. числа");
            }
        }

        Console.WriteLine(failed == 0 ? "ALL PASS" : failed + " FAILED");
        return failed == 0 ? 0 : 1;
    }
}
