using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace OstraI18n
{
    /// <summary>
    /// Плашка Boosty и панель языков живут на канвасе главного меню и потому
    /// оказывались поверх экранов, которые игра рисует в том же канвасе:
    /// OPTIONS (настройки), мануал, кредиты, предупреждение. На это и жаловались.
    ///
    /// Гейт повторяет ровно то условие, по которому сама игра считает главное
    /// меню перекрытым (MainMenu.MouseHandler: cgWarning / cgManual / cgOptions
    /// и т.д. -- alpha &gt; 0), и прячет наши объекты, пока такой экран открыт.
    /// Никаких жёстко прописанных имён объектов игры: только поля MainMenu,
    /// которые уже используются в AttachToMainMenu.
    /// </summary>
    internal sealed class MenuPanelGate : MonoBehaviour
    {
        // Панели-модалки MainMenu, при открытии которых nuestra графика лишняя.
        private static readonly string[] ModalFields =
        {
            "cgOptions", "cgManual", "cgCredits", "cgWarning", "cgInfo"
        };

        // Наши объекты на канвасе главного меню.
        private static readonly string[] OwnObjects =
        {
            "OstraLanguageAstronaut", "OstraAuthorCredits"
        };

        private readonly List<CanvasGroup> _panels = new List<CanvasGroup>();
        private Transform _canvas;
        private GameObject[] _own;
        private bool _shown = true;

        public static void Attach(MainMenu mm, Transform canvas)
        {
            if (mm == null || canvas == null) return;
            if (canvas.GetComponent<MenuPanelGate>() != null) return;
            var gate = canvas.gameObject.AddComponent<MenuPanelGate>();
            gate.Init(mm, canvas);
        }

        private void Init(MainMenu mm, Transform canvas)
        {
            _canvas = canvas;
            foreach (string name in ModalFields)
            {
                try
                {
                    var field = AccessTools.Field(typeof(MainMenu), name);
                    var group = field != null ? field.GetValue(mm) as CanvasGroup : null;
                    if (group != null) _panels.Add(group);
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning("[i18n] MenuPanelGate: " + name + " -> " + ex.Message);
                }
            }
            Plugin.Log.LogInfo("[i18n] MenuPanelGate: панелей меню под контролем " + _panels.Count);
        }

        private void ResolveOwn()
        {
            if (_canvas == null) return;
            var found = new List<GameObject>(OwnObjects.Length);
            foreach (string name in OwnObjects)
            {
                var t = _canvas.Find(name);
                if (t != null) found.Add(t.gameObject);
            }
            _own = found.ToArray();
        }

        private void Update()
        {
            bool blocked = false;
            for (int i = 0; i < _panels.Count; i++)
            {
                var group = _panels[i];
                if (group == null) continue;
                // Экран открыт, когда игра запустила его фейд-ин поверх меню.
                if (group.alpha > 0.01f && group.gameObject.activeInHierarchy)
                {
                    blocked = true;
                    break;
                }
            }

            bool show = !blocked;
            if (show == _shown) return;
            _shown = show;

            // Объекты появляются не одновременно с гейтом, поэтому состав
            // пересобираем, когда что-то ещё не найдено.
            if (_own == null || _own.Length < OwnObjects.Length)
                ResolveOwn();

            for (int i = 0; i < _own.Length; i++)
            {
                var go = _own[i];
                if (go != null && go.activeSelf != show) go.SetActive(show);
            }
        }
    }
}
