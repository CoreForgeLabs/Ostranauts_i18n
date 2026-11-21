using System;
using System.Collections.Generic;

namespace OstraI18n.Core
{
    /// Задача A: «сахар автопадежа по предлогу». Переводчик пишет в переводе
    /// "[us@у]" / "[them@с]" / "[3rd@для]" -- предлог как в живом русском
    /// тексте, а падеж движок берёт сам из таблицы pack.json -> "prepCases"
    /// (gen: у/от/для/..., dat: к/по/..., ins: с/над/..., prep: о/об/при).
    ///
    /// Класс языково-нейтрален по конструкции, как и остальное в Core: сами
    /// пары «предлог -> код падежа» приходят ДАННЫМИ из пака, здесь зашит
    /// только синтаксис маркера "@" и правила разбора строки токена.
    ///
    /// Разбор вынесен из Patches.cs (Unity/BepInEx) именно для того, чтобы
    /// его можно было прогнать тестами без игры: TokenResolver/MorphRules
    /// по той же причине живут здесь.
    ///
    /// Синтаксис:
    ///   "[us@у]"       -> alias=us,  preposition=у,       caseOrNull=gen
    ///   "[them@с]"     -> alias=them,preposition=с,       caseOrNull=ins
    ///   "[3rd@из-за]"  -> alias=3rd, preposition=из-за,   caseOrNull=gen
    ///                    (дефис ВНУТРИ предлога разбор не ломает: всё, что
    ///                     стоит после первого "@", -- один предлог)
    ///   "[us-obj]"     -> alias=us,  caseOrNull=obj, preposition=null
    ///                    (старый синтаксис разбирается как раньше)
    ///   "[us]"         -> alias=us,  caseOrNull=null, preposition=null
    ///   "[us@вжух]"    -> alias=us,  preposition=вжух, caseOrNull=null
    ///                    (предлога нет в таблице -- падеж не определён;
    ///                     это НЕ исключение и НЕ повод терять токен)
    ///   "[us-custom-characterGenderCond|его|ее|их]" -> false: составной
    ///                    ванильный токен, @-разбора не касается, падать
    ///                    на нём нельзя -- им занимается ванильный парсер.
    public sealed class PrepositionCase
    {
        /// Маркер сахара в токене: "[us@у]" -> "us" + Marker + "у".
        public const char Marker = '@';

        /// Явный признак «падеж пришёл из @-предлога», а не написан руками.
        ///
        /// Движок сохраняет маркер "@" прямо в категории токена
        /// (Patches.PrepareTokenPrepositionPrefix: "[3rd@у]" -> category
        /// "@у"), и этот признак переживает путь до подстановки. По нему
        /// 3-е лицо берёт предложные формы («у него»), а обычный
        /// "[3rd-gen]" остаётся «его». Угадывать по коду падежа нельзя:
        /// один и тот же "gen" приходит и от "@у", и от рукописного падежа.
        public static bool IsMarked(string category)
        {
            return !string.IsNullOrEmpty(category) && category[0] == Marker;
        }

        private static readonly Dictionary<string, string> SharedEmpty =
            new Dictionary<string, string>(StringComparer.Ordinal);

        private readonly Dictionary<string, string> _caseByPreposition;

        // Двоякие предлоги (в/на/за/под): один предлог -- два падежа, выбор
        // зависит от контекста строки. Пусто (старый пак) -> прежнее
        // поведение: такой предлог не резолвится, падеж пишут руками.
        private readonly Dictionary<string, PrepositionDualCase> _dualByPreposition;

        /// Пустая таблица: TryResolve всегда false, TryParse @-токен всё
        /// равно разбирает (alias/preposition), но caseOrNull=null. Нужна
        /// для старой раскладки (grammar.json без prepCases) и как
        /// безопасное значение по умолчанию.
        public static readonly PrepositionCase Empty = new PrepositionCase(null);

        private PrepositionCase(Dictionary<string, string> map)
        {
            _caseByPreposition = map ?? SharedEmpty;
            _dualByPreposition = new Dictionary<string, PrepositionDualCase>(StringComparer.Ordinal);
        }

        private PrepositionCase(Dictionary<string, string> map, Dictionary<string, PrepositionDualCase> dual)
        {
            _caseByPreposition = map ?? SharedEmpty;
            _dualByPreposition = dual ?? new Dictionary<string, PrepositionDualCase>(StringComparer.Ordinal);
        }

        public int Count
        {
            get { return _caseByPreposition.Count; }
        }

        /// Сколько двояких предлогов знает пак (в/на/за/под). Отдельно от
        /// Count: у них нет одной формы, поэтому в prepCases их не считают.
        public int DualCount
        {
            get { return _dualByPreposition.Count; }
        }

        /// Собирает таблицу из пар «предлог -> код падежа» (pack.json ->
        /// "prepCases"). Ключи на "_" -- комментарии данных, форм не дают.
        /// Пустые/нестроковые значения пропускаются: частично собранная
        /// таблица лучше падения загрузки (тот же принцип, что в
        /// PackLoader.MergeFile и GrammarPackLoader).
        public static PrepositionCase FromDefinitions(IEnumerable<KeyValuePair<string, string>> definitions)
        {
            if (definitions == null) return Empty;
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var kv in definitions)
            {
                if (kv.Key == null) continue;
                var preposition = kv.Key.Trim().ToLowerInvariant();
                if (preposition.Length == 0 || preposition[0] == '_') continue;
                if (string.IsNullOrEmpty(kv.Value)) continue;
                map[preposition] = kv.Value.Trim();
            }
            return new PrepositionCase(map);
        }

        /// Таблица из уже загруженного пака (GrammarPackLoader.Load ->
        /// GrammarPackResult.PrepCases). null/старая раскладка -> Empty.
        public static PrepositionCase FromPack(GrammarPackResult pack)
        {
            if (pack == null) return Empty;
            var single = FromDefinitions(pack.PrepCases);
            if (pack.DualPrepCases.Count == 0) return single;
            return new PrepositionCase(single._caseByPreposition, pack.DualPrepCases);
        }

        /// Предлог -> код падежа ("у" -> "gen"). Регистр не важен: в паках
        /// предлоги пишут строчными, но токен "[us@У]" тоже должен работать.
        /// Резолв с контекстом строки: сначала обычная таблица (у неё один
        /// падеж и контекст не нужен), потом двоякие предлоги. direction=null
        /// означает «контекста нет» -- тогда берётся default из пака (у
        /// «в»/«на» это место: в описаниях предметов оно встречается чаще).
        public bool TryResolve(string preposition, bool? direction, out string caseCode)
        {
            if (TryResolve(preposition, out caseCode)) return true;
            caseCode = null;
            if (preposition == null || _dualByPreposition.Count == 0) return false;
            var key = preposition.Trim().ToLowerInvariant();
            if (key.Length == 0) return false;
            PrepositionDualCase dual;
            if (!_dualByPreposition.TryGetValue(key, out dual) || dual == null) return false;
            var picked = dual.Pick(direction);
            if (string.IsNullOrEmpty(picked)) return false;
            caseCode = picked;
            return true;
        }

        /// Есть ли предлог в таблице двояких (для диагностики/тестов).
        public bool IsDual(string preposition)
        {
            if (preposition == null) return false;
            return _dualByPreposition.ContainsKey(preposition.Trim().ToLowerInvariant());
        }

        public bool TryResolve(string preposition, out string caseCode)
        {
            caseCode = null;
            if (preposition == null) return false;
            var key = preposition.Trim().ToLowerInvariant();
            if (key.Length == 0) return false;
            string found;
            if (!_caseByPreposition.TryGetValue(key, out found)) return false;
            if (string.IsNullOrEmpty(found)) return false;
            caseCode = found;
            return true;
        }

        /// Разбор строки токена (без скобок) на алиас, падеж и предлог.
        ///
        /// Возвращает true, если строка вообще разобрана как токен
        /// "алиас", "алиас-категория" или "алиас@предлог". Для @-формы с
        /// предлогом, которого нет в таблице, тоже true, но caseOrNull=null
        /// -- вызывающий обязан это ЗАЛОГИРОВАТЬ (WarnOnce), а не терять
        /// молча. false означает «это не наш токен»: составные ванильные
        /// конструкции вида "us-custom-...|..." остаются ванильному парсеру.
        public bool TryParse(string token, out string alias, out string caseOrNull, out string preposition)
        {
            alias = null;
            caseOrNull = null;
            preposition = null;

            if (string.IsNullOrEmpty(token)) return false;

            int at = token.IndexOf(Marker);
            if (at >= 0) return TryParsePrepositionForm(token, at, out alias, out caseOrNull, out preposition);

            // Старый синтаксис: "алиас" или "алиас-категория". Дефис --
            // разделитель токена у самой игры (DataHandler.PrepareToken
            // делает text.Split('-')), поэтому "them-gen"/"us-obj"
            // раскладываются ровно на две части.
            var parts = token.Split('-');
            if (parts.Length == 1)
            {
                var only = parts[0].Trim();
                if (only.Length == 0) return false;
                alias = only;
                return true;
            }
            if (parts.Length != 2) return false;   // "us-custom-..." -- не наш разбор

            var aliasPart = parts[0].Trim();
            var categoryPart = parts[1].Trim();
            if (aliasPart.Length == 0 || categoryPart.Length == 0) return false;
            // "|" -- разделитель аргументов ванильного [x-custom-a|b|c].
            if (categoryPart.IndexOf('|') >= 0) return false;
            alias = aliasPart;
            caseOrNull = categoryPart;
            return true;
        }

        private bool TryParsePrepositionForm(string token, int at, out string alias, out string caseOrNull, out string preposition)
        {
            alias = null;
            caseOrNull = null;
            preposition = null;

            var head = token.Substring(0, at).Trim();
            var prep = token.Substring(at + 1).Trim();
            if (head.Length == 0 || prep.Length == 0) return false;
            // "[us-custom@...]": всё, что до "@", уже составной токен, а не
            // алиас -- не перехватываем, ванильный парсер разберёт сам.
            if (head.IndexOf('-') >= 0) return false;
            if (prep.IndexOf(Marker) >= 0) return false;
            if (!IsPrepositionText(prep)) return false;

            alias = head;
            preposition = prep;
            string resolved;
            // Падеж без контекста: у обычных предлогов он один, у двояких
            // (в/на/за/под) берётся default из пака -- иначе разбор "@"
            // объявлял бы такой предлог неизвестным.
            caseOrNull = TryResolve(prep, null, out resolved) ? resolved : null;
            return true;
        }

        // Предлог -- это буквы (в т.ч. кириллица), дефис ("из-за"),
        // апостроф и пробел ("из за"). Всё остальное ("|", "_", цифры в
        // custom-аргументах) означает, что @ попал в составной ванильный
        // токен, и трогать его не нужно.
        private static bool IsPrepositionText(string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if (char.IsLetter(c)) continue;
                if (c == '-' || c == '\'' || c == ' ') continue;
                return false;
            }
            return true;
        }
    }
}
