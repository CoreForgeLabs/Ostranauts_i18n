using System;
using System.Collections.Generic;

namespace OstraI18n.Core
{
    /// Предложные формы личных местоимений 3-го лица («н-»): у НЕГО, к НЕМУ,
    /// с НИМ, о НЁМ, в НЕГО.
    ///
    /// Зачем отдельная таблица. В русском приставка «н-» появляется ТОЛЬКО
    /// после предлога. Базовые категории пака (gen/dat/acc/ins/prep) хранят
    /// формы без «н-», потому что те же формы нужны и без предлога:
    /// «его нет», «сказать ему», «вижу его». Поэтому одной таблицей не
    /// обойтись, и пак объявляет парные категории с суффиксом
    /// PrepositionalSuffix ("genPrep", "datPrep", "accPrep", "insPrep",
    /// "prepPrep") -- те же 6 слотов по лицам, но с «н-» у 3-го лица.
    ///
    /// Кого это касается. Слоты 0 (я) и 1 (вы) «н-» не имеют вообще
    /// («у меня», «у вас»), поэтому предложная таблица для них совпадает с
    /// базовой. Формы с «н-» реально нужны слотам 3-го лица: 2 (он),
    /// 3 (она), 4 (они), 5 (оно). Именно эти слоты и отдаёт игра для
    /// алиасов "them"/"3rd" (игрок "us" -- это слот 1, Second).
    ///
    /// Когда берётся предложная таблица. Только по ЯВНОМУ признаку: движок
    /// сохраняет маркер "@" в категории токена (PrepositionCase.IsMarked),
    /// то есть падеж пришёл из предлога, а не написан руками. Угадывать по
    /// коду падежа нельзя: [3rd-gen] без предлога обязан остаться «его», а
    /// [3rd@у] -- «него».
    ///
    /// Класс языково-нейтрален по конструкции (как PrepositionCase): ни
    /// одного русского слова здесь нет, всё приходит данными из пака.
    /// Core-only, без BepInEx -- поэтому решение проверяется тестами без игры.
    public static class PronounForms
    {
        /// Суффикс имени категории с предложными формами: "gen" -> "genPrep".
        /// Единственное место, где этот договор зашит; имена категорий в
        /// pack.json и код ниже обязаны совпадать.
        public const string PrepositionalSuffix = "Prep";

        /// Первый слот 3-го лица (массив местоимений индексируется как
        /// [я, вы, он, она, они, оно] = [First, Second, ThirdMasculine,
        /// ThirdFeminine, ThirdNeuter, ThirdNeuterNonHuman]).
        public const int ThirdPersonSlot = 2;

        /// Падежи, у которых есть предложные формы. Зеркало pack.json ->
        /// "cases" без "nom": именительный после предлога не встречается
        /// (в/на/за/под намеренно не входят в prepCases, их пишут явно
        /// через [them-acc]/[them-prep]). Прочие категории пака (subj/pos/
        /// obj/reflexive/contractIs/ends/...) к падежам не относятся и
        /// предложных форм не получают никогда.
        public static readonly HashSet<string> PrepositionalCases =
            new HashSet<string>(StringComparer.Ordinal) { "gen", "dat", "acc", "ins", "prep" };

        /// Имя категории с предложными формами для кода падежа.
        /// null/пусто -> null (а не "Prep"), чтобы вызывающий не искал
        /// мусорный ключ.
        public static string PrepositionalCategory(string caseCode)
        {
            if (string.IsNullOrEmpty(caseCode)) return null;
            return caseCode + PrepositionalSuffix;
        }

        /// Нужна ли этому падежу/лицу предложная таблица. Слот 0/1 («я»/
        /// «вы») -- нет: у них «н-» не бывает, базовая форма уже верна.
        public static bool TakesPrepositionalForm(string caseCode, int slot)
        {
            return !string.IsNullOrEmpty(caseCode)
                && slot >= ThirdPersonSlot
                && PrepositionalCases.Contains(caseCode);
        }

        /// Форма местоимения для категории падежа и слота лица.
        ///
        /// fromPreposition=true означает «падеж пришёл из @-предлога» --
        /// только тогда для 3-го лица берётся предложная таблица
        /// ("genPrep"). Всё остальное (обычный [3rd-gen], слоты 0/1,
        /// категории-роли вроде "subj") идёт прежним путём.
        ///
        /// prepositionalMissed=true -- таблица была нужна, но пака с ней
        /// нет (старый пак). Это НЕ исключение: возвращается прежняя форма,
        /// а вызывающий обязан один раз предупредить в лог (WarnOnce).
        public static bool TryResolve(
            Dictionary<string, string[]> categories,
            string caseCode,
            int slot,
            bool fromPreposition,
            out string form,
            out bool prepositionalMissed)
        {
            form = null;
            prepositionalMissed = false;
            if (categories == null || string.IsNullOrEmpty(caseCode)) return false;
            if (slot < 0) slot = 0;

            if (fromPreposition && TakesPrepositionalForm(caseCode, slot))
            {
                if (TryForm(categories, PrepositionalCategory(caseCode), slot, out form)) return true;
                // Старый пак без предложных таблиц: фолбэк на базовую форму.
                prepositionalMissed = true;
            }

            return TryForm(categories, caseCode, slot, out form);
        }

        private static bool TryForm(Dictionary<string, string[]> categories, string category, int slot, out string form)
        {
            form = null;
            if (category == null) return false;
            string[] forms;
            if (!categories.TryGetValue(category, out forms)) return false;
            if (forms == null || forms.Length == 0) return false;
            form = forms[Math.Min(slot, forms.Length - 1)] ?? string.Empty;
            return true;
        }
    }
}
