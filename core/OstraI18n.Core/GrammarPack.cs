using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace OstraI18n.Core
{
    /// Одна словоформа/парадигма глагола: present/past по лицам + флаги для
    /// связки "быть" (в настоящем времени по-русски опускается).
    public class VerbForms
    {
        // Task 5.6 (C2 fix round 3): language-neutral placeholder, not a
        // hardcoded Russian default -- same reasoning as LangPack.YouWord in
        // the plugin project (see plugin/OstraI18n/LangPack.cs). This text is
        // appended directly into game-facing translated output
        // (Patches.cs:69, GrammarUtils.interactionOutput.Append(vf.NoLongerBefore))
        // whenever a verb's pack data doesn't declare an explicit "noLonger"
        // override in verbs.json -- today NO verb in langs/ru/verbs.json does,
        // so this default is what actually ships. Kept as a public const so
        // the plugin-side loader (LangPack.cs) can detect "still the
        // placeholder" and log a loud, aggregate warning instead of silently
        // shipping a Russian string that LOOKS like it came from the pack.
        public const string DefaultNoLongerBefore = "no longer ";

        public string Kind = "verb";          // "verb" | "copula"
        public bool OmitPresent;              // copula: dropped in present tense (Russian)
        public string[] Present;              // [1s, 2s, 3m, 3f, 3pl, 3n]
        public string[] Past;                 // [m, f, n, pl]
        // Повелительное наклонение: [к одному, к нескольким] -- «возьми /
        // возьмите». Раньше на ключ была одна пара форм, и императив
        // приходилось писать готовым текстом (пункт §5 «Чего движок НЕ умеет»).
        // null значит «в паке не объявлено»: тогда движок берёт форму из
        // Present и пишет одно предупреждение на ключ.
        public string[] Imp;

        // Видовая пара: ключ глагола другого вида в этом же verbs.json («takes»
        // -> «takesPf»). Токен с пометкой @pf/@ipf идёт по этой ссылке, поэтому
        // переводчику больше не нужно выбирать вид руками в тексте.
        public string AspectKey;

        // Вид этого ключа: "impf" (по умолчанию) или "pf". Нужен, чтобы
        // [us-goes@pf] и [us-goes@ipf] не путали, в какую сторону идти:
        // ссылка "aspect" есть у обеих сторон пары.
        public string AspectKind = "impf";

        public string NoLongerBefore = DefaultNoLongerBefore;

        // Падеж дополнения, которого требует ЭТОТ глагол по-русски: null --
        // обычный винительный (Core.WrittenVerb.DefaultCase), "dat" -- дательный
        // («жалуется вам», «помогает ему»), "ins" -- творительный («управляет
        // кораблём»). Задаётся в verbs.json полем "case" и попадает в
        // VerbGovernments ниже, где ключ -- уже готовая форма слова.
        public string GovCase;
    }

    /// Результат загрузки одного языкового пакета (грамматика+глаголы+строки),
    /// независимо от того, какая раскладка на диске его дала.
    public class GrammarPackResult
    {
        public string YouWord;
        public readonly Dictionary<string, string[]> Pronouns = new Dictionary<string, string[]>(StringComparer.Ordinal);
        public readonly Dictionary<string, VerbForms> Verbs = new Dictionary<string, VerbForms>(StringComparer.Ordinal);
        // Форма глагола (в нижнем регистре) -> падеж его дополнения. Строится на
        // загрузке пака, чтобы разбор готовой строки не перебирал глаголы.
        public readonly Dictionary<string, string> VerbGovernments = new Dictionary<string, string>(StringComparer.Ordinal);
        // Инфинитивы шаблонов -> падеж дополнения (pack.json
        // "verbInfinitiveCases"). В verbs.json только спрягаемые формы, а
        // дополнение в шаблонах часто стоит после инфинитива («собираетесь
        // установить [them]»). По умолчанию винительный, исключения
        // («помочь» -- дательный, «пользоваться» -- творительный) данными пака.
        // Шаблоны, которые движок пишет в код, а не в JSON ("[us] is done." в
        // Installables.Create). Оверлей контента их не видит, поэтому падеж
        // перевода задаётся картой "codeTemplates": ключ -- английский литерал.
        public readonly Dictionary<string, string> CodeTemplates = new Dictionary<string, string>(StringComparer.Ordinal);
        public readonly Dictionary<string, string> InfinitiveCases = new Dictionary<string, string>(StringComparer.Ordinal);
        public readonly Dictionary<string, string> Strings = new Dictionary<string, string>(StringComparer.Ordinal);
        // true, если каталог не содержал pack.json и пришлось читать старую раскладку
        // (grammar.json + verbs.json + strings.json).
        public bool UsedLegacyLayout;

        // Task 5.4: декларативные карты контент-оверлея (ContentOverlay.cs), читаемые
        // из pack.json -> "overlay" -> {categoryToField, translatableFields}.
        // Заполняются только если раскладка новая (pack.json) И секция "overlay"
        // присутствует и оба подполя непусты — иначе OverlayValid остаётся false и
        // вызывающий код (ContentOverlay) обязан использовать встроенный дефолт.
        public readonly Dictionary<string, string> OverlayCategoryToField = new Dictionary<string, string>(StringComparer.Ordinal);
        public readonly List<string> OverlayTranslatableFields = new List<string>();
        public bool OverlayValid;

        // pack.json -> "logTemplates": шаблоны склеенных строк лога. Ключ --
        // английский фрагмент, который игра пишет кодом (" is low on power."),
        // значение -- русский шаблон с {0} (текст перед фрагментом) и {1}
        // (текст после него). Внутри шаблона работают токены падежей
        // (<gen>{0}</gen>), поэтому имя получает нужную форму.
        public readonly Dictionary<string, string> LogTemplates = new Dictionary<string, string>(StringComparer.Ordinal);

        // pack.json -> "uiText": точный английский текст, который игра вписывает
        // в интерфейс ПРЯМО В КОДЕ (заголовки целей, подсказки туториала,
        // строки будильников). Ключа в таблице строк у него нет, поэтому
        // GetString такой текст не находит -- подменять его можно только
        // по точному совпадению на входе в надпись.
        public readonly Dictionary<string, string> UiText = new Dictionary<string, string>(StringComparer.Ordinal);

        // pack.json -> "uiTemplates": текст, где игра подставляет ОБОЗНАЧЕНИЕ КЛАВИШИ
        // или другую часть, известную только в рантайме: "Press the \"{G}\" key to reduce
        // VREL...". {G} в ключе -- одна захватываемая группа, {0},{1}... в значении --
        // подстановка по порядку. Так переводится и склейка, а не только целая строка.
        public readonly Dictionary<string, string> UiTemplates = new Dictionary<string, string>(StringComparer.Ordinal);

        // Краткие прилагательные с беглой гласной/вставочным "ь" (pack.json ->
        // "adjStems"): маскулинная форма -> основа, к которой приклеивается родовое
        // окончание. "радиоактивен" + [us-endsadj] -> "радиоактивна" (без основы
        // вышло бы "радиоактивена"), "доволен" -> "довольна" (вставочный "ь").
        // Правило строго по этому словарю, а НЕ по окончанию "-ен": краткие
        // причастия ("ухожен" -> "ухожена") терять "ен" не должны.
        // Пустой словарь (ключа в паке нет) -> прежнее поведение.
        public readonly Dictionary<string, string> AdjStems = new Dictionary<string, string>(StringComparer.Ordinal);

        // Задача A: pack.json -> "prepCases" -- предлог -> код падежа
        // ("у" -> "gen", "с" -> "ins", "о" -> "prep"). Включает сахар
        // автопадежа "[us@у]": переводчик пишет предлог, падеж подставляет
        // движок (core PrepositionCase + Patches.PrepareToken...).
        // Двоякие предлоги (в/на/за/под: направление ИЛИ место) в таблицу
        // намеренно НЕ входят -- для них падеж пишут явно ([them-acc]/
        // [them-prep]), иначе движок угадывал бы и ошибался.
        // Пустой словарь (ключа в паке нет, старая раскладка) -> @-токены
        // дают null-падеж и логируются один раз, а не падают.
        public readonly Dictionary<string, string> PrepCases = new Dictionary<string, string>(StringComparer.Ordinal);

        // Задача «грамматика без ограничений»: pack.json -> "prepVariants" --
        // фонетические варианты предлогов («о» -> «об»/«обо», «с» -> «со»).
        // Выбор зависит от начала следующего слова, поэтому данные описывают
        // правила префиксами, а алгоритм живёт в Core.PrepositionVariant.
        public readonly Dictionary<string, PrepositionVariant> PrepVariants =
            new Dictionary<string, PrepositionVariant>(StringComparer.Ordinal);

        // pack.json -> "dualPrepCases" -- двоякие предлоги: место против
        // направления («в корабле» / «в корабль», «под столом» / «под стол»).
        // Раньше такие предлоги не входили в prepCases вовсе и падеж писали
        // руками; теперь падежи лежат здесь, а сторону выбирает контекст
        // (глагол движения в этой же строке) или DirectionDefault.
        public readonly Dictionary<string, PrepositionDualCase> DualPrepCases =
            new Dictionary<string, PrepositionDualCase>(StringComparer.Ordinal);

        // pack.json -> "motionVerbs": ключи verbs.json, означающие движение
        // или направление («идёте», «входите», «летите»). Это единственная
        // подсказка движку, куда указывает двоякий предлог: «вы вошли в
        // корабль» (винительный) против «вы сидите в корабле» (предложный).
        public readonly List<string> MotionVerbs = new List<string>();

        // pack.json -> "animateConds": состояния, при которых сущность
        // одушевлена для винительного падежа («вижу Вен Фана», а не «вижу
        // Вен Фан»). Раньше это был зашитый IsHuman; теперь список данных,
        // потому что животные и роботы-личности тоже одушевлены.
        public readonly List<string> AnimateConds = new List<string>();

        // pack.json -> "nameParticles": частицы, титулы и сокращения, которые в
        // имени не склоняются никогда («Миссис Лове», «Спенсер фон Лове»,
        // «Смит Мл.»). Ключа может не быть -- тогда TokenResolver берёт
        // встроенный дефолт (TokenResolver.DefaultNameParticles), поэтому
        // старый пак продолжает работать как есть.
        public readonly List<string> NameParticles = new List<string>();

        // pack.json -> "numeralNouns": форма слова -> три формы
        // [одно, два-четыре, много]. Ключ -- любая известная форма, чаще
        // всего та, что стоит в шаблоне: "скрипов" -> ["скрип","скрипа",
        // "скрипов"]. Движок сам выбирает форму по числу (Core.NumeralAgreement),
        // поэтому переводчик пишет «[amount] скрипов[amount-num]» и получает
        // «1 скрип», «2 скрипа», «5 скрипов» из одного шаблона.
        public readonly Dictionary<string, string[]> NumeralNouns =
            new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
    }

    /// Читает языковой пакет из каталога `dir`, поддерживая обе раскладки:
    ///   новая:  dir/pack.json (поле "pronounCategories") + dir/verbs.json + dir/strings.json
    ///   старая: dir/grammar.json (поле "pronouns")        + dir/verbs.json + dir/strings.json
    /// Раскладка определяется по наличию pack.json — если его нет, читается
    /// старая (UsedLegacyLayout=true), вызывающий код сам решает, логировать ли
    /// предупреждение об этом.
    public static class GrammarPackLoader
    {
        public static GrammarPackResult Load(string dir)
        {
            var result = new GrammarPackResult();

            var packPath = Path.Combine(dir, "pack.json");
            if (File.Exists(packPath))
            {
                result.UsedLegacyLayout = false;
                using var doc = JsonDocument.Parse(File.ReadAllText(packPath));
                var root = doc.RootElement;
                if (root.TryGetProperty("you", out var you) && you.ValueKind == JsonValueKind.String)
                    result.YouWord = you.GetString();
                if (root.TryGetProperty("pronounCategories", out var cats) && cats.ValueKind == JsonValueKind.Object)
                    foreach (var kv in cats.EnumerateObject())
                        result.Pronouns[kv.Name] = ToStrArray(kv.Value);

                // "adjStems": маскулинная форма -> основа ("радиоактивен" -> "радиоактивн").
                // Ключи на "_" — комментарии данных (как в pronous/_notes), форм не дают.
                if (root.TryGetProperty("adjStems", out var stems) && stems.ValueKind == JsonValueKind.Object)
                {
                    foreach (var kv in stems.EnumerateObject())
                    {
                        if (kv.Name.Length == 0 || kv.Name[0] == '_') continue;
                        if (kv.Value.ValueKind != JsonValueKind.String) continue;
                        var stem = kv.Value.GetString();
                        if (!string.IsNullOrEmpty(stem)) result.AdjStems[kv.Name] = stem;
                    }
                }

                // "logTemplates": см. GrammarPackResult.LogTemplates.
                if (root.TryGetProperty("logTemplates", out var logTpl) && logTpl.ValueKind == JsonValueKind.Object)
                {
                    foreach (var kv in logTpl.EnumerateObject())
                    {
                        if (kv.Name.Length == 0 || kv.Name[0] == '_') continue;
                        if (kv.Value.ValueKind != JsonValueKind.String) continue;
                        var tpl = kv.Value.GetString();
                        if (!string.IsNullOrEmpty(tpl)) result.LogTemplates[kv.Name] = tpl;
                    }
                }

                // "uiTemplates": см. GrammarPackResult.UiTemplates.
                if (root.TryGetProperty("uiTemplates", out var uiTpl) && uiTpl.ValueKind == JsonValueKind.Object)
                {
                    foreach (var kv in uiTpl.EnumerateObject())
                    {
                        if (kv.Name.Length == 0 || kv.Name[0] == '_') continue;
                        if (kv.Value.ValueKind != JsonValueKind.String) continue;
                        var ru = kv.Value.GetString();
                        if (!string.IsNullOrEmpty(ru)) result.UiTemplates[kv.Name] = ru;
                    }
                }

                // "uiText": см. GrammarPackResult.UiText.
                if (root.TryGetProperty("uiText", out var uiText) && uiText.ValueKind == JsonValueKind.Object)
                {
                    foreach (var kv in uiText.EnumerateObject())
                    {
                        if (kv.Name.Length == 0 || kv.Name[0] == '_') continue;
                        if (kv.Value.ValueKind != JsonValueKind.String) continue;
                        var ru = kv.Value.GetString();
                        if (!string.IsNullOrEmpty(ru)) result.UiText[kv.Name] = ru;
                    }
                }

                // "prepCases": предлог -> код падежа ("у" -> "gen"). Ключи на "_" --
                // комментарии данных, форм не дают. Пустое/нестроковое значение
                // пропускается: неполная таблица лучше падения загрузки.
                if (root.TryGetProperty("prepCases", out var prepCases) && prepCases.ValueKind == JsonValueKind.Object)
                {
                    foreach (var kv in prepCases.EnumerateObject())
                    {
                        if (kv.Name.Length == 0 || kv.Name[0] == '_') continue;
                        if (kv.Value.ValueKind != JsonValueKind.String) continue;
                        var caseCode = kv.Value.GetString();
                        if (string.IsNullOrEmpty(caseCode)) continue;
                        result.PrepCases[kv.Name.Trim().ToLowerInvariant()] = caseCode.Trim();
                    }
                }

                // "prepVariants": предлог -> { "default": "о", "rules": [
                //   { "form": "обо", "before": ["мн","вс"] },
                //   { "form": "об",  "before": ["а","е","ё","и","о","у","э","ю","я"] } ] }
                // Порядок правил -- приоритет, поэтому длинные формы идут первыми.
                if (root.TryGetProperty("prepVariants", out var variants) && variants.ValueKind == JsonValueKind.Object)
                {
                    foreach (var kv in variants.EnumerateObject())
                    {
                        if (kv.Name.Length == 0 || kv.Name[0] == '_') continue;
                        if (kv.Value.ValueKind != JsonValueKind.Object) continue;
                        var variant = new PrepositionVariant();
                        if (kv.Value.TryGetProperty("default", out var def) && def.ValueKind == JsonValueKind.String)
                            variant.Default = def.GetString();
                        if (kv.Value.TryGetProperty("rules", out var rules) && rules.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var r in rules.EnumerateArray())
                            {
                                if (r.ValueKind != JsonValueKind.Object) continue;
                                var rule = new VariantRule();
                                if (r.TryGetProperty("form", out var formEl) && formEl.ValueKind == JsonValueKind.String)
                                    rule.Form = formEl.GetString();
                                if (r.TryGetProperty("before", out var beforeEl) && beforeEl.ValueKind == JsonValueKind.Array)
                                    rule.Before = ToStrArray(beforeEl);
                                if (string.IsNullOrEmpty(rule.Form) || rule.Before == null || rule.Before.Length == 0) continue;
                                variant.Rules.Add(rule);
                            }
                        }
                        if (string.IsNullOrEmpty(variant.Default) && variant.Rules.Count == 0) continue;
                        if (string.IsNullOrEmpty(variant.Default))
                            variant.Default = kv.Name;   // «как написано», если правила не сошлись
                        result.PrepVariants[kv.Name.Trim().ToLowerInvariant()] = variant;
                    }
                }

                // "dualPrepCases": предлог -> { "location": "prep", "direction": "acc",
                // "default": "location" }. Двоякие предлоги не должны попадать в
                // prepCases: там одна форма без контекста, и она всегда ошибалась
                // в половине случаев.
                if (root.TryGetProperty("dualPrepCases", out var duals) && duals.ValueKind == JsonValueKind.Object)
                {
                    foreach (var kv in duals.EnumerateObject())
                    {
                        if (kv.Name.Length == 0 || kv.Name[0] == '_') continue;
                        if (kv.Value.ValueKind != JsonValueKind.Object) continue;
                        var dual = new PrepositionDualCase();
                        if (kv.Value.TryGetProperty("location", out var loc) && loc.ValueKind == JsonValueKind.String)
                            dual.Location = loc.GetString();
                        if (kv.Value.TryGetProperty("direction", out var dirEl) && dirEl.ValueKind == JsonValueKind.String)
                            dual.Direction = dirEl.GetString();
                        if (kv.Value.TryGetProperty("default", out var dflt) && dflt.ValueKind == JsonValueKind.String)
                            dual.DirectionDefault = string.Equals(dflt.GetString(), "direction", StringComparison.OrdinalIgnoreCase);
                        if (!dual.IsValid) continue;
                        result.DualPrepCases[kv.Name.Trim().ToLowerInvariant()] = dual;
                    }
                }

                // "motionVerbs" / "animateConds": простые списки ключей/состояний.
                // "numeralNouns": слово -> [одно, два-четыре, много]. Нужны ровно
                // три непустые формы; иначе ключ пропускается (частичная
                // таблица лучше падения загрузки).
                if (root.TryGetProperty("numeralNouns", out var nums) && nums.ValueKind == JsonValueKind.Object)
                {
                    foreach (var kv in nums.EnumerateObject())
                    {
                        if (kv.Name.Length == 0 || kv.Name[0] == '_') continue;
                        if (kv.Value.ValueKind != JsonValueKind.Array) continue;
                        var forms = ToStrArray(kv.Value);
                        if (forms.Length < 3) continue;
                        if (string.IsNullOrEmpty(forms[0]) || string.IsNullOrEmpty(forms[1]) || string.IsNullOrEmpty(forms[2])) continue;
                        result.NumeralNouns[kv.Name.Trim().ToLowerInvariant()] = forms;
                    }
                }

                if (root.TryGetProperty("motionVerbs", out var motion) && motion.ValueKind == JsonValueKind.Array)
                    foreach (var e in motion.EnumerateArray())
                        if (e.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(e.GetString()))
                            result.MotionVerbs.Add(e.GetString());
                if (root.TryGetProperty("animateConds", out var animate) && animate.ValueKind == JsonValueKind.Array)
                    foreach (var e in animate.EnumerateArray())
                        if (e.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(e.GetString()))
                            result.AnimateConds.Add(e.GetString());
                // "nameParticles": список строк, ключи на "_" не применимы
                // (это массив).
                if (root.TryGetProperty("nameParticles", out var nameParticles)
                    && nameParticles.ValueKind == JsonValueKind.Array)
                    foreach (var e in nameParticles.EnumerateArray())
                        if (e.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(e.GetString()))
                            result.NameParticles.Add(e.GetString());

                if (root.TryGetProperty("codeTemplates", out var codeTpl) && codeTpl.ValueKind == JsonValueKind.Object)
                    foreach (var kv in codeTpl.EnumerateObject())
                        if (kv.Value.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(kv.Value.GetString()))
                            result.CodeTemplates[kv.Name] = kv.Value.GetString();

                if (root.TryGetProperty("verbInfinitiveCases", out var infCases)
                    && infCases.ValueKind == JsonValueKind.Object)
                    foreach (var kv in infCases.EnumerateObject())
                        if (kv.Value.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(kv.Value.GetString()))
                            result.InfinitiveCases[kv.Name.ToLowerInvariant()] = kv.Value.GetString();

                if (root.TryGetProperty("overlay", out var overlay) && overlay.ValueKind == JsonValueKind.Object)
                {
                    Dictionary<string, string> c2f = null;
                    List<string> fields = null;
                    if (overlay.TryGetProperty("categoryToField", out var c2fEl) && c2fEl.ValueKind == JsonValueKind.Object)
                    {
                        c2f = new Dictionary<string, string>(StringComparer.Ordinal);
                        foreach (var kv in c2fEl.EnumerateObject())
                            if (kv.Value.ValueKind == JsonValueKind.String) c2f[kv.Name] = kv.Value.GetString();
                    }
                    if (overlay.TryGetProperty("translatableFields", out var tfEl) && tfEl.ValueKind == JsonValueKind.Array)
                    {
                        fields = new List<string>();
                        foreach (var e in tfEl.EnumerateArray())
                            if (e.ValueKind == JsonValueKind.String) fields.Add(e.GetString());
                    }
                    // Malformed/empty overlay section -> treated as absent; OverlayValid
                    // stays false and the caller falls back to its built-in default.
                    if (c2f != null && c2f.Count > 0 && fields != null && fields.Count > 0)
                    {
                        foreach (var kv in c2f) result.OverlayCategoryToField[kv.Key] = kv.Value;
                        result.OverlayTranslatableFields.AddRange(fields);
                        result.OverlayValid = true;
                    }
                }
            }
            else
            {
                result.UsedLegacyLayout = true;
                var gramPath = Path.Combine(dir, "grammar.json");
                if (File.Exists(gramPath))
                {
                    try
                    {
                        using var doc = JsonDocument.Parse(File.ReadAllText(gramPath));
                        var root = doc.RootElement;
                        if (root.TryGetProperty("you", out var you) && you.ValueKind == JsonValueKind.String)
                            result.YouWord = you.GetString();
                        if (root.TryGetProperty("pronouns", out var prons) && prons.ValueKind == JsonValueKind.Object)
                            foreach (var kv in prons.EnumerateObject())
                                result.Pronouns[kv.Name] = ToStrArray(kv.Value);
                    }
                    catch { }
                }
            }

            var verbPath = Path.Combine(dir, "verbs.json");
            if (File.Exists(verbPath))
            {
                try
                {
                    using (var doc = JsonDocument.Parse(File.ReadAllText(verbPath)))
                    {
                        foreach (var kv in doc.RootElement.EnumerateObject())
                        {
                            var vname = kv.Name;
                            if (vname.StartsWith("_")) continue;
                            var jv = kv.Value;
                            if (jv.ValueKind != JsonValueKind.Object) continue;
                            var vf = new VerbForms();
                            if (jv.TryGetProperty("kind", out var kind) && kind.ValueKind == JsonValueKind.String) vf.Kind = kind.GetString();
                            if (jv.TryGetProperty("omitPresent", out var op) && (op.ValueKind == JsonValueKind.True || op.ValueKind == JsonValueKind.False)) vf.OmitPresent = op.GetBoolean();
                            if (jv.TryGetProperty("noLonger", out var nl) && nl.ValueKind == JsonValueKind.String) vf.NoLongerBefore = nl.GetString();
                            if (jv.TryGetProperty("present", out var pres)) vf.Present = ToStrArray(pres);
                            if (jv.TryGetProperty("past", out var past)) vf.Past = ToStrArray(past);
                            if (jv.TryGetProperty("imp", out var imp)) vf.Imp = ToStrArray(imp);
                            if (jv.TryGetProperty("aspect", out var asp) && asp.ValueKind == JsonValueKind.String) vf.AspectKey = asp.GetString();
                            if (jv.TryGetProperty("aspectKind", out var ak) && ak.ValueKind == JsonValueKind.String) vf.AspectKind = ak.GetString();
                            if (jv.TryGetProperty("case", out var gc) && gc.ValueKind == JsonValueKind.String) vf.GovCase = gc.GetString();
                            result.Verbs[vname] = vf;
                            RegisterGovernments(result.VerbGovernments, vf);
                        }
                    }
                }
                catch { }
            }

            var strPath = Path.Combine(dir, "strings.json");
            if (File.Exists(strPath))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(strPath));
                foreach (var kv in doc.RootElement.EnumerateObject())
                    if (kv.Value.ValueKind == JsonValueKind.String) result.Strings[kv.Name] = kv.Value.GetString();
            }

            return result;
        }

        /// Регистрация форм глагола в таблице управления: дополнение к глаголу
        /// по умолчанию винительное, поле "case" в verbs.json переопределяет
        /// падеж. Явный падеж сильнее умолчания: если одна и та же форма
        /// встретилась у двух глаголов, побеждает тот, где падеж указан.
        private static void RegisterGovernments(Dictionary<string, string> map, VerbForms vf)
        {
            if (map == null || vf == null) return;
            var arrays = new[] { vf.Present, vf.Past, vf.Imp };
            for (int a = 0; a < arrays.Length; a++)
            {
                var arr = arrays[a];
                if (arr == null) continue;
                for (int i = 0; i < arr.Length; i++)
                {
                    var form = arr[i];
                    if (string.IsNullOrEmpty(form)) continue;
                    var key = form.Trim().ToLowerInvariant();
                    if (key.Length == 0) continue;
                    if (map.TryGetValue(key, out var prev) && prev != WrittenVerb.DefaultCase && vf.GovCase == null) continue;
                    map[key] = vf.GovCase ?? WrittenVerb.DefaultCase;
                }
            }
        }

        private static string[] ToStrArray(JsonElement arr)
        {
            if (arr.ValueKind != JsonValueKind.Array) return Array.Empty<string>();
            var r = new string[arr.GetArrayLength()];
            int i = 0;
            foreach (var e in arr.EnumerateArray()) r[i++] = e.GetString();
            return r;
        }
    }
}
