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
        public string NoLongerBefore = DefaultNoLongerBefore;
    }

    /// Результат загрузки одного языкового пакета (грамматика+глаголы+строки),
    /// независимо от того, какая раскладка на диске его дала.
    public class GrammarPackResult
    {
        public string YouWord;
        public readonly Dictionary<string, string[]> Pronouns = new Dictionary<string, string[]>(StringComparer.Ordinal);
        public readonly Dictionary<string, VerbForms> Verbs = new Dictionary<string, VerbForms>(StringComparer.Ordinal);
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
                            result.Verbs[vname] = vf;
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
