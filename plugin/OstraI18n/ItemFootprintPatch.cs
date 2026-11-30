using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace OstraI18n
{
    // Мир мерится футпринтом предмета, а не пикселями картинки.
    //
    // Item.SetData (decompiled/Item.cs:474-475) выводит масштаб визуала из размера
    // текстуры: vScale = round(tex / 16), то есть 16 пикселей на тайл. Картинка
    // 320x64 на предмете 5x1 тайлов рисуется на 20x4 тайла -- отсюда вывески
    // киосков вчетверо больше ванильных. Патч возвращает масштаб к
    // nWidthInTiles/nHeightInTiles, если текстура пришла из нашего пака и она
    // плотнее 16 пикселей на тайл: размер остаётся ванильным, а перевод -- резким.
    internal static class ItemFootprintPatch
    {
        private static readonly HashSet<string> _logged = new HashSet<string>();

        public static void Postfix(Item __instance)
        {
            try
            {
                if (!LangPack.Active || __instance == null) return;
                Renderer rend = __instance.rend;
                Material mat = rend != null ? rend.sharedMaterial : null;
                if (mat == null) return;
                Texture2D tex = mat.GetTexture("_MainTex") as Texture2D;
                if (tex == null || !ImagePatcher.IsPackTexture(tex)) return;

                int cols = __instance.nWidthInTiles;
                int rows = __instance.nHeightInTiles;
                if (cols <= 0 || rows <= 0) return;

                int byPixelsX = Mathf.Max(Mathf.RoundToInt(tex.width / 16f), 1);
                int byPixelsY = Mathf.Max(Mathf.RoundToInt(tex.height / 16f), 1);
                if (byPixelsX <= cols && byPixelsY <= rows)
                {
                    return; // закон 16 px/тайл соблюдён -- не вмешиваемся
                }

                Traverse tr = Traverse.Create(__instance);
                Vector3 vScale = tr.Field("vScale").GetValue<Vector3>();
                vScale.x = cols;
                vScale.y = rows;
                tr.Field("vScale").SetValue(vScale);
                __instance.transform.localScale = new Vector3(vScale.x, vScale.y, 1f);

                // Шейдеру показываем ванильные пиксели (16 на тайл): урон, нормали
                // и прочая разметка считаются как у обычного предмета этого размера.
                if (mat.HasProperty("_Aspect"))
                {
                    mat.SetVector("_Aspect", new Vector4(cols, rows, cols * 16f, rows * 16f));
                }

                string itemName = tr.Field("strName").GetValue<string>() ?? __instance.name;
                Bounds bounds = rend.bounds;
                string key = itemName + "/" + tex.width + "x" + tex.height;
                if (_logged.Add(key))
                {
                    Plugin.Log.LogInfo("[i18n] масштаб по футпринту: " + itemName
                        + " " + cols + "x" + rows + " тайлов, текстура " + tex.width + "x" + tex.height
                        + " (по пикселям движок взял бы " + byPixelsX + "x" + byPixelsY + ")"
                        + ", в мире " + bounds.size.x.ToString("0.0") + "x" + bounds.size.y.ToString("0.0"));
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[i18n] footprint-патч: " + ex.Message);
            }
        }
    }
}
