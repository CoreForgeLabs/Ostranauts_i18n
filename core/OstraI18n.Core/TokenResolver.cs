using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace OstraI18n.Core
{
    /// Одна запись таблицы named_forms.json -- 6 падежных форм + грамм.
    /// признаки. Форма конкретного strName, а не значение по умолчанию: см.
    /// Task 6.2, langs/ru/named_forms.json.
    public class NamedFormEntry
    {
        public Dictionary<string, string> Forms = new Dictionary<string, string>(StringComparer.Ordinal);
        public string Gender;
        public bool Animate;
        public bool Plural;
    }

    /// Форма именованной сущности по категории (падежу): таблица -> правила
    /// -> фолбэк (план Р2, Task 6.3). Три слоя в порядке приоритета:
    ///   A. named_forms.json -- точное совпадение по strName (стабильный ID
    ///      записи, не переведённый текст).
    ///   B. MorphRules -- суффиксное правило, применённое к тексту, который
    ///      РЕАЛЬНО доступен для склонения в фолбэк-сценарии (см. Resolve).
    ///   C. Именительный падеж без изменений + инкремент MissCount.
    /// Core-only, без зависимости от BepInEx -- вызывающий код (Task 6.4)
    /// подключает это в Patches.cs, здесь только изолированная логика.
    public class TokenResolver
    {
        private readonly Dictionary<string, NamedFormEntry> _table;
        private readonly MorphRules _rules;

        /// Число обращений, дошедших до слоя C (ни таблица, ни правило не
        /// дали формы). Инструмент QA/Task 6.4 -- инспектировать, не сбрасывать
        /// автоматически (счётчик копится за время жизни резолвера).
        public int MissCount { get; private set; }

        /// Слово склонено эвристикой NounFallback, а не таблицей и не правилами.
        /// Отдельный счётчик, потому что такие формы в тексте есть, но точности
        /// таблицы у них нет: частые слова по нему уводятся в named_forms.json.
        public int FallbackCount { get; private set; }

        public TokenResolver(Dictionary<string, NamedFormEntry> namedForms, MorphRules rules)
        {
            _table = namedForms ?? new Dictionary<string, NamedFormEntry>(StringComparer.Ordinal);
            _rules = rules ?? MorphRules.Empty;
            // Не в инициализаторе поля: DefaultNameParticles -- статическое поле,
            // и порядок инициализации статики/экземпляра отдавать на откуп CLR
            // нельзя (как раз здесь это дало бы null-дефолт).
            _nameParticles = NormalizeParticles(null);
        }

        /// Частицы и титулы (pack.json -> "nameParticles"): «Миссис Лове»,
        /// «Спенсер фон Лове», «Смит Мл.». Слово из списка не склоняется
        /// никогда -- иначе движок даёт «Миссиса Лове» и «Спенсера фона Лове».
        /// Хранится нормализованным: нижний регистр, без точки на конце, чтобы
        /// «Мл.» и «мл» были одним словом.
        private HashSet<string> _nameParticles;

        /// Пословный индекс таблицы named_forms.json: слово -> запись. Нужен в двух
        /// местах. (1) Полное имя «Ванесса Васкуез» записи по целому strName не имеет,
        /// но ПЕРВОЕ слово -- имя человека с признаком animate; это доказательство,
        /// что фразу надо склонять пословно, даже когда живые состояния CondOwner
        /// одушевлённость не подтвердили (тогда имя молча оставалось в именительном:
        /// «перед Ванесса Васкуез»). (2) Пословное склонение берёт из таблицы готовые
        /// падежи вместо суффиксного правила: «Мариа» -> «Марии», а не «Мариы».
        private Dictionary<string, NamedFormEntry> _wordIndex;

        /// Встроенный дефолт частиц/титулов. Ключ pack.json -> "nameParticles"
        /// перекрывает его целиком; если ключа нет (так сейчас и есть), деплой
        /// работает как прежде -- тот же принцип, что у прочих необязательных
        /// ключей пака.
        public static readonly string[] DefaultNameParticles =
        {
            "миссис", "мисс", "мистер", "фон", "ван", "дер", "сэр", "доктор", "мл",
        };

        /// <summary>Частицы из загруженного пака; null/пусто -- встроенный дефолт.</summary>
        public void SetNameParticles(IEnumerable<string> particles)
        {
            _nameParticles = NormalizeParticles(particles);
        }

        /// Сколько частиц реально действует -- диагностика загрузки пака.
        public int NameParticleCount { get { return _nameParticles.Count; } }

        private static HashSet<string> NormalizeParticles(IEnumerable<string> particles)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (var p in particles ?? DefaultNameParticles)
            {
                if (string.IsNullOrEmpty(p)) continue;
                var key = p.Trim().TrimEnd('.').ToLowerInvariant();
                if (key.Length > 0) set.Add(key);
            }
            // Пустой массив в паке (опечатка в данных) тоже повод взять дефолт:
            // иначе «Миссис Лове» снова станет «Миссиса Лове».
            if (set.Count == 0)
                foreach (var p in DefaultNameParticles) set.Add(p);
            return set;
        }

        /// Удобный загрузчик по конвенции этого проекта (langs/<code>/...),
        /// см. PackLoader.Load. Отсутствующие файлы не бросают исключение --
        /// пустая таблица/пустой набор правил, резолвер просто всегда уходит
        /// в фолбэк C и это видно по MissCount.
        public static TokenResolver Load(string langsDir, string languageCode)
        {
            var dir = Path.Combine(langsDir, languageCode);
            var table = LoadNamedForms(Path.Combine(dir, "named_forms.json"));
            var rules = MorphRules.Load(Path.Combine(dir, "morph_rules.json"));
            return new TokenResolver(table, rules);
        }

        /// Ленивый пословный индекс: только записи с признаками имени (gender задан --
        /// у категорий вида Crew01 его нет) и только кириллические односложные ключи.
        /// Ленивый, потому что нужен не каждому вызову, а строится из всей таблицы.
        private Dictionary<string, NamedFormEntry> WordIndex()
        {
            if (_wordIndex != null) return _wordIndex;
            var idx = new Dictionary<string, NamedFormEntry>(StringComparer.Ordinal);
            foreach (var kv in _table)
            {
                var e = kv.Value;
                if (e == null || string.IsNullOrEmpty(e.Gender)) continue;
                if (kv.Key.IndexOf(' ') >= 0) continue;
                if (!IsCyrillic(kv.Key)) continue;
                if (!idx.ContainsKey(kv.Key)) idx[kv.Key] = e;
            }
            _wordIndex = idx;
            return idx;
        }

        private static Dictionary<string, NamedFormEntry> LoadNamedForms(string path)
        {
            var result = new Dictionary<string, NamedFormEntry>(StringComparer.Ordinal);
            if (!File.Exists(path)) return result;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                if (doc.RootElement.ValueKind != JsonValueKind.Object) return result;

                foreach (var prop in doc.RootElement.EnumerateObject())
                {
                    var entry = new NamedFormEntry();
                    if (prop.Value.TryGetProperty("forms", out var forms) && forms.ValueKind == JsonValueKind.Object)
                        foreach (var f in forms.EnumerateObject())
                            if (f.Value.ValueKind == JsonValueKind.String)
                                entry.Forms[f.Name] = f.Value.GetString();

                    if (prop.Value.TryGetProperty("gender", out var g) && g.ValueKind == JsonValueKind.String)
                        entry.Gender = g.GetString();
                    if (prop.Value.TryGetProperty("animate", out var a)
                        && (a.ValueKind == JsonValueKind.True || a.ValueKind == JsonValueKind.False))
                        entry.Animate = a.GetBoolean();
                    if (prop.Value.TryGetProperty("plural", out var p)
                        && (p.ValueKind == JsonValueKind.True || p.ValueKind == JsonValueKind.False))
                        entry.Plural = p.GetBoolean();

                    result[prop.Name] = entry;
                }
            }
            catch (Exception)
            {
                // Малформед named_forms.json -- частично собранная (или пустая)
                // таблица лучше падения загрузки целиком, тот же принцип, что
                // и в PackLoader.MergeFile.
            }
            return result;
        }

        /// <param name="strName">Стабильный игровой ID записи (напр. поле
        /// strName condowners) -- ключ таблицы A. Может быть null (сущность
        /// вне condowners, у вызывающего может не быть строкового ID).</param>
        /// <param name="shortName">Текст на целевом языке, который РЕАЛЬНО
        /// нужно склонять в фолбэк-сценарии B/C -- то, что вызывающий (Task
        /// 6.4) уже получил как CondOwner.ShortName. strName сам по себе
        /// обычно не русский текст, поэтому применить к нему суффиксное
        /// правило бессмысленно -- нужен реальный текст на выходе.</param>
        /// <param name="caseCode">"nom"/"gen"/"dat"/"acc"/"ins"/"prep".</param>
        public string Resolve(string strName, string shortName, string caseCode)
        {
            return Resolve(strName, shortName, caseCode, false, null);
        }

        /// <param name="animate">Сущность одушевлённая (человек/существо). Влияет
        /// на винительный падеж мужского рода: acc берется как gen (D-09).</param>
        /// <param name="entityGender">"m"/"f"/null -- пол сущности из её состояний.
        /// Женское имя на согласную не склоняется (D-09).</param>
        /// <param name="properName">Текст -- имя собственное (человек, корабль,
        /// станция). Включает правила morph_rules.json с "proper": true:
        /// фамилии на -е/-и/-о/-у/-э/-ю не склоняются (Спенсер Лове).</param>
        public string Resolve(string strName, string shortName, string caseCode, bool animate, string entityGender, bool properName = false)
        {
            NamedFormEntry entry = null;
            if (strName != null) _table.TryGetValue(strName, out entry);

            // Слой A: точное совпадение по стабильному ID в таблице.
            if (entry != null && entry.Forms.TryGetValue(caseCode ?? "nom", out var tableForm))
                return tableForm;

            var text = shortName ?? strName;
            if (string.IsNullOrEmpty(text)) return text ?? string.Empty;

            // nom всегда равен исходному тексту -- ни правило, ни фолбэк не нужны,
            // и уж тем более не должны увеличивать счётчик промахов.
            if (caseCode == null || caseCode == "nom") return text;

            // Подсказки вызывающего главнее (живые состояния CondOwner), но если
            // их нет -- берём признаки из таблицы named_forms.json.
            if (entry != null)
            {
                animate = animate || entry.Animate;
                if (entityGender == null) entityGender = entry.Gender;
            }

            // Полное имя человека: первое слово есть в таблице с признаком animate.
            // См. WordIndex() -- это единственный доступный признак, когда CondOwner
            // одушевлённость не отдал.
            if (!properName && text.IndexOf(' ') >= 0)
            {
                int firstSpace = text.IndexOf(' ');
                if (WordIndex().TryGetValue(text.Substring(0, firstSpace), out var nameEntry))
                {
                    properName = true;
                    animate = true;
                    // Пол имени-слова главнее подсказки вызывающего: «Мариа» в таблице
                    // женская, и фамилия должна склоняться по женскому роду, даже если
                    // CondOwner в этот момент отдал «IsMale» (или не отдал ничего).
                    if (!string.IsNullOrEmpty(nameEntry.Gender)) entityGender = nameEntry.Gender;
                }
            }

            // Многословное название. Пословное склонение адъективного
            // названия даёт мусор («Космическия стража», «Стальная шкуры»),
            // поэтому сначала пробуем согласование по шаблону:
            // «прилагательное + существительное» (P1) и «существительное +
            // уточнение в родительном» (P2). Если шаблон не опознан, остаётся
            // прежнее поведение: название ЦЕЛИКОМ в именительном -- осознанный
            // отказ, а не промах движка (MissCount не растёт).
            if (text.IndexOf(' ') >= 0)
            {
                if (PhraseAgreement.TryAgree(text, caseCode, animate, entityGender, _rules, IsNameParticle, out var agreed))
                {
                    // Форма собрана продуктивными окончаниями (NounFallback),
                    // поэтому учитывается тем же счётчиком эвристики.
                    FallbackCount++;
                    return agreed;
                }

                if (IsAdjectivePhrase(text)) return text;

                // Имя собственное из нескольких слов («Спенсер Лове»): игра
                // отдаёт имя одной строкой, поэтому склоняем пословно -- иначе
                // суффиксное правило сработало бы по последнему слову и
                // вернуло «Спенсер Ловю».
                if (properName) return DeclinePhrase(text, caseCode, animate, entityGender);

                // Частица/титул («Спенсер фон Лове», «Смит Мл.») в названии без
                // признака имени собственного: правило по последнему слову
                // дало бы «Спенсера фона Ловя». Оставляем как есть.
                if (HasNameParticle(text)) return text;

                // Ни один шаблон не опознан. Суффиксное правило смотрит только
                // на последнее слово и на фразе даёт мусор («У вас кровь на
                // вам» -> «У вас кровь на вама», «Разум монолита» -> «Разума
                // монолиты»), поэтому текст остаётся как есть. Это отказ, а не
                // промах: MissCount не растёт.
                return text;
            }

            var outcome = TryDeclineWord(text, caseCode, animate, entityGender, properName, out var declined);
            if (outcome == WordOutcome.Form) return declined;
            // Отказ (частица, сокращение с точкой, прилагательное) -- слово
            // остаётся как есть и промахом не считается.
            if (outcome == WordOutcome.Refused) return text;

            // Слой C: именительный без изменений + учёт промаха.
            MissCount++;
            return text;
        }

        /// Что слой B+B2 сделал со словом. Form -- форма получена; Refused --
        /// осознанный отказ (частица/титул, сокращение с точкой, прилагательное
        /// без правил согласования), слово остаётся в исходном виде; Miss --
        /// ни таблица, ни правило, ни фолбэк формы не дали (это и есть промах
        /// движка, который считает MissCount).
        private enum WordOutcome { Form, Refused, Miss }

        /// Слой B+B2 для одного слова: суффиксное правило пака, затем продуктивное
        /// окончание. Возвращает Form, если хоть один слой формы дал.
        private WordOutcome TryDeclineWord(string word, string caseCode, bool animate, string entityGender,
            bool properName, out string result)
        {
            result = word;

            // Частицы и титулы не склоняются никогда (дефект C): иначе
            // «Миссис Лове» -> «Миссиса Лове», «Смит Мл.» -> «Смита Мла.».
            // Сокращение с точкой на конце («Мл.», «Др.») -- тот же случай.
            if (IsNameParticle(word) || IsAbbreviation(word)) return WordOutcome.Refused;

            // Прилагательным в слое B делать нечего: правил для них там нет, и
            // правило по последнему окончанию даёт «Космическия». Слой B2
            // (NounFallback) продуктивные окончания прилагательных знает,
            // поэтому одиночное слово отдаём ему; если и он отказался (-ые во
            // множественном числе, -ие), имя остаётся как есть -- без промаха.
            if (IsAdjectiveWord(word))
            {
                if (NounFallback.TryDecline(word, caseCode, animate, entityGender, out var adjectiveForm))
                {
                    FallbackCount++;
                    result = adjectiveForm;
                    return WordOutcome.Form;
                }
                return WordOutcome.Refused;
            }

            if (_rules.TryDecline(word, caseCode, animate, entityGender, properName, out result)) return WordOutcome.Form;
            if (NounFallback.TryDecline(word, caseCode, animate, entityGender, out var guessed))
            {
                FallbackCount++;
                result = guessed;
                return WordOutcome.Form;
            }
            result = word;
            return WordOutcome.Miss;
        }

        /// Пословное склонение имени собственного: латиница, цифры, односимвольные
        /// слова и хвостовая пунктуация остаются как есть, кириллические слова
        /// склоняются по отдельности. Несклоняемые фамилии (Лове, Гюго, Шоу) правило
        /// пака возвращает без изменений, а имя перед ними склоняется: «к Спенсеру Лове».
        private string DeclinePhrase(string text, string caseCode, bool animate, string entityGender)
        {
            var words = text.Split(' ');
            for (int w = 0; w < words.Length; w++)
            {
                string word = words[w];
                string tail = "";
                int cut = word.Length;
                while (cut > 0 && ".!?,:;»\"')".IndexOf(word[cut - 1]) >= 0) cut--;
                if (cut > 0 && cut < word.Length)
                {
                    tail = word.Substring(cut);
                    word = word.Substring(0, cut);
                }
                if (word.Length < 2 || !IsCyrillic(word)) continue;
                // Сокращение с точкой («Мл.», «Др.») -- часть имени (суффикс
                // приклеивается к фамилии, DataHandler.cs:2119-2121), а не
                // слово, которому можно сменить падеж. Проверяем ДО отсечения
                // хвостовой пунктуации: там точка смысловая, а не конец фразы.
                if (IsAbbreviation(words[w])) continue;
                // Готовая форма из таблицы точнее правила: «Мариа» -> «Марии»,
                // «Ангелика» -> «Ангеликой» (правило дало бы «Мариы»/«Ангеликей»).
                if (WordIndex().TryGetValue(word, out var wordEntry)
                    && wordEntry.Forms.TryGetValue(caseCode ?? "nom", out var tableWord))
                {
                    words[w] = tableWord + tail;
                    continue;
                }
                if (TryDeclineWord(word, caseCode, animate, entityGender, true, out var form) == WordOutcome.Form)
                    words[w] = form + tail;
            }
            return string.Join(" ", words);
        }

        /// Падеж для склеенной фразы: место, где игра сама подставила имя
        /// внутри тега (<gen>Спенсер Лове</gen>). Критерий имени собственного
        /// тот же, что вход в пословное склонение в Resolve, -- в строке есть
        /// пробел. Раньше этот путь звал 5-арг Resolve (properName=false), и
        /// фамилия на -е склонялась: «Спенсера Ловя» вместо «Спенсера Лове».
        public string ResolvePhrase(string strName, string shortName, string caseCode)
        {
            if (string.IsNullOrEmpty(strName) || strName.IndexOf(' ') < 0)
                return Resolve(strName, shortName, caseCode, false, null, false);

            if (IsAdjectivePhrase(strName)) return strName;

            // Признаки берём из таблицы тем же правилом, что в Resolve: точная запись
            // по целому strName, иначе пословный индекс. Иначе склонение шло с
            // animate=false и пол=null, и женское имя получало мужские формы фамилии
            // («Ванессой Васкуезом»).
            NamedFormEntry entry = null;
            if (strName != null) _table.TryGetValue(strName, out entry);
            bool animate = entry != null && entry.Animate;
            string gender = entry != null ? entry.Gender : null;
            if (entry == null)
            {
                int firstSpace = strName.IndexOf(' ');
                if (WordIndex().TryGetValue(strName.Substring(0, firstSpace), out var we))
                {
                    animate = we.Animate;
                    gender = we.Gender;
                }
            }
            return DeclinePhrase(strName, caseCode, animate, gender);
        }

        /// Частица/титул: слово не склоняется никогда (миссис, фон, Мл.).
        /// Сравнение без учёта регистра и без точки на конце.
        public bool IsNameParticle(string word)
        {
            if (string.IsNullOrEmpty(word)) return false;
            var key = word.TrimEnd('.').Trim().ToLowerInvariant();
            return key.Length > 0 && _nameParticles.Contains(key);
        }

        /// Сокращение: короткое слово с точкой на конце («Мл.», «Др.»).
        /// Длинное слово с точкой («Огнетушитель.») -- обычное склоняемое
        /// слово, точка там знак конца фразы, а не часть написания.
        private static bool IsAbbreviation(string word)
        {
            if (string.IsNullOrEmpty(word) || word[word.Length - 1] != '.') return false;
            return word.Length <= 4;
        }

        /// Есть ли в многословном названии частица/титул: тогда падеж не
        /// выводится по последнему слову («Спенсер фон Лове» -> «Спенсера
        /// фона Ловя»), и название остаётся в именительном.
        private bool HasNameParticle(string text)
        {
            var words = text.Split(' ');
            for (int i = 0; i < words.Length; i++)
            {
                var word = words[i].Trim('.', ',', '!', '?', ':', ';', '»', '"', '\'', ')', '(');
                if (IsNameParticle(word) || IsAbbreviation(words[i])) return true;
            }
            return false;
        }

        // Окончания прилагательных и причастий. Список явный: эвристика
        // «похоже на прилагательное» ошибается в обе стороны, а цена ошибки --
        // либо мусор в тексте («Космическия стража»), либо замороженное в
        // именительном имя. «-ие» сюда намеренно НЕ входит: это прежде всего
        // существительные среднего рода (здание, решение, утешение), которые
        // слой B склоняет верно, а прилагательные во множественном числе в
        // названиях приходят с «-ые».
        private static readonly string[] AdjectiveEndings =
        {
            // именительный/винительный: синий, космический, золотой, лунная,
            // небесная, бесконечное, звёздные
            "ый", "ий", "ой", "ая", "яя", "ое", "ее", "ые",
            // косвенные падежи: глубокого космоса, новому курсу, безоружным,
            // синих, красную, синюю, в новом, о синем, синей
            "ого", "его", "ому", "ему", "ым", "им", "ых", "их", "ыми", "ими",
            "ую", "юю", "ом", "ем", "ей",
        };

        /// Адъективное слово: прилагательное/причастие в любой падежной форме.
        public static bool IsAdjectiveWord(string word)
        {
            if (string.IsNullOrEmpty(word)) return false;
            for (int i = 0; i < AdjectiveEndings.Length; i++)
            {
                var ending = AdjectiveEndings[i];
                // Основа короче трёх букв -- это не прилагательное, а короткое
                // существительное с похожим хвостом (дом, гром, дым).
                if (word.Length - ending.Length < 3) continue;
                if (!word.EndsWith(ending, StringComparison.Ordinal)) continue;
                // «-рий» -- существительные (санаторий, топиарий, сценарий), а
                // не прилагательные: их слой B склоняет верно («санатория»).
                if (ending == "ий" && word[word.Length - 3] == 'р') continue;
                return true;
            }
            return false;
        }

        /// Есть ли в многословном названии адъективное слово. Тогда название
        /// целиком не склоняется: согласовать прилагательное с существительным
        /// движок не умеет, а пословное склонение даёт «Космическия стража»,
        /// «Луннаи логики», «Стальная шкуры».
        public static bool IsAdjectivePhrase(string text)
        {
            if (string.IsNullOrEmpty(text) || text.IndexOf(' ') < 0) return false;
            var words = text.Split(' ');
            for (int i = 0; i < words.Length; i++)
            {
                var word = words[i].Trim('.', ',', '!', '?', ':', ';', '»', '"', '\'', ')', '(');
                if (IsAdjectiveWord(word)) return true;
            }
            return false;
        }

        private static bool IsCyrillic(string word)
        {
            for (int i = 0; i < word.Length; i++)
            {
                char ch = word[i];
                if ((ch >= 'А' && ch <= 'я') || ch == 'ё' || ch == 'Ё' || ch == '-') continue;
                return false;
            }
            return true;
        }
    }
}
