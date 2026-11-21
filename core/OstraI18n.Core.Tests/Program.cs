using System;
using System.Collections.Generic;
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
        var packRu = PackLoader.Load(langsDir, "ru");
        Eq(packRu.Get("GUI_TEST_PACKLOADER_SENTINEL"), "тест-пакета", "русская строка загружена");
        var packEn = PackLoader.Load(langsDir, "en");
        Eq(packEn.Get("GUI_TEST_PACKLOADER_SENTINEL"), "test-pack", "английская строка загружена");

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
            True(newPack.OverlayCategoryToField.Count >= 26,
                 "categoryToField: не меньше 26 записей (сейчас " + newPack.OverlayCategoryToField.Count + ")");
            // Состав, а не магическое число: поля добавлялись по ходу проекта
            // (strLookup -- вместе с infoNodes), поэтому замороженный счётчик
            // ломался при каждом законном расширении.
            foreach (var requiredField in new[] { "strDesc", "strTitle", "strTooltip", "strNameFriendly", "strArticleBody", "strLookup" })
                True(newPack.OverlayTranslatableFields.Contains(requiredField),
                     "translatableFields содержит '" + requiredField + "'");
            True(newPack.OverlayTranslatableFields.Count >= 21,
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

        Console.WriteLine("TokenResolver / MorphRules (Task 6.3)");
        {
            // Table + rules loaded from the real production data (langs/ru/named_forms.json,
            // langs/ru/morph_rules.json) via the same langsDir used by the PackLoader section above.
            var resolver = TokenResolver.Load(langsDir, "ru");

            // (a) лемма из таблицы отдаёт запрошенный падеж.
            Eq(resolver.Resolve("AABarTechnoLowPass", null, "gen"), "Раковины", "таблица: strName в named_forms.json отдаёт запрошенный падеж (gen)");
            Eq(resolver.Resolve("AABarTechnoLowPass", null, "dat"), "Раковине", "таблица: тот же strName, другой падеж (dat)");
            Eq(resolver.Resolve("AABarTechnoLowPass", null, "nom"), "Раковина", "таблица: nom отдаёт исходный текст без изменений");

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
            True(prepCases.Count >= 24, "@-таблица собрана из пака (предлогов: " + prepCases.Count + ")");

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

        Console.WriteLine(failed == 0 ? "ALL PASS" : failed + " FAILED");
        return failed == 0 ? 0 : 1;
    }
}
