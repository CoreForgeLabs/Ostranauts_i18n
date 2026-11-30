using System;
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;

namespace OstraI18n
{
    /// <summary>
    /// Manages per-language modular fonts from langs/{lang}/fonts/ folder.
    /// Automatically converts TTF/OTF fonts to dynamic SDFAA TextMeshPro Font Assets
    /// and maintains them across language switches.
    /// </summary>
    public static class FontManager
    {
        private static readonly Dictionary<string, TMP_FontAsset> _loadedPackFonts = new Dictionary<string, TMP_FontAsset>(StringComparer.OrdinalIgnoreCase);
        public static TMP_FontAsset ActiveFontAsset { get; private set; }

        // Жирный инстанс того же семейства: им подменяются тексты, чей игровой шрифт
        // полужирный, чтобы подмена не превращала заголовок в тонкую строку.
        public static TMP_FontAsset BoldFontAsset { get; private set; }
        private static bool _initialized;

        /// <summary>
        /// Initializes the font system when TextMeshPro settings are ready.
        /// </summary>
        public static void Init()
        {
            if (_initialized) return;
            _initialized = true;

            try
            {
                if (LangPack.Active && !string.IsNullOrEmpty(LangPack.Code))
                {
                    var packDir = Path.Combine(Plugin.DataDir.Value, "langs", LangPack.Code);
                    LoadFontsForLanguage(LangPack.Code, packDir);
                }

                // Патч покрытия: тексты, чей игровой шрифт не содержит части кириллицы,
                // переводим на шрифт пака ЦЕЛИКОМ, чтобы слово не собиралось из двух гарнитур.
                FontCoverage.Init(new HarmonyLib.Harmony(Plugin.GUID + ".fontcoverage"));

                // Текст, который игра вписывает в интерфейс кодом (цели, подсказки),
                // переводится на входе в TMP по таблице pack.json -> "uiText".
                UiStrings.Init(new HarmonyLib.Harmony(Plugin.GUID + ".uitext"));
                UiStrings.InitPrefabText(new HarmonyLib.Harmony(Plugin.GUID + ".prefabtext"));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[i18n] FontManager.Init error: " + ex);
            }
        }

        /// <summary>
        /// Loads or switches the active font for the specified language pack directory.
        /// </summary>
        public static void LoadFontsForLanguage(string langCode, string packDir)
        {
            if (string.IsNullOrEmpty(langCode)) return;
            if (string.IsNullOrEmpty(packDir) || !Directory.Exists(packDir))
                packDir = Path.Combine(Plugin.DataDir.Value, "langs", langCode);

            try
            {
                var fontsDir = Path.Combine(packDir, "fonts");
                TMP_FontAsset fontAsset = null;

                if (_loadedPackFonts.TryGetValue(langCode, out var cached) && cached != null)
                {
                    fontAsset = cached;
                    _loadedPackFonts.TryGetValue(langCode + "#bold", out var cachedBold);
                    BoldFontAsset = cachedBold;
                }
                else if (Directory.Exists(fontsDir))
                {
                    var fontFiles = Directory.GetFiles(fontsDir, "*.*", SearchOption.TopDirectoryOnly);
                    string regularFile = null, boldFile = null;

                    // Выбор файла ДЕТЕРМИНИРОВАН: Regular - основа, Bold - парный для жирных
                    // контекстов. Переменные (*Variable*) отбрасываем: TMP инстанцирует их в
                    // дефолтной оси, а у Jura дефолт - Light (300), из-за чего кириллица
                    // выходила тоньше латиницы того же шрифта. Раньше здесь был "первый файл,
                    // в имени которого есть jura или bold", то есть выбор зависел от порядка
                    // перечисления файлов в папке.
                    foreach (var f in fontFiles)
                    {
                        var ext = Path.GetExtension(f).ToLowerInvariant();
                        if (ext != ".ttf" && ext != ".otf") continue;

                        var name = Path.GetFileNameWithoutExtension(f).ToLowerInvariant();
                        if (name.Contains("variable")) continue;
                        if (name.Contains("bold") || name.Contains("black") || name.Contains("heavy"))
                        {
                            if (boldFile == null) boldFile = f;
                            continue;
                        }
                        if (name.Contains("regular") || name.Contains("condensed") || name == "notosans")
                        {
                            if (regularFile == null) regularFile = f;
                            continue;
                        }
                        if (regularFile == null) regularFile = f;
                    }

                    if (regularFile != null)
                    {
                        fontAsset = CreateFontAssetFromFile(regularFile, langCode);
                        if (fontAsset != null)
                        {
                            _loadedPackFonts[langCode] = fontAsset;
                            Plugin.Log.LogInfo($"[i18n] Loaded modular font for [{langCode}]: {Path.GetFileName(regularFile)}");
                        }
                    }
                    if (boldFile != null)
                    {
                        var boldAsset = CreateFontAssetFromFile(boldFile, langCode + "#bold");
                        if (boldAsset != null)
                        {
                            BoldFontAsset = boldAsset;
                            _loadedPackFonts[langCode + "#bold"] = boldAsset;
                            Plugin.Log.LogInfo($"[i18n] Loaded modular BOLD font for [{langCode}]: {Path.GetFileName(boldFile)}");
                        }
                    }
                }

                // Fallback to built-in NotoSansGC if language pack has no custom font
                if (fontAsset == null)
                {
                    foreach (var fa in Resources.FindObjectsOfTypeAll<TMP_FontAsset>())
                    {
                        if (fa != null && fa.name == "NotoSansGC-Regular SDF")
                        {
                            fontAsset = fa;
                            break;
                        }
                    }
                }

                if (fontAsset != null)
                {
                    ActiveFontAsset = fontAsset;
                    ApplyFallbackToTMP(fontAsset);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"[i18n] LoadFontsForLanguage [{langCode}] error: " + ex);
            }
        }

        private static TMP_FontAsset CreateFontAssetFromFile(string fontFilePath, string langCode)
        {
            try
            {
                var unityFont = new Font(fontFilePath);
                if (unityFont != null)
                {
                    var fontAsset = TMP_FontAsset.CreateFontAsset(
                        unityFont,
                        90,
                        9,
                        GlyphRenderMode.SDFAA,
                        2048,
                        2048,
                        AtlasPopulationMode.Dynamic,
                        true
                    );
                    if (fontAsset != null)
                    {
                        fontAsset.name = $"OstraI18n_{langCode}_{Path.GetFileNameWithoutExtension(fontFilePath)}";
                        PreloadGlyphs(fontAsset);
                        return fontAsset;
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"[i18n] CreateFontAssetFromFile failed for {fontFilePath}: " + ex.Message);
            }

            return null;
        }

        // Прогрев атласа. Динамический атлас TMP добирает глиф по требованию, и если символа
        // нет в самом TTF (или глиф не влезает в атлас), подстановка молча уходит в
        // fallback-цепочку: буква выпадает из гарнитуры и выглядит чужой (так было с «З»).
        // Поэтому сразу загружаем весь рабочий набор и пишем в лог, чего не хватило.
        private const string PreloadChars = "АБВГДЕЁЖЗИЙКЛМНОПРСТУФХЦЧШЩЪЫЬЭЮЯабвгдеёжзийклмнопрстуфхцчшщъыьэюя«»—–…№°ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789 .,:;!?()[]{}/\\|-_+=*&%$#@^~'\"<>";

        private static void PreloadGlyphs(TMP_FontAsset fa)
        {
            if (fa == null) return;
            try
            {
                string missing;
                bool ok = fa.TryAddCharacters(PreloadChars, out missing);
                if (ok) Plugin.Log.LogInfo("[i18n] атлас " + fa.name + ": набор символов загружен целиком");
                else Plugin.Log.LogWarning("[i18n] атлас " + fa.name + ": шрифт не содержит \"" + (missing ?? "") + "\"");
                Plugin.Log.LogInfo("[i18n] атлас " + fa.name + ": 'З'=" + Has(fa, 'З') + ", 'з'=" + Has(fa, 'з')
                    + ", 'Ё'=" + Has(fa, 'Ё') + ", 'ё'=" + Has(fa, 'ё') + ", символов в таблице " + (fa.characterLookupTable != null ? fa.characterLookupTable.Count : 0));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[i18n] прогрев атласа " + fa.name + " не удался: " + ex.Message);
            }
        }

        private static bool Has(TMP_FontAsset fa, char ch)
        {
            try { return fa.HasCharacter(ch, false, false); } catch { return false; }
        }

        private static void ApplyFallbackToTMP(TMP_FontAsset cyr)
        {
            if (cyr == null) return;

            try
            {
                var list = TMP_Settings.fallbackFontAssets;
                if (list != null)
                {
                    list.Remove(cyr);
                    list.Insert(0, cyr); // Insert as first fallback priority
                }

                // Also inject into all currently loaded game font assets' fallback tables
                foreach (var fa in Resources.FindObjectsOfTypeAll<TMP_FontAsset>())
                {
                    if (fa == null || fa == cyr) continue;
                    if (fa.fallbackFontAssetTable != null)
                    {
                        if (!fa.fallbackFontAssetTable.Contains(cyr))
                        {
                            fa.fallbackFontAssetTable.Insert(0, cyr);
                        }
                    }
                }

                Plugin.Log.LogInfo($"[i18n] Active font fallback set to: {cyr.name}");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[i18n] ApplyFallbackToTMP warning: " + ex.Message);
            }
        }

        /// <summary>
        /// Ensures the specified text component uses the active modular font.
        /// </summary>
        public static void EnsureFont(TMP_Text text)
        {
            if (text == null) return;
            if (ActiveFontAsset != null && text.font != ActiveFontAsset)
            {
                text.font = ActiveFontAsset;
            }
        }
    }
}
