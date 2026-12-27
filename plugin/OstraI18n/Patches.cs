using System;
using System.Linq;
using System.Collections.Generic;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OstraI18n
{
    // Harmony patches into the grammar engine. Every prefix returns bool:
    // true = run vanilla method, false = vanilla skipped (we produced output).
    // Any exception -> log + return true, so a bug in our code can never break the game loop.
    internal static class Patches
    {
        private static readonly HashSet<string> _warned = new HashSet<string>();
        private static void WarnOnce(string key, string msg)
        {
            if (_warned.Add(key)) Plugin.Log.LogWarning(msg);
        }

        // Task 6.4: grammatical CASE codes (mirrors pack.json's "cases" array) --
        // NOT person-role pronoun categories like "subj"/"pos"/"obj"/"reflexive"/
        // "contractIs" etc. A token category in this set means "decline the actual
        // noun text for this case" (TokenResolver.Resolve against named_forms.json/
        // morph_rules.json); a category NOT in this set means "this is a pronoun
        // role, not a case" and the existing role-lookup logic below (LangPack.
        // Pronouns / GrammarUtils.partsOfSpeechStr, indexed by person) applies
        // unchanged. "nom" is deliberately excluded: no data file emits a literal
        // "[x-nom]" token (nominative is the unmarked/default token form, e.g.
        // plain "[them]"), so there is nothing that would ever need to look it up
        // here -- and the first-mention branch's existing ShortName-append
        // behavior is already correct nominative Russian. Only "gen" has live pack
        // data behind it as of this task (Task 6.4 scope); dat/acc/ins/prep are
        // listed for when future tasks add pronoun-category/named-forms data for
        // them, but with no such data yet TokenResolver.Resolve would just fall
        // through to its own nominative/no-op fallback (layer C) for those codes.
        private static readonly HashSet<string> DeclinableCases =
            new HashSet<string> { "gen", "dat", "acc", "ins", "prep" };

        // Localisation.Get -> report configured language to anything that asks
        public static void LocalisationGetPostfix(ref string __result)
        {
            if (LangPack.Active) __result = LangPack.Lang;
        }

        // Готовая строка: единственное место, где рядом стоят предлог (обычный
        // текст перевода) и слово за ним. Здесь применяются текстовые правила
        // пака: «о этом» -> «об этом», «с мной» -> «со мной», плюс гигиена
        // пробелов и пунктуации. Вызывается на КАЖДУЮ отрендеренную строку,
        // поэтому дорогих операций внутри нет: Normalize выходит сразу, если
        // таблица вариантов пуста.
        public static void GetInflectedStringPostfix(string target, object o, ref string __result)
        {
            if (!LangPack.Active || string.IsNullOrEmpty(__result)) return;
            try
            {
                // Числительное: «3 скрипов» -> «3 скрипа» -- автоматически, без
                // токена. Слово должно стоять в numeralNouns пака; форма, которой
                // в таблице нет, считается уже правильной и не трогается.
                // Снятое условие: игра вставляет свой литерал «больше не» перед
                // глаголом или связкой, а отрицание в шаблоне перевода может быть
                // уже написано словом («не чувствует», «не подвержен»). Выходило
                // «Вен Фан больше не не чувствует». Обе части видны только здесь,
                // поэтому схлопывание живёт в этой точке и закрывает весь класс.
                // Флаг insertNoLonger к моменту постфикса уже сброшен самим
                // GetInflectedString, поэтому схлопывание делаем безусловно:
                // «не больше не» и «больше не не» -- всегда ошибка.
                if (noLongerRequested && !noLongerInserted)
                    __result = InsertNoLongerAfterSubject(__result, o);
                __result = CollapseDoubleNegation(__result);
                __result = OstraI18n.Core.NumeralAgreement.Agree(__result, LangPack.NumeralNouns);
                __result = OstraI18n.Core.TextNormalizer.Normalize(__result, LangPack.Variants);
                // Аббревиатура из данных, испорченная игровым SetCase в середине фразы:
                // «переключать тВ» -> «переключать ТВ». Правило — в ядре, под тестами.
                __result = OstraI18n.Core.TextCase.RestoreAcronymCase(__result);
            }
            catch (Exception ex) { WarnOnce("normalize", "[i18n] TextNormalizer: " + ex.Message); }
        }

        // «не больше не X» -> «больше не X»: так выходило, когда глагол-токен
        // стоял после литерального «не» («ничего не [sees]»).
        //
        // Именно этот шаблон и только он. Общее правило «не не» -> «не» здесь
        // нельзя: «Вы больше не нелегальный мигрант» -- правильный текст, а
        // схлопывание сделало бы из него «больше не легальный», то есть
        // перевернуло бы смысл.
        internal static string CollapseDoubleNegation(string s)
        {
            if (string.IsNullOrEmpty(s) || s.IndexOf('н') < 0) return s;
            if (s.IndexOf("не больше не ", StringComparison.Ordinal) >= 0)
                s = s.Replace("не больше не ", "больше не ");
            return s;
        }

        // Одушевлённость для винительного падежа имён: список состояний в
        // pack.json -> animateConds (по умолчанию IsHuman). Животные и
        // именованные роботы склоняются как одушевлённые: «вижу Бипа».
        private static bool IsAnimate(CondOwner co)
        {
            if (co == null) return false;
            try
            {
                if (LangPack.AnimateConds.Count == 0) return co.HasCond("IsHuman");
                for (int i = 0; i < LangPack.AnimateConds.Count; i++)
                    if (co.HasCond(LangPack.AnimateConds[i])) return true;
            }
            catch { }
            return false;
        }

        // After tokens are unpacked: force-override pronoun tables, and register
        // every pronoun category the pack declares in DataHandler.categories so the
        // game's own token parser (PrepareToken) recognizes e.g. [them-gen] as a
        // category substitution at all, instead of falling through to the switch
        // below it. Mirrors the game's own "categories" case-loader pattern
        // (Contains-guarded Add into the List<string>, TryAdd-free overwrite into
        // partsOfSpeechStr) since TryAdd there can't be used to override core entries.
        public static void UnpackTokensPostfix()
        {
            if (!LangPack.Active) return;
            try
            {
                int newlyRegistered = 0;
                foreach (var kv in LangPack.Pronouns)
                {
                    if (!DataHandler.categories.Contains(kv.Key))
                    {
                        DataHandler.categories.Add(kv.Key);
                        newlyRegistered++;
                    }
                    GrammarUtils.partsOfSpeechStr[kv.Key] = kv.Value;
                }
                Plugin.Log.LogInfo("[i18n] pronoun tables overridden: " + LangPack.Pronouns.Count + " categories");
                Plugin.Log.LogInfo("[i18n] DataHandler.categories registered: " + newlyRegistered + " new (of " + LangPack.Pronouns.Count + " total)");

                RegisterSyntheticVerbs();
            }
            catch (Exception ex) { Plugin.Log.LogError("[i18n] UnpackTokensPostfix: " + ex); }
        }

        // Task 6.5: the game's own token parser (PrepareToken) only routes a token to
        // GrammarUtils.Verb if DataHandler.dictVerbs.ContainsKey(text) is true, where
        // dictVerbs is the GAME's own verb dictionary (built from its "verbs" data,
        // completely separate from LangPack.Verbs / verbs.json). Our synthetic
        // disambiguated verb keys (is.cop/is.aux/has.obj/has.qual) never appear in the
        // game's own English verb data, so without this step [is.aux] etc. would never
        // reach VerbPrefix at all -- exactly parallel to Task 6.1's DataHandler.categories
        // registration, but for the verb dictionary. Content of the placeholder string[]
        // doesn't matter: VerbPrefix (above) always looks the key up in LangPack.Verbs
        // first and intercepts before vanilla could ever consume dictVerbs' own value;
        // this array only needs to exist so PrepareToken's dictVerbs.ContainsKey(text)
        // check succeeds and t.verbForms[0] ends up equal to our key string.
        // Force-overwrite (not TryAdd) since these are OUR synthetic keys with dots in
        // them (is.cop, is.aux, has.obj, has.qual) -- nothing in the game's own English
        // verb data could ever legitimately already own one, so there's nothing to
        // accidentally clobber, and force-overwrite guarantees our registration wins even
        // if some future game update or another mod happens to add the same literal key.
        private static readonly string[] SyntheticVerbKeys = { "is.cop", "is.aux", "has.obj", "has.qual" };
        public static void RegisterSyntheticVerbs()
        {
            if (DataHandler.dictVerbs == null) return;
            int registered = 0;
            if (LangPack.Verbs != null)
            {
                foreach (var key in LangPack.Verbs.Keys)
                {
                    if (!DataHandler.dictVerbs.ContainsKey(key))
                    {
                        DataHandler.dictVerbs[key] = new[] { key, key };
                        registered++;
                    }
                }
            }
            foreach (var key in SyntheticVerbKeys)
            {
                if (!DataHandler.dictVerbs.ContainsKey(key))
                {
                    DataHandler.dictVerbs[key] = new[] { key, key };
                    registered++;
                }
            }
            Plugin.Log.LogInfo("[i18n] DataHandler.dictVerbs registered: " + registered + " new verb keys (total in dictVerbs: " + DataHandler.dictVerbs.Count + ")");
        }

        // Второе лицо в русском не имеет рода, а прошедшее время -- имеет: "ты был"
        // против "ты была". Игра сводит игрока к индексу Second (COToPOSIndex
        // возвращает 1 на IsPlayer, теряя пол), поэтому для родовых парадигм пол
        // приходится доставать обратно из условий персонажа.
        // Родовая парадигма опознаётся по данным, а не по списку глаголов: в русском
        // настоящем времени род не различается, поэтому Present[2] != Present[3]
        // (он/она) бывает только у прошедшего.
        private const int SlotSecond = 1, SlotMasc = 2, SlotFem = 3, SlotPlural = 4;

        // Категории согласования по роду, а не местоимения: раскрываются в окончание
        // ("повысил[us-ends]" -> "повысила"). Для них второе лицо ОБЯЗАНО получить
        // род персонажа. Обычные местоимения ("subj": ты/он/она) сюда попадать не
        // должны -- иначе "ты" превратилось бы в "он".
        private static readonly HashSet<string> GenderAgreementCategories =
            new HashSet<string> { "ends", "endsadj", "endsrefl" };

        // Русское второе лицо рода не имеет, а прошедшее время и краткое причастие --
        // имеют. Игра сводит игрока к Second (COToPOSIndex возвращает 1 на IsPlayer,
        // теряя пол), поэтому пол достаём обратно из условий персонажа.
        private static int GenderSlot(GrammarUtils.SentenceEntity ent)
        {
            CondOwner co = ent != null ? ent.CondOwner : null;
            if (co == null)
            {
                try { co = CrewSim.coPlayer; } catch { }
            }
            if (co == null) return SlotSecond;
            try
            {
                if (co.HasCond("IsFemale")) return SlotFem;
                if (co.HasCond("IsNB")) return SlotPlural;
                if (co.HasCond("IsMale")) return SlotMasc;
            }
            catch { }
            return SlotSecond;
        }

        // Имя собственное по-русски -- всегда единственное число, а у nb-персонажей
        // игра отдаёт InflectionIndex = They, и текст выходил «Карес Галван
        // нуждаются». Для подлежащего, названного по имени, сужаем слот до
        // единственного: пол у nb не выражен, поэтому мужской (нейтральный для
        // русского глагола выбор). Местоимение «они» остаётся множественным.
        private static int SingularizeForNamedSubject(int slot, GrammarUtils.SentenceEntity ent)
        {
            if (slot != SlotPlural) return slot;
            if (ent == null || ent.CondOwner == null) return slot;
            if (ent.lastSubjectiveWasPronoun) return slot;
            return SlotMasc;
        }

        // Пак обращается к игроку на «вы» (pack.json -> you). По-русски при
        // обращении на «вы» прошедшее время и краткие прилагательные стоят во
        // множественном числе: «вы были», «вы повреждены», «вы повысили». Род
        // персонажа тут ни при чём -- он работает только в 3-м лице («она
        // повреждена»). При паке на «ты» род обязателен («ты была»), поэтому
        // правило читает слово из пака, а не зашивает «вы» в код.
        private static bool AddressedInPlural()
        {
            var you = LangPack.YouWord;
            if (string.IsNullOrEmpty(you)) return false;
            you = you.Trim().TrimEnd('.', '!', ',');
            return you.Equals("вы", StringComparison.OrdinalIgnoreCase);
        }

        private static int GenderSlotForSecondPerson(OstraI18n.Core.VerbForms vf, GrammarUtils.SentenceEntity ent)
        {
            // «вы» -- всегда множественное, даже если персонаж женского пола.
            if (AddressedInPlural()) return SlotSecond;
            if (vf.Present == null || vf.Present.Length < 4) return SlotSecond;
            // Родовая парадигма опознаётся по данным: в русском настоящем времени род
            // не различается, значит Present[он] != Present[она] бывает только у прошедшего.
            if (vf.Present[SlotMasc] == vf.Present[SlotFem]) return SlotSecond;
            return GenderSlot(ent);
        }

        // GrammarUtils.Verb -> Russian conjugation.
        // InflectionIndex: 0=I, 1=you, 2=he, 3=she, 4=they, 5=it
        public static bool VerbPrefix(TokenData tokenData)
        {
            if (!LangPack.Active) return true;
            try
            {
                if (!GrammarUtils.entityMap.TryGetValue(tokenData.alias, out var ent)) return false;
                // Голый глагольный токен ваниль привязывает к последнему алиасу в
                // строке, а не к подлежащему: «[us] [pulls] [them] в сторону и
                // [starts]» давал «начинает» (алиас "them"), «..., затем [asks]» --
                // «спрашивает». Если унаследованный алиас расходится с последним
                // подлежащим, лицо и род берём у подлежащего.
                var subjectAlias = tokenData.alias;
                if (IsBareVerbToken(tokenData)
                    && !string.IsNullOrEmpty(lastSubjectAlias)
                    && !string.Equals(lastSubjectAlias, subjectAlias, StringComparison.Ordinal)
                    && GrammarUtils.interactionOutput.Length >= lastSubjectOutputLen
                    && GrammarUtils.entityMap.TryGetValue(lastSubjectAlias, out var subjEnt))
                {
                    ent = subjEnt;
                    subjectAlias = lastSubjectAlias;
                }
                var rawKey = (tokenData.verbForms != null && tokenData.verbForms.Length > 0) ? tokenData.verbForms[0] : null;
                if (rawKey == null) return false;

                // [us-goes@pf] / [us-goes@imp]: пометка в ключе, снятая до
                // поиска парадигмы. Вид уводит на парный ключ (verbs.json ->
                // "aspect"), императив берёт отдельную пару форм ("imp").
                string modifier;
                var key = OstraI18n.Core.VerbModifiers.SplitKey(rawKey, out modifier);
                RememberVerb(key);
                if (!LangPack.Verbs.TryGetValue(key, out var vf))
                {
                    WarnOnce("verb:" + key, "[i18n] no RU paradigm for verb: " + key);
                    var fallback = tokenData.verbForms[tokenData.verbForms.Length > 1 ? 1 : 0];
                    GrammarUtils.interactionOutput.Append(GrammarUtils.SetCase(fallback));
                    return false;
                }

                // Вид: пометка @pf/@ipf уводит на парную парадигму из verbs.json.
                // Пары не объявлено -- остаёмся на своих формах, текст не портится.
                if (modifier != null && (modifier == OstraI18n.Core.VerbModifiers.Perfective
                    || modifier == OstraI18n.Core.VerbModifiers.Imperfective))
                {
                    var aspectKey = OstraI18n.Core.VerbModifiers.ResolveAspectKey(LangPack.Verbs, key, modifier);
                    // Пара найдена и это другая сторона -- переключаемся. Если
                    // вернулся тот же ключ, значит вид уже тот, который просили:
                    // это норма, а не отсутствие данных (предупреждение только
                    // когда в verbs.json вообще нет "aspect").
                    if (aspectKey == key)
                    {
                        if (string.IsNullOrEmpty(vf.AspectKey))
                            WarnOnce("aspect:" + key, "[i18n] у глагола '" + key
                                + "' нет видовой пары в verbs.json (\"aspect\") -- беру его же формы");
                    }
                    else if (LangPack.Verbs.TryGetValue(aspectKey, out var aspectVf))
                        vf = aspectVf;
                    else
                        WarnOnce("aspect:" + key, "[i18n] видовая пара '" + aspectKey
                            + "' не загружена из verbs.json -- беру формы '" + key + "'");
                }

                var idx = (ent.CondOwner == null && string.Equals(subjectAlias, "us", StringComparison.Ordinal))
                    ? (int)GrammarUtils.PronounInflection.Second
                    : (int)ent.InflectionIndex;
                // Склейка "[them-has]"/"[us-asks]": лицо берём по алиасу из самого токена.
                // Для "them"/"3rd" ставим First -- ThirdPersonFallback ниже превратит его
                // в 3-е лицо с родом владельца (как для любого не-"us" алиаса).
                var fusedAlias = FusedVerbAlias(tokenData);
                if (fusedAlias != null)
                {
                    // "[us-hacks]": лицо обязано совпадать с тем, как отрисуется сам
                    // "[us]" в этой же строке, иначе получается «Спенсер Лове
                    // использует и взламываете». Правило ровно как у местоимения
                    // (см. ветку "subj" ниже): «вы» -- только когда владельца нет.
                    // Алиасы "them"/"3rd" ваниль оставляет в First (значение по
                    // умолчанию, а не «я»), ThirdPersonFallback ниже сделает из него
                    // третье лицо с родом владельца.
                    idx = string.Equals(fusedAlias, "us", StringComparison.Ordinal)
                        ? ((ent.CondOwner == null)
                            ? (int)GrammarUtils.PronounInflection.Second
                            : (int)ent.InflectionIndex)
                        : (int)GrammarUtils.PronounInflection.First;
                }
                idx = ThirdPersonFallback(subjectAlias, ent, idx);

                var form = "";
                if (modifier != null && modifier == OstraI18n.Core.VerbModifiers.Imperative)
                {
                    // Повелительное наклонение: «возьми / возьмите». Множественное
                    // число берётся при обращении на «вы» и для NPC (вежливо).
                    string imp;
                    if (OstraI18n.Core.VerbModifiers.TryImperative(vf,
                            AddressedInPlural() || idx != (int)GrammarUtils.PronounInflection.Second, out imp))
                        form = imp;
                    else
                    {
                        WarnOnce("imp:" + key, "[i18n] у глагола '" + key
                            + "' нет форм повелительного наклонения в verbs.json (\"imp\") -- беру настоящее время");
                        form = vf.Present != null ? vf.Present[Math.Min(SlotSecond, vf.Present.Length - 1)] : "";
                    }
                }
                else if (vf.Kind == "copula" && vf.OmitPresent)
                {
                    form = ""; // Russian drops present-tense copula
                }
                else if (vf.Present != null)
                {
                    var slot = idx;
                    if (slot == (int)GrammarUtils.PronounInflection.Second)
                        slot = GenderSlotForSecondPerson(vf, ent);
                    slot = SingularizeForNamedSubject(slot, ent);
                    form = vf.Present[Math.Min(slot, vf.Present.Length - 1)];
                }

                if (GrammarUtils.insertNoLonger && TryBeginNoLonger(GrammarUtils.interactionOutput))
                {
                    noLongerInserted = true;
                    GrammarUtils.interactionOutput.Append(vf.NoLongerBefore);
                    GrammarUtils.caret = GrammarUtils.interactionOutput.Length - 1;
                }
                if (form.Length > 0)
                {
                    GrammarUtils.interactionOutput.Append(GrammarUtils.SetCase(form));
                }
                else if (vf.Kind == "copula")
                {
                    var sb = GrammarUtils.interactionOutput;
                    if (sb.Length > 0 && sb[sb.Length - 1] == ' ')
                        sb.Length -= 1;
                }
                return false;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[i18n] VerbPrefix: " + ex);
                return true;
            }
        }

        // Каждая строка движка начинается с GetInflectedString: сбрасываем
        // признак «в этой строке «больше не» уже вставлено».
        public static void GetInflectedStringPrefix()
        {
            noLongerGuardLen = -1;
            noLongerRequested = GrammarUtils.insertNoLonger;
            noLongerInserted = false;
            // Подлежащее и глагол запоминаются ТОЛЬКО в пределах строки. Признак
            // «буфер очистился» (длина стала меньше отметки) для этого негоден:
            // новая строка успевает стать длиннее старой отметки, и тогда бралось
            // подлежащее из предыдущей строки -- «У [them-gen] [has] больше нет
            // повреждений» рендерилось как «У Кассандры Коста имеете...».
            lastSubjectAlias = null;
            lastSubjectOutputLen = -1;
            lastVerbKey = null;
            lastVerbOutputLen = -1;
        }

        // «Больше не» ставится один раз на предложение. В строке бывает
        // несколько глаголов ("[us] [is] занят и не [can] двигаться"), и
        // вставка у каждого давала «больше не ... больше не ...». Новая строка
        // узнаётся по падению длины буфера: он очищается перед каждой строкой.
        private static int noLongerGuardLen = -1;

        // Строка рендерится как снятое условие (игра просит литерал «больше не»),
        // но ни один глагол-токен в ней не встретился -- описание написано
        // литеральным русским текстом («[us] посетил одну локацию»). Тогда
        // литерал вставляется здесь, сразу после подлежащего, если строка с него
        // и начинается: «Вен Фан больше не посетил...». Если подлежащее стоит не
        // первым («У вас есть...», «Внутри вы...»), вставка была бы бессмыслицей,
        // и строка остаётся как есть -- такие места чинятся в данных.
        private static bool noLongerRequested;
        private static bool noLongerInserted;

        private static string InsertNoLongerAfterSubject(string s, object o)
        {
            // Подлежащее могло быть написано и коротким именем («Капитан»), и
            // полным («Капитан Дюрант»), и словом пака («Вы»). Берём самое
            // длинное совпадение с начала строки.
            int len = -1;
            void Try(string w)
            {
                if (string.IsNullOrEmpty(w)) return;
                w = w.Trim();
                if (w.Length <= len) return;
                if (s.Length > w.Length + 1 && s[w.Length] == ' '
                    && s.StartsWith(w, StringComparison.OrdinalIgnoreCase)) len = w.Length;
            }
            Try(LangPack.YouWord);
            if (o is CondOwner co)
            {
                Try(co.ShortName);
                Try(co.strName);
            }
            if (len <= 0) return s;
            var rest = s.Substring(len + 1);
            // Отрицание уже в тексте: «больше не не посетил» -- не по-русски,
            // такие описания переписываются в данных, движок их не трогает.
            if (rest.StartsWith("не ", StringComparison.Ordinal) || rest.StartsWith("ни", StringComparison.Ordinal)
                || rest.StartsWith("нет", StringComparison.Ordinal)) return s;
            return s.Substring(0, len) + " " + LangPack.NoLongerWord + rest;
        }

        private static bool TryBeginNoLonger(System.Text.StringBuilder sb)
        {
            if (sb == null) return false;
            if (noLongerGuardLen >= 0 && sb.Length > noLongerGuardLen) return false;
            noLongerGuardLen = sb.Length + 1;
            return true;
        }

        // Кто был подлежащим в строке, которую движок собирает прямо сейчас.
        // Нужно, чтобы отличить "он хочет его" (другой человек) от "он хочет себя".
        // Буфер interactionOutput очищается перед каждой строкой, поэтому падение
        // его длины -- это признак новой строки и повод забыть подлежащее.
        // Текущий токен пришёл в PrepareToken без падежа ("[them]"): категорию
        // "subj" ему назначила ваниль, а не переводчик. Сбрасывается на каждом
        // токене, поэтому к чужому вызову не прилипает.
        // Признак «голый токен» ВЫЧИСЛЯЕТСЯ из токена в момент подстановки. Раньше он
        // запоминался статическим полем на проходе PrepareToken, а читался позже, в
        // проходе вывода: до потребителя доезжало значение ПОСЛЕДНЕГО токена строки,
        // и лицо глагола зависело от соседей («[us] [pulls] [them] ... и [starts]» ->
        // «начинает»). PrepareToken проходит ВСЕ токены строки, поэтому любой такой
        // флаг недействителен по построению.
        private static bool IsBareVerbToken(TokenData t)
        {
            if (DataHandler.dictVerbs == null) return false;
            var a = t.args;
            return a != null && a.Count == 1 && DataHandler.dictVerbs.ContainsKey(a[0]);
        }

        private static bool IsBarePronounToken(TokenData t)
        {
            var a = t.args;
            if (a == null || a.Count != 1) return false;
            return string.Equals(a[0], "us", StringComparison.Ordinal)
                || string.Equals(a[0], "them", StringComparison.Ordinal)
                || string.Equals(a[0], "3rd", StringComparison.Ordinal);
        }

        // Голый глагольный токен ("[has]", "[starts]") -- ваниль даёт ему алиас
        // последнего алиаса в строке, а не подлежащего. Только для таких токенов
        // лицо переопределяется по подлежащему: явный "[them-has]" написан
        // автором шаблона, и трогать его нельзя ("[them-has] ли [them-subj]" ->
        // "имеет ли она", а не "имеете").


        // Склейка "[алиас-глагол]" ("[them-has]", "[us-asks]"): ваниль разбирает её как
        // alias + verb, и лицо глагола тогда берётся из InflectionIndex алиаса. У "them"
        // это значение зависит от того, успел ли ранее по строке пройти "[them-subj]":
        // во фразах "[them-has] ли [them-subj]" выходило «имеете ли она» (2-е лицо),
        // хотя соседний "[them-subj] [them-needs]" даёт верное «она нуждается».
        // Поэтому лицо склейки определяем по алиасу из самого токена (tokenData.args),
        // а не по InflectionIndex. Статический флаг тут не годится: ваниль вызывает
        // PrepareToken для всех токенов строки, а output-колбэки -- отдельным проходом
        // после них, поэтому флаг успевал бы перезаписаться следующим токеном.
        private static string FusedVerbAlias(TokenData t)
        {
            try
            {
                var args = t.args;
                if (args == null || args.Count != 2) return null;
                if (DataHandler.dictVerbs == null || !DataHandler.dictVerbs.ContainsKey(args[1])) return null;
                var who = args[0];
                if (string.Equals(who, "us", StringComparison.Ordinal)
                    || string.Equals(who, "them", StringComparison.Ordinal)
                    || string.Equals(who, "3rd", StringComparison.Ordinal)) return who;
            }
            catch { }
            return null;
        }

        private static string lastSubjectAlias;
        private static int lastSubjectOutputLen = -1;

        // Ключ последнего глагола в этой же строке: подсказка для двояких
        // предлогов (в/на/за/под). «вошли в корабль» (винительный) против
        // «сидите в корабле» (предложный). Буфер interactionOutput чистится
        // перед каждой строкой, поэтому падение его длины забывает и глагол.
        private static string lastVerbKey;
        private static int lastVerbOutputLen = -1;

        private static void RememberVerb(string key)
        {
            lastVerbKey = key;
            lastVerbOutputLen = GrammarUtils.interactionOutput.Length;
        }

        /// Контекст направления: true -- в строке уже есть глагол движения,
        /// false -- есть другой глагол, null -- глагола ещё не было.
        private static bool? MotionContext()
        {
            if (lastVerbKey == null) return null;
            if (GrammarUtils.interactionOutput.Length < lastVerbOutputLen)
            {
                lastVerbKey = null;   // буфер очистили -- это другая строка
                return null;
            }
            return LangPack.MotionVerbs.Count > 0 && LangPack.MotionVerbs.Contains(lastVerbKey);
        }

        private static void RememberSubject(string alias)
        {
            lastSubjectAlias = alias;
            lastSubjectOutputLen = GrammarUtils.interactionOutput.Length;
        }

        private static bool IsSameAsSubject(string alias)
        {
            if (lastSubjectAlias == null || alias == null) return false;
            if (GrammarUtils.interactionOutput.Length < lastSubjectOutputLen)
            {
                lastSubjectAlias = null;   // буфер очистили -- это уже другая строка
                return false;
            }
            return lastSubjectAlias == alias;
        }

        // Имя собственное не должно терять заглавную букву в середине фразы:
        // SetCase() опускает регистр, и "Вен Фан" превращался в "вен Фан".
        // Название предмета -- наоборот, обычное существительное, ему строчная нужна.
        private static void AppendEntityText(GrammarUtils.SentenceEntity ent, string text)
        {
            bool properName = false;
            try { properName = ent != null && ent.CondOwner != null && ent.CondOwner.HasCond("IsHuman"); }
            catch { }
            if (properName)
                GrammarUtils.interactionOutput.Append(
                    GrammarUtils.Capitalise() ? GrammarUtils.GetUpper(text) : text);
            else
                GrammarUtils.interactionOutput.Append(CaseEntityText(text));
        }

        // Аббревиатура не должна терять регистр в середине фразы: игровой SetCase
        // опускает первую букву, и «ТВ» превращалось в «тВ».
        private static string CaseEntityText(string text)
        {
            // Правило («слово из одних заглавных») -- в ядре, под тестами.
            if (OstraI18n.Core.TextCase.IsAcronymWord(text)) return text;
            return GrammarUtils.SetCase(text);
        }

        // ---- Родовое окончание для кратких прилагательных (ends/endsadj/endsrefl) ----

        // Орфографическое правило: после г, к, х, ж, ч, ш, щ пишется "и", а не "ы"
        // ("сведущ"+"ы" -> "сведущи", "слаб"+"ы" -> "слабы").
        private const string HushingConsonants = "гкхжчшщ";

        // Краткие прилагательные с беглой гласной или вставочным "ь": перед приклейкой
        // родового окончания хвост-маскулинная форма из уже выведенного текста
        // заменяется на основу из pack.json -> "adjStems" ("радиоактивен" ->
        // "радиоактивн", "доволен" -> "довольн"). Правило строго по словарю, а НЕ по
        // окончанию "-ен": краткие причастия ("ухожен" -> "ухожена", "накормлен" ->
        // "накормлена") обязаны остаться нетронутыми. Пустой словарь -> прежнее
        // поведение (слово просто получает окончание).
        private static string[] _adjStemKeys;
        private static int _adjStemKeysVersion = -1;

        private static string[] AdjStemKeysByLengthDesc()
        {
            if (_adjStemKeys != null && _adjStemKeysVersion == LangPack.AdjStemsVersion) return _adjStemKeys;
            var keys = new List<string>(LangPack.AdjStems.Keys);
            // Длинные формы первыми: "недоволен" должен проверяться раньше "доволен".
            keys.Sort((a, b) => b.Length.CompareTo(a.Length));
            _adjStemKeys = keys.ToArray();
            _adjStemKeysVersion = LangPack.AdjStemsVersion;
            return _adjStemKeys;
        }

        // Заменяет хвост interactionOutput основой, если текст кончается одной из
        // маскулинных форм словаря. Регистр первого символа сохраняется
        // ("Радиоактивен" + "а" -> "Радиоактивна", а не "радиоактивна").
        internal static bool TryReplaceAdjStemEnding(System.Text.StringBuilder sb)
        {
            if (sb == null || sb.Length == 0 || LangPack.AdjStems.Count == 0) return false;
            var keys = AdjStemKeysByLengthDesc();
            for (int k = 0; k < keys.Length; k++)
            {
                var key = keys[k];
                if (key.Length == 0 || sb.Length < key.Length) continue;
                int start = sb.Length - key.Length;
                // Форма должна быть целым словом: "преклонен" не должен совпасть со
                // "склонен", поэтому перед совпадением не может стоять буква.
                if (start > 0 && char.IsLetter(sb[start - 1])) continue;
                bool match = true;
                for (int j = 0; j < key.Length; j++)
                {
                    if (char.ToLowerInvariant(sb[start + j]) != char.ToLowerInvariant(key[j])) { match = false; break; }
                }
                if (!match) continue;

                var stem = LangPack.AdjStems[key];
                if (string.IsNullOrEmpty(stem)) return false;   // битые данные: слово не трогаем
                bool upper = char.IsUpper(sb[start]);
                sb.Length = start;                              // срезаем маскулинную форму
                sb.Append(upper ? char.ToUpperInvariant(stem[0]) + stem.Substring(1) : stem);
                return true;
            }
            return false;
        }

        // Приклеивает родовое окончание к предыдущему слову: (1) усечение основы по
        // словарю "adjStems", (2) орфографическая замена "ы"->"и" после шипящих/
        // заднеязычных, (3) собственно окончание. Вызывается только для непустого
        // окончания, то есть мужской род (пустая строка) слова не меняет.
        private static void AppendGenderEnding(string ending)
        {
            var sb = GrammarUtils.interactionOutput;
            TryReplaceAdjStemEnding(sb);
            if (ending.Length > 0 && char.ToLowerInvariant(ending[0]) == 'ы' && sb.Length > 0
                && HushingConsonants.IndexOf(char.ToLowerInvariant(sb[sb.Length - 1])) >= 0)
            {
                ending = "и" + ending.Substring(1);   // "сведущ"+"ы" -> "сведущи"
            }
            sb.Append(ending);
        }

        // ---- Задача A: сахар автопадежа по предлогу ("[us@у]", "[them@с]", "[3rd@для]") ----

        // [x-num]: находит число и слово перед токеном и ставит правильную
        // форму («1 скрип», «2 скрипа», «5 скрипов»). Слово берётся из
        // pack.json -> numeralNouns; нет слова -- текст не портится, пишется
        // одно предупреждение на слово за запуск.
        private static void AppendNumeralNoun()
        {
            var sb = GrammarUtils.interactionOutput;
            var end = sb.Length;
            var i = end - 1;
            while (i >= 0 && sb[i] == ' ') i--;
            var numEnd = i + 1;
            while (i >= 0 && char.IsDigit(sb[i])) i--;
            var numStart = i + 1;
            long number;
            if (numStart >= numEnd || !long.TryParse(sb.ToString(numStart, numEnd - numStart), out number))
            {
                WarnOnce("num:nodigits", "[i18n] [x-num]: перед токеном нет числа -- форма слова не подставлена");
                return;
            }
            if (i >= 0 && sb[i] == ' ') i--;
            var wordEnd = i + 1;
            while (i >= 0 && (char.IsLetter(sb[i]) || sb[i] == '-')) i--;
            var wordStart = i + 1;
            if (wordStart >= wordEnd)
            {
                WarnOnce("num:noun", "[i18n] [x-num]: перед числом нет слова -- форма не подставлена");
                return;
            }
            var word = sb.ToString(wordStart, wordEnd - wordStart);
            string picked;
            if (!OstraI18n.Core.NumeralAgreement.TryPick(LangPack.NumeralNouns, number, word, out picked))
            {
                WarnOnce("num:" + word.ToLowerInvariant(), "[i18n] [x-num]: слова '" + word
                    + "' нет в pack.json -> numeralNouns (число " + number + "), форма оставлена как написана");
                return;
            }
            if (char.IsUpper(word[0])) picked = char.ToUpperInvariant(picked[0]) + picked.Substring(1);
            var text = sb.ToString();
            sb.Clear();
            sb.Append(text, 0, wordStart);
            sb.Append(picked);
            sb.Append(text, wordEnd, text.Length - wordEnd);
            GrammarUtils.caret = wordStart + picked.Length - 1;
        }

        /// Текст предлога из @-категории ("@у" -> "у").
        private static string PrepositionText(TokenData tokenData)
        {
            var cat = tokenData.category;
            if (string.IsNullOrEmpty(cat)) return string.Empty;
            var at = cat.IndexOf(OstraI18n.Core.PrepositionCase.Marker);
            return at < 0 ? string.Empty : cat.Substring(at + 1);
        }

        /// Последнее слово, уже выведенное в буфер результата (null, если буфер
        /// пуст или заканчивается не словом). Нужно и проверке дубля предлога, и
        /// управлению падежом от предлога, написанного словами.
        private static string LastOutputWord()
        {
            var sb = GrammarUtils.interactionOutput;
            var i = sb.Length - 1;
            while (i >= 0 && sb[i] == ' ') i--;
            var wordEnd = i + 1;
            while (i >= 0 && (char.IsLetter(sb[i]) || sb[i] == '-')) i--;
            var wordStart = i + 1;
            if (wordStart >= wordEnd) return null;
            return sb.ToString(wordStart, wordEnd - wordStart);
        }

        /// Последнее слово в буфере уже равно этому предлогу? Значит переводчик
        /// написал предлог словами ("у [us@у]") и добавлять его второй раз нельзя.
        private static bool EndsWithWord(string word)
        {
            if (string.IsNullOrEmpty(word)) return false;
            var last = LastOutputWord();
            return last != null && string.Equals(last, word, StringComparison.OrdinalIgnoreCase);
        }

        /// Падеж, который требует предлог, уже стоящий в тексте перед токеном
        /// ("о [them]" -> "о нём", "к [us]" -> "к вам", "в [them]" -> "в него или
        /// в нём"). Сама логика -- в Core.WrittenPreposition (тестируется без
        /// BepInEx); здесь только буфер результата и контекст движения строки.
        private static bool TryCaseFromWrittenPreposition(out string caseCode)
        {
            return OstraI18n.Core.WrittenPreposition.TryResolve(
                GrammarUtils.interactionOutput.ToString(), MotionContext(),
                LangPack.Prepositions, out caseCode);
        }

        /// Предлог, написанный СЛОВОМ прямо перед токеном ("к [3rd-dat]",
        /// "с [3rd-ins]"). Нужен не для падежа (его задал шаблон), а для формы
        /// 3-го лица с «н-»: без него выходило «к ему», «с им».
        private static bool PrecededByPrepositionWord()
        {
            var last = OstraI18n.Core.WrittenPreposition.LastWord(GrammarUtils.interactionOutput.ToString());
            if (string.IsNullOrEmpty(last)) return false;
            // TryResolve с контекстом, а не короткий: двоякие предлоги
            // («в», «на», «за», «под») в короткой таблице отсутствуют, и «за
            // [3rd-ins]» оставалось без «н-» («за им» вместо «за ним»).
            string ignored;
            return OstraI18n.Core.WrittenPreposition.TryResolve(
                GrammarUtils.interactionOutput.ToString(), MotionContext(), LangPack.Prepositions, out ignored);
        }

        /// Двоякий предлог («в», «на», «за», «под») прямо перед токеном: его
        /// падеж зависит от смысла («за кого-то» = вместо, «за кем-то» =
        /// следом), и автоматически выбирать сторону нельзя -- «на [them-obj]»
        /// из «глядя на них» превращалось в «на них» предложного падежа.
        private static bool PrecededByDualPrepositionWord()
        {
            var last = OstraI18n.Core.WrittenPreposition.LastWord(GrammarUtils.interactionOutput.ToString());
            if (string.IsNullOrEmpty(last)) return false;
            return LangPack.Prepositions != null
                && LangPack.Prepositions.IsDual(last.ToLowerInvariant());
        }

        /// Падеж, которого требует глагол, уже стоящий в тексте перед токеном
        /// ("[us] успокаивает [them]" -> «вас», «[us] жалуется [them]» -> «вам»).
        /// Разбор последнего слова и таблица управления -- в Core.WrittenVerb и
        /// LangPack.VerbGovernments (строится из verbs.json, поле "case").
        private static bool TryCaseFromWrittenVerb(out string caseCode)
        {
            return OstraI18n.Core.WrittenVerb.TryResolve(
                GrammarUtils.interactionOutput.ToString(), LangPack.VerbGovernments,
                LangPack.InfinitiveCases, out caseCode);
        }

        // Единственное место, где такое пишет одна и та же ошибка: неизвестный
        // предлог. Ключ -- сам предлог, поэтому WarnOnce срабатывает на КАЖДЫЙ
        // предлог один раз за запуск, а не на каждый токен.
        private static void WarnUnknownPreposition(string alias, string preposition)
        {
            WarnOnce("prep:" + preposition,
                "[i18n] токен [" + alias + "@" + preposition + "]: предлога '" + preposition
                + "' нет в pack.json -> prepCases, падеж не определён (подставлен именительный). "
                + "Добавь предлог в prepCases или напиши падеж явно: [" + alias + "-gen]");
        }

        // Задача A2: старый пак без предложных таблиц ("genPrep"/...). Ровно
        // одно предупреждение на падеж за запуск: перевод не ломается (текст
        // выйдет с прежней формой -- «у его»), но в логе видно, что пак
        // устарел и что именно добавить.
        private static void WarnMissingPrepositionalPronouns(string caseCode)
        {
            WarnOnce("pronprep:" + caseCode,
                "[i18n] в паке нет предложных форм местоимений для падежа '" + caseCode
                + "' (ожидалась категория '" + OstraI18n.Core.PronounForms.PrepositionalCategory(caseCode)
                + "' в pack.json -> pronounCategories): после предлога 3-е лицо подставлено БЕЗ «н-» "
                + "(«у его» вместо «у него»). Обнови языковой пак.");
        }

        // Задача A: строка категории "@у"/"@из-за" -> код падежа из таблицы
        // pack.json -> prepCases ("у" -> "gen"). Обычная категория
        // ("subj"/"obj"/"gen"/"endsadj") возвращается КАК ЕСТЬ, поэтому старый
        // синтаксис [us], [them-gen], [us-obj], [us-custom-...] ведёт себя
        // ровно как раньше. null означает "предлог известен, но не в таблице":
        // вызывающий код ставит именительный, а не теряет слово.
        private static string PrepositionCaseCode(TokenData tokenData)
        {
            var cat = tokenData.category;
            if (!OstraI18n.Core.PrepositionCase.IsMarked(cat)) return cat;
            var preposition = cat.Substring(1);
            string resolved;
            // TryResolve с контекстом: обычные предлоги (у/с/о) имеют один
            // падеж и контекст игнорируют, двоякие (в/на/за/под) выбирают
            // сторону по глаголу движения в этой же строке.
            if (LangPack.Prepositions.TryResolve(preposition, MotionContext(), out resolved)) return resolved;
            WarnUnknownPreposition(tokenData.alias, preposition);
            return null;
        }

        // Ванильный PrepareToken (decompiled/DataHandler.cs:3122) режет токен по
        // '-' и проверяет каждую часть на алиас/категорию/глагол. "[us@у]" не
        // совпадает ни с чем, t.output остаётся null, и токен ВЫБРАСЫВАЕТСЯ
        // ("token made without output") -- до AttemptSubstitution он вообще не
        // доходит. Поэтому @-форму разбираем здесь, ДО ванильного цикла, и
        // превращаем её в обычный падеж: alias -> t.alias, падеж из prepCases ->
        // t.category. Дальше работает тот же AttemptSubstitutionPrefix, что и для
        // рукописного [us-gen]. Позиции токена (start/end) считает
        // PrepareInflectedString по исходной строке -- их не трогаем.
        public static bool PrepareTokenPrepositionPrefix(ref TokenData t, string[] args)
        {
            // Не активный язык (English) -> @-токенов в его данных нет, и
            // подставлять "gen"/"ins" в ванильный английский разбор нельзя.
            if (!LangPack.Active) return true;
            try
            {
                if (args == null || args.Length == 0) return true;
                // Голый токен ("[them]", "[us]", "[3rd]") без падежа: ванильный
                // разбор выдаёт ему категорию "subj", и объект после глагола
                // выходил в именительном («успокаивает вы» вместо «вас»).
                // Запоминаем признак «падеж в шаблоне не задан», чтобы
                // AttemptSubstitution мог взять падеж у написанного глагола.
                // "[them-subj]" тоже даёт "subj", но он написан явно, и его
                // падеж переопределять нельзя -- отсюда проверка длины args.
                // Признаки «голый токен» здесь НЕ запоминаются: этот проход идёт по всем
                // токенам строки, а потребители работают в отдельном проходе вывода (см.
                // IsBareVerbToken/IsBarePronounToken).
                // [x-num]: согласование числительного с существительным.
                // Ванильный PrepareToken такой категории не знает и выбросил
                // бы токен, поэтому разбираем сами: дальше AttemptSubstitution
                // подставит нужную форму слова по числу.
                if (args.Length == 2 && string.Equals(args[1], "num", StringComparison.OrdinalIgnoreCase))
                {
                    // Алиаса у [x-num] нет: число и слово берутся из текста перед
                    // токеном, поэтому проверять DataHandler.aliases нечего.
                    t.alias = args[0];
                    t.category = "num";
                    t.output = (TokenData.Output)GrammarUtils.AttemptSubstitution;
                    if (t.args == null) t.args = new List<string>(args);
                    return false;
                }
                // Глагольные пометки вида [us-goes@pf] / [us-goes@imp]: вид и
                // повелительное наклонение. Ванильный PrepareToken такого
                // ключа в dictVerbs не найдёт и токен выбросит, поэтому
                // собираем токен сами и направляем его в GrammarUtils.Verb --
                // дальнейший выбор формы делает VerbPrefix по пометке в ключе.
                if (args.Length == 2 && args[1].IndexOf(OstraI18n.Core.PrepositionCase.Marker) > 0
                    && DataHandler.aliases != null && DataHandler.aliases.Contains(args[0]))
                {
                    string vmod;
                    var vbase = OstraI18n.Core.VerbModifiers.SplitKey(args[1], out vmod);
                    if (vmod != null && DataHandler.dictVerbs != null && DataHandler.dictVerbs.ContainsKey(vbase))
                    {
                        var forms = DataHandler.dictVerbs[vbase];
                        var tagged = new string[Math.Max(2, forms.Length)];
                        tagged[0] = vbase + OstraI18n.Core.PrepositionCase.Marker + vmod;
                        tagged[1] = forms.Length > 1 ? forms[1] : vbase;
                        t.alias = args[0];
                        t.verbForms = tagged;
                        t.output = (TokenData.Output)GrammarUtils.Verb;
                        if (t.args == null) t.args = new List<string>(args);
                        return false;
                    }
                }
                // PrepareToken получает УЖЕ разрезанный по '-' массив, поэтому
                // собираем строку обратно: "[3rd@из-за]" пришёл как ["3rd@из","за"],
                // и обратная склейка даёт исходный текст токена без потерь.
                var raw = args.Length == 1 ? args[0] : string.Join("-", args);
                if (raw == null || raw.IndexOf(OstraI18n.Core.PrepositionCase.Marker) < 0) return true;

                string alias, caseCode, preposition;
                if (!LangPack.Prepositions.TryParse(raw, out alias, out caseCode, out preposition)) return true;
                // Алиас обязан быть игровым ("us"/"them"/"3rd"); всё остальное с "@"
                // внутри -- не наш случай, отдаём ванильному разбору как есть.
                if (alias == null || DataHandler.aliases == null || !DataHandler.aliases.Contains(alias)) return true;

                t.alias = alias;
                // Падеж подставляется как обычная категория: "[us@у]" ведёт себя
                // так же, как рукописный "[us-gen]" (местоимения -- таблица
                // pronounCategories, имена -- TokenResolver), НО маркер "@"
                // сохраняется в категории: это единственный явный признак
                // «падеж пришёл из предлога». По нему 3-е лицо берёт предложные
                // формы с «н-» («у него», «с ним»), а [3rd-gen] остаётся «его»
                // (Patches.AttemptSubstitutionPrefix + Core PronounForms).
                t.category = caseCode != null
                    ? OstraI18n.Core.PrepositionCase.Marker + preposition
                    : caseCode;
                t.output = caseCode != null
                    ? (TokenData.Output)GrammarUtils.AttemptSubstitution
                    : (TokenData.Output)GrammarUtils.AttemptProperName;
                if (t.args == null) t.args = new List<string>(args);
                if (caseCode == null) WarnUnknownPreposition(alias, preposition);
                return false;   // ванильный цикл не нужен: токен разобран полностью
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[i18n] PrepareTokenPrepositionPrefix: " + ex);
                return true;
            }
        }

        // GrammarUtils.AttemptSubstitution -> Russian pronouns; English 's possessive removed
        public static bool AttemptSubstitutionPrefix(TokenData tokenData)
        {
            if (!LangPack.Active) return true;
            try
            {
                if (tokenData.alias.IsNullOrEmpty() || tokenData.category.IsNullOrEmpty()) return false;
                if (!GrammarUtils.entityMap.TryGetValue(tokenData.alias, out var ent)) return false;

                // Задача A: @-токен уже превращён PrepareTokenPrepositionPrefix в
                // обычный падеж, но если @-форма дошла сюда другим путём (иной
                // парсер строк/мод), падеж подставляем здесь же -- ДО остальной
                // логики. Для обычных токенов category == tokenData.category.
                // fromPreposition -- явный признак (маркер "@" в категории),
                // а не догадка по коду падежа: от него зависит выбор
                // предложных форм 3-го лица («у него» против «его»).
                var fromPreposition = OstraI18n.Core.PrepositionCase.IsMarked(tokenData.category)
                    || PrecededByPrepositionWord();
                var category = PrepositionCaseCode(tokenData);

                // Падеж от предлога, написанного СЛОВАМИ перед токеном. Срабатывает
                // только когда падеж не задан явно: [them-gen] и [them@о] главнее
                // живого текста. Для 3-го лица это ещё и выбор таблицы с «н-»
                // ("о нём"), поэтому признак ставится здесь же.
                if (string.IsNullOrEmpty(category))
                {
                    string governedCase;
                    if (TryCaseFromWrittenPreposition(out governedCase))
                    {
                        category = governedCase;
                        fromPreposition = true;
                    }
                }

                // Признак «дополнение стоит прямо за написанным глаголом» -- он
                // же ограничивает возвратную подстановку («себя») ниже.
                var fromWrittenVerb = false;

                // Падеж от глагола: «успокаивает [them]» -> «вас». В английском
                // дополнение не отличить от субъекта, поэтому в шаблоне падежа нет;
                // по-русски его задаёт глагол перед дополнением.
                if (string.IsNullOrEmpty(category))
                {
                    string verbCase;
                    if (TryCaseFromWrittenVerb(out verbCase)) { category = verbCase; fromWrittenVerb = true; }
                }

                // Голый "[them]"/"[us]" ваниль помечает как "subj" -- отсюда
                // «успокаивает вы». Если падеж в шаблоне не написан, а слово перед
                // токеном -- известный глагол, дополнение берёт его управление.
                // Для настоящего подлежащего правило не срабатывает: перед ним
                // глагола нет (строка начинается с "[us] ...").
                if (string.Equals(category, "subj", StringComparison.Ordinal) && IsBarePronounToken(tokenData))
                {
                    string verbCase;
                    if (TryCaseFromWrittenVerb(out verbCase)) { category = verbCase; fromWrittenVerb = true; }
                }

                // Роль "obj" -- английское дополнение, а не русский падеж: после
                // написанного предлога падеж задаёт предлог («для [us-obj]» ->
                // «для вас», «с [them-obj]» -> «с ним», «о [3rd-obj]» -> «о нём»).
                if (string.Equals(category, "obj", StringComparison.Ordinal)
                    && PrecededByPrepositionWord() && !PrecededByDualPrepositionWord())
                {
                    string prepCase;
                    if (TryCaseFromWrittenPreposition(out prepCase))
                    {
                        category = prepCase;
                        fromPreposition = true;
                    }
                }

                // [x-num] перехвачен в начале метода (алиаса у токена нет).

                // Сам предлог: @-токен отвечает за всю фразу -- «[us@у]» ->
                // «у вас», а не просто «вас». Регистр ставит SetCase (в начале
                // предложения -- «У»). Если переводчик уже написал предлог
                // словами перед токеном («у [us@у]»), второй раз не добавляем.
                var ownPreposition = PrepositionText(tokenData);
                if (ownPreposition.Length > 0 && category != null && !EndsWithWord(ownPreposition))
                    GrammarUtils.interactionOutput.Append(GrammarUtils.SetCase(ownPreposition + " "));

                if (!ent.named && ent.CondOwner != null && ent.InflectionIndex != GrammarUtils.PronounInflection.Second)
                {
                    string text = ent.CondOwner.ShortName;
                    // Роль "obj" -- это английское объектное дополнение; по-русски
                    // ему соответствует винительный падеж. Для местоимений своя
                    // таблица (меня/тебя/его), а вот именованная сущность до сих
                    // пор оставалась в именительном: "Я вижу Вен Фан".
                    // Роль "pos" -- притяжательность; у имени собственного она выражается
                    // родительным падежом («крышка корпуса [them-pos]» -> «телевизора»).
                    // Местоимения сюда не попадают: у них своя таблица (ваш/её).
                    // Порядок слов: по-русски «семья Кассандры Коста», а в шаблоне токен
                    // стоит ПЕРЕД существительным («о [them-pos] семье»). Поэтому имя
                    // помечается маркерами, а PossessiveOrderPatch после сборки строки
                    // переставляет его за существительное. Местоимение («о её семье»)
                    // переставлять нельзя -- оно остаётся на месте.
                    // Падеж дополнения задаёт написанный глагол -- и для имени
                    // тоже, а не только для местоимения. Ниже роль "obj" жёстко
                    // превращается в винительный ("acc"), поэтому управление из
                    // verbs.json (поле "case") подставляем ЗАРАНЕЕ: иначе
                    // «рассказываете [them-obj]» давало «рассказываете Кассандру
                    // Коста» вместо «рассказываете Кассандре Коста».
                    if (string.Equals(category, "obj", StringComparison.Ordinal) && !PrecededByPrepositionWord())
                    {
                        string verbCaseNamed;
                        if (TryCaseFromWrittenVerb(out verbCaseNamed)) { category = verbCaseNamed; fromWrittenVerb = true; }
                    }
                    bool possessiveName = category == "pos";
                    var declineAs = category == "obj" ? "acc" : (possessiveName ? "gen" : category);
                    if (declineAs != null && DeclinableCases.Contains(declineAs) && LangPack.Resolver != null)
                    {
                        // D-09: падеж зависит не только от строки, но и от сущности.
                        // Одушевлённый мужской род в винительном требует формы
                        // родительного ("вижу Вен Фана"), а женское имя на
                        // согласную не склоняется вовсе ("вижу Келли Хурлей").
                        bool animate = false;
                        string entityGender = null;
                        try
                        {
                            animate = IsAnimate(ent.CondOwner);
                            if (ent.CondOwner.HasCond("IsFemale")) entityGender = "f";
                            else if (ent.CondOwner.HasCond("IsMale")) entityGender = "m";
                        }
                        catch { }
                        // properName = animate: пословное склонение правильное для людей
                        // («к Спенсеру Лове» -- фамилия на -е не склоняется) и не нужно
                        // для кораблей/станций, где склоняется только последнее слово.
                        text = LangPack.Resolver.Resolve(ent.CondOwner.strName, ent.CondOwner.ShortName,
                            declineAs, animate, entityGender, animate);
                    }

                    AppendEntityText(ent, possessiveName
                        ? PossessiveOrderPatch.Wrap(text)
                        : text);
                    if (category == "subj")
                    {
                        ent.lastSubjectiveWasPronoun = false;
                        RememberSubject(tokenData.alias);
                    }
                    GrammarUtils.caret = GrammarUtils.interactionOutput.Length - 1;
                    ent.named = true;
                    return false;
                }

                var idx = (ent.CondOwner == null && tokenData.alias == "us")
                    ? (int)GrammarUtils.PronounInflection.Second
                    : (int)ent.InflectionIndex;
                idx = ThirdPersonFallback(tokenData.alias, ent, idx);

                if (GenderAgreementCategories.Contains(category))
                {
                    if (idx == SlotSecond)
                    {
                        // При обращении на «вы» окончание обязано быть множественным
                        // («вы повреждены»); род подставляется только при «ты».
                        if (!AddressedInPlural()) idx = GenderSlot(ent);
                    }
                    idx = SingularizeForNamedSubject(idx, ent);
                }

                // «[them] влюбиться в [us-obj]» и «никто не будет решать за
                // [us-obj]» -- здесь замена на «себя» неверна: подлежащее у
                // придаточного своё. Возвратность берём только когда дополнение
                // стоит прямо за своим глаголом («обвиняет [us-obj]»).
                if (category == "obj" && fromWrittenVerb && IsSameAsSubject(tokenData.alias)
                    && LangPack.Pronouns.ContainsKey("objrefl"))
                {
                    category = "objrefl";   // "он хочет его" -> "он хочет себя"
                }

                // Задача A2 («н-»): после @-предлога 3-е лицо требует приставки
                // -- "у него", "с ним", "о нём". Базовые категории пака такие
                // формы хранить не могут (они же нужны без предлога: "его нет"),
                // поэтому выбор таблицы ("gen" или "genPrep") делает
                // Core.PronounForms по явному признаку fromPreposition -- здесь
                // только чтение данных пака и лог о старом паке.
                // Явная роль obj после написанного глагола: падеж задаёт глагол
                // («рассказать [us-obj]» -> «вам», «напомнить [us-obj]» -> «вам»).
                // Английское дополнение русский падеж не кодирует, и по умолчанию
                // выходил винительный: «помочь вас», «напомнить вас».
                if (string.Equals(category, "obj", StringComparison.Ordinal) && !PrecededByPrepositionWord())
                {
                    string verbCase2;
                    if (TryCaseFromWrittenVerb(out verbCase2)) category = verbCase2;
                }
                string pronounForm = null;
                bool prepositionalTableMissing = false;
                var hasPronounForm = category != null && OstraI18n.Core.PronounForms.TryResolve(
                    LangPack.Pronouns, category, idx, fromPreposition, out pronounForm, out prepositionalTableMissing);
                if (prepositionalTableMissing) WarnMissingPrepositionalPronouns(category);

                if (hasPronounForm)
                {
                    var ending = pronounForm ?? string.Empty;
                    // Окончание приклеивается к предыдущему слову, поэтому ни SetCase,
                    // ни пустую строку сюда пускать нельзя.
                    // Пустое окончание (мужской род) слово не трогает: "он радиоактивен".
                    if (ending.Length > 0)
                    {
                        if (GenderAgreementCategories.Contains(category))
                            AppendGenderEnding(ending);
                        else
                            GrammarUtils.interactionOutput.Append(GrammarUtils.SetCase(ending));
                    }
                }
                else if (category != null && GrammarUtils.partsOfSpeechStr.TryGetValue(category, out var vanilla))
                {
                    GrammarUtils.interactionOutput.Append(GrammarUtils.SetCase(vanilla[Math.Min(idx, vanilla.Length - 1)]));
                }
                else if (category == null && LangPack.Pronouns.TryGetValue("subj", out var nominativeForms))
                {
                    // @-токен с предлогом вне prepCases: падеж не определён. Слово
                    // не должно исчезнуть из фразы -- ставим именительный (для
                    // игрока это "вы", для третьего лица "он/она/они").
                    var nominative = nominativeForms[Math.Min(idx, nominativeForms.Length - 1)];
                    if (!string.IsNullOrEmpty(nominative))
                        GrammarUtils.interactionOutput.Append(GrammarUtils.SetCase(nominative));
                }
                if (string.Equals(category, "subj", StringComparison.Ordinal) || category == null)
                {
                    // category == null -- падеж не определён, подставлен именительный,
                    // значит токен стоит в роли подлежащего: запоминаем его, чтобы
                    // следующие голые глаголы согласовались именно с ним.
                    if (string.Equals(category, "subj", StringComparison.Ordinal)) ent.lastSubjectiveWasPronoun = true;
                    RememberSubject(tokenData.alias);
                }
                return false;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[i18n] AttemptSubstitutionPrefix: " + ex);
                return true;
            }
        }

        // GrammarUtils.AttemptProperName -> no English article, Russian "you".
        // Это второй путь обработки токена: сюда ванильный разбор отправляет
        // ИМЕНОВАННЫЕ сущности (и «вы» без сущности), а не местоимения. Падеж
        // обязан работать и здесь, иначе имя после предлога остаётся в
        // именительном ("о Вен Фан" вместо "о Вен Фане").
        public static bool AttemptProperNamePrefix(TokenData tokenData)
        {
            if (!LangPack.Active) return true;
            try
            {
                if (tokenData.alias.IsNullOrEmpty() || !GrammarUtils.entityMap.TryGetValue(tokenData.alias, out var ent)) return false;

                // Падеж: явный в токене ("[us-obj]"), из @-предлога ("[us@у]")
                // либо от предлога, написанного СЛОВОМ перед токеном
                // ("о [us]") -- Core.WrittenPreposition.
                var fromPreposition = OstraI18n.Core.PrepositionCase.IsMarked(tokenData.category)
                    || PrecededByPrepositionWord();
                var category = PrepositionCaseCode(tokenData);
                if (string.IsNullOrEmpty(category))
                {
                    string governedCase;
                    if (TryCaseFromWrittenPreposition(out governedCase))
                    {
                        category = governedCase;
                        fromPreposition = true;
                    }
                }
                // Падеж от глагола перед дополнением: «успокаивает [them]» -> «вас».
                if (string.IsNullOrEmpty(category))
                {
                    string verbCase;
                    if (TryCaseFromWrittenVerb(out verbCase)) category = verbCase;
                }
                // То же для голого "[them]"/"[us]": ваниль даёт им "subj", и объект
                // после глагола выходил в именительном («успокаивает вы»).
                if (string.Equals(category, "subj", StringComparison.Ordinal) && IsBarePronounToken(tokenData))
                {
                    string verbCase2;
                    if (TryCaseFromWrittenVerb(out verbCase2)) category = verbCase2;
                }
                // Роль "obj" -- английское дополнение, а не русский падеж. После
                // написанного предлога падеж задаёт предлог, а не роль: «для
                // [us-obj]» -> «для вас», «с [them-obj]» -> «с ним», «о [3rd-obj]»
                // -> «о нём». Без этого получалось «для вас» в винительном
                // («для вас» верно, но «с вас», «о вас» -- нет).
                if (string.Equals(category, "obj", StringComparison.Ordinal)
                    && PrecededByPrepositionWord() && !PrecededByDualPrepositionWord())
                {
                    string prepCase;
                    if (TryCaseFromWrittenPreposition(out prepCase))
                    {
                        category = prepCase;
                        fromPreposition = true;
                    }
                }
                // Явная роль obj после написанного глагола: падеж задаёт глагол
                // («помочь [us-obj]» -> «вам», «напомнить [us-obj]» -> «вам»,
                // «рассказать [us-obj]» -> «вам»). По умолчанию был винительный.
                if (string.Equals(category, "obj", StringComparison.Ordinal) && !PrecededByPrepositionWord())
                {
                    string verbCase3;
                    if (TryCaseFromWrittenVerb(out verbCase3)) category = verbCase3;
                }
                var declineAs = category == "obj" ? "acc" : category;
                var declinable = declineAs != null && DeclinableCases.Contains(declineAs);

                if (ent.InflectionIndex == GrammarUtils.PronounInflection.Second || (ent.CondOwner == null && tokenData.alias == "us"))
                {
                    // «вы» тоже склоняется: "о вас", "к вам", "с вами".
                    string youForm = null;
                    bool prepTableMissing = false;
                    if (category != null && OstraI18n.Core.PronounForms.TryResolve(
                            LangPack.Pronouns, category, (int)ent.InflectionIndex, fromPreposition,
                            out youForm, out prepTableMissing) && !string.IsNullOrEmpty(youForm))
                    {
                        if (prepTableMissing) WarnMissingPrepositionalPronouns(category);
                        GrammarUtils.interactionOutput.Append(GrammarUtils.SetCase(youForm));
                    }
                    else
                    {
                        GrammarUtils.interactionOutput.Append(GrammarUtils.SetCase(LangPack.YouWord));
                    }
                    if (string.Equals(tokenData.category, "subj", StringComparison.Ordinal)) ent.lastSubjectiveWasPronoun = true;
                    if (string.IsNullOrEmpty(category) || string.Equals(category, "subj", StringComparison.Ordinal))
                        RememberSubject(tokenData.alias);
                    return false;
                }
                if (ent.CondOwner == null)
                {
                    // Сущности нет, токен пропускается -- но роль подлежащего за
                    // ним всё равно надо запомнить: «[us-pos] друг [3rd] сказал
                    // [us-obj]» давал «сказал себя», потому что последним
                    // подлежащим оставался "us".
                    if (string.IsNullOrEmpty(category) || string.Equals(category, "subj", StringComparison.Ordinal))
                        RememberSubject(tokenData.alias);
                    return false;
                }

                var text = ent.CondOwner.ShortName;
                if (declinable && LangPack.Resolver != null)
                {
                    bool animate = false;
                    string entityGender = null;
                    try
                    {
                        animate = IsAnimate(ent.CondOwner);
                        if (ent.CondOwner.HasCond("IsFemale")) entityGender = "f";
                        else if (ent.CondOwner.HasCond("IsMale")) entityGender = "m";
                    }
                    catch { }
                    text = LangPack.Resolver.Resolve(ent.CondOwner.strName, ent.CondOwner.ShortName,
                        declineAs, animate, entityGender, animate);
                }
                AppendEntityText(ent, text);
                ent.lastSubjectiveWasPronoun = false;
                if (string.IsNullOrEmpty(category) || string.Equals(category, "subj", StringComparison.Ordinal))
                    RememberSubject(tokenData.alias);
                ent.named = true;
                return false;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[i18n] AttemptProperNamePrefix: " + ex);
                return true;
            }
        }

        // DataHandler.GetString -> override GUI strings from the lang pack strings.json (by KEY).
        // Makes the language folder self-contained for GUI strings (no separate mod needed for them).
        public static void GetStringPostfix(string strName, ref string __result)
        {
            if (!LangPack.Active) return;
            try
            {
                string t;
                if (LangPack.Strings.TryGetValue(strName, out t)) __result = t;
            }
            catch { }
        }

        // GUIDuties.SetCrew -> localizes duty column headers on the ship duties panel.
        public static void DutiesSetCrewPostfix(GUIDuties __instance)
        {
            if (!LangPack.Active || (UnityEngine.Object)(object)__instance == (UnityEngine.Object)null) return;
            try
            {
                var pnl = __instance.transform.Find("pnlHeader/pnlItems");
                if ((UnityEngine.Object)(object)pnl != (UnityEngine.Object)null)
                {
                    var texts = pnl.GetComponentsInChildren<TMPro.TMP_Text>();
                    for (int i = 0; i < texts.Length; i++)
                    {
                        if (i + 1 < JsonCompanyRules.aDutiesNew.Length)
                        {
                            var raw = JsonCompanyRules.aDutiesNew[i + 1];
                            var key = "DUTY_" + raw;
                            var localized = I18n.Get(key);
                            if (!string.IsNullOrEmpty(localized) && localized != key)
                            {
                                texts[i].text = localized;
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[i18n] DutiesSetCrewPostfix failed: " + ex.Message);
            }
        }

        private static readonly Dictionary<string, string> ChargenBodyTextMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "The First Intra-System Dating App!", "GUI_CHARGEN_DATING_APP_SUBTITLE" },
            { "PRONOUN", "GUI_CHARGEN_PRONOUN" },
            { "FLIRTS WITH", "GUI_CHARGEN_FLIRTS_WITH" },
            { "NAME", "GUI_CHARGEN_NAME" },
            { "RANDOMIZE", "GUI_CHARGEN_RANDOMIZE" },
            { "DONE!", "GUI_CHARGEN_DONE" },
            { "HE\nHIM", "GUI_PRONOUN_HE_HIM" },
            { "HE / HIM", "GUI_PRONOUN_HE_HIM" },
            { "SHE\nHER", "GUI_PRONOUN_SHE_HER" },
            { "SHE / HER", "GUI_PRONOUN_SHE_HER" },
            { "THEY\nTHEM", "GUI_PRONOUN_THEY_THEM" },
            { "THEY / THEM", "GUI_PRONOUN_THEY_THEM" },
            { "HE", "GUI_PRONOUN_HE" },
            { "HIM", "GUI_PRONOUN_HIM" },
            { "SHE", "GUI_PRONOUN_SHE" },
            { "HER", "GUI_PRONOUN_HER" },
            { "THEY", "GUI_PRONOUN_THEY" },
            { "THEM", "GUI_PRONOUN_THEM" },
            { "SKIN", "GUI_BODY_SKIN" },
            { "HAIR", "GUI_BODY_HAIR" },
            { "SCAR", "GUI_BODY_SCAR" },
            { "GLASSES", "GUI_BODY_GLASSES" },
            { "BEARD", "GUI_BODY_BEARD" },
            { "PUPILS", "GUI_BODY_PUPILS" },
            { "EYES", "GUI_BODY_EYES" },
            { "NOSE", "GUI_BODY_NOSE" },
            { "TEETH", "GUI_BODY_TEETH" },
            { "LIPS", "GUI_BODY_LIPS" },
            { "NECK", "GUI_BODY_NECK" },
            { "HEAD", "GUI_BODY_HEAD" },
            { "BODY", "GUI_BODY_BODY" },
            { "Career Details", "GUI_CAREER_DETAILS" },
            { "Career Event", "GUI_CAREER_EVENT" },
            { "Special Events", "GUI_CAREER_SPECIAL_EVENTS_TITLE" },
            { "Summary", "GUI_CAREER_SUMMARY" },
            { "Costs", "GUI_CAREER_COSTS" },
            { "Credentials", "GUI_CAREER_CREDENTIALS" },
            { "Continue Career", "GUI_CAREER_SIDEBAR_CAREER_CONT" },
            { "Return to Career", "GUI_CAREER_RETURN" },
            { "Selected Skills", "GUI_CAREER_SELECTED_SKILLS" },
            { "Skills:", "GUI_CAREER_SKILLS_HEADER" },
            { "Traits:", "GUI_CAREER_TRAITS_HEADER" },
            { "Hobbies:", "GUI_CAREER_HOBBIES_HEADER" },
            { "Take Ship", "GUI_CAREER_TAKE_SHIP" },
            { "Undo Last", "GUI_CAREER_UNDO_LAST" },
            { "Apply", "GUI_CAREER_APPLY" },
            { "Clear", "GUI_CAREER_CLEAR" },
            { "CITIZENSHIP VERIFIED", "GUI_HW_CITIZENSHIP_VERIFIED" },
            { "FUNDS VERIFIED", "GUI_HW_FUNDS_VERIFIED" },
            { "CREDIT", "GUI_HW_CREDIT" },
            { "PREPAY", "GUI_HW_PREPAY" },
            { "POINTS LEFT", "GUI_TRAITS_POINTS_LEFT" },
            { "Subtotal", "GUI_TRAITS_SUBTOTAL" }
        };

        // GUIData.Init -> localizes any opened UI screen hierarchy (Chargen, Duties, PDA, etc.)
        public static void GUIDataInitPostfix(GUIData __instance)
        {
            if (!LangPack.Active || (UnityEngine.Object)(object)__instance == (UnityEngine.Object)null) return;
            try
            {
                LocalizeHierarchy(__instance.transform, ChargenBodyTextMap);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[i18n] GUIDataInitPostfix failed: " + ex.Message);
            }
        }

        // GUIChargenBody.Awake -> localizes character creation Dating App UI (RIN-A)
        public static void ChargenBodyAwakePostfix(GUIChargenBody __instance)
        {
            if (!LangPack.Active || (UnityEngine.Object)(object)__instance == (UnityEngine.Object)null) return;
            try
            {
                LocalizeHierarchy(__instance.transform, ChargenBodyTextMap);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[i18n] ChargenBodyAwakePostfix failed: " + ex.Message);
            }
        }

        // ---- prefab label auto-fit ---------------------------------------------
        // Panel labels sit in rects cut for the English word under a physical switch.
        // Cyrillic in the console fonts runs ~1.9x wider, so a faithful translation
        // overruns its module (that is what pushed "К управлению стыковкой" onto the
        // neighbouring tab). Rather than hand-abbreviating every label into things
        // like "ВЫР. СКОР.", fit it: let it wrap if the box has room for a second
        // line, otherwise shrink the type down to a legibility floor.
        private const float FitFloor = 0.62f;

        private static void FitLocalized(TMPro.TMP_Text t, string original, string translated)
        {
            if (t == null) return;
            t.text = translated;
            try { Embolden(t); AutoFit(t, original, translated); }
            catch (Exception ex) { WarnOnce("uifit", "[i18n] label auto-fit failed: " + ex.Message); }
        }

        // Entry point for the prefab/asset path (LocalizedText), which set text directly
        // and so never got wrapping, shrinking or the lamp weight fix.
        public static void FitLabel(TMPro.TMP_Text t, string translated)
            => FitLocalized(t, t != null ? t.text : null, translated);

        // Warning-lamp captions are painted a dark red that sits almost on top of the
        // unlit lamp's own dark red. The heavy pixel face carried the English text
        // through anyway; our thinner Cyrillic fallback does not, so the caption
        // disappears. Weight alone does not fix a contrast problem -- lift the
        // caption's brightness (keeping its hue, so a lit lamp still reads as red)
        // and bold it on top.
        private static void Embolden(TMPro.TMP_Text t)
        {
            if (t.GetComponentInParent<GUILamp>() == null) return;
            if ((t.fontStyle & TMPro.FontStyles.Bold) == 0) t.fontStyle |= TMPro.FontStyles.Bold;

            float hue, sat, val;
            Color.RGBToHSV(t.color, out hue, out sat, out val);
            if (val >= 0.85f && sat <= 0.45f) return;
            var lifted = Color.HSVToRGB(hue, Mathf.Min(sat, 0.35f), Mathf.Max(val, 0.92f));
            lifted.a = Mathf.Max(t.color.a, 1f);
            t.color = lifted;
            ReportFit("(lamp)", t.text, 0f, 0f, 0f, 0f, false, false);
        }

        private static void FitLocalized(Text t, string original, string translated)
        {
            if (t == null) return;
            t.text = translated;
        }

        private static void AutoFit(TMPro.TMP_Text t, string original, string translated)
        {
            var rt = t.rectTransform;
            float w = rt.rect.width, h = rt.rect.height;
            // Zero-sized rects are driven by a layout group; leave those to Unity.
            if (w <= 1f || h <= 1f || t.enableAutoSizing) return;

            t.ForceMeshUpdate();
            if (Fits(t, w, h)) return;

            float baseSize = t.fontSize;
            bool wrapped = false;
            // Only wrap where a second line can actually be shown.
            if (h >= baseSize * 1.9f && translated.IndexOf(' ') >= 0 && !t.enableWordWrapping)
            {
                t.enableWordWrapping = true;
                t.ForceMeshUpdate();
                wrapped = true;
                if (Fits(t, w, h)) { ReportFit(original, translated, w, h, baseSize, baseSize, true, false); return; }
            }

            t.enableAutoSizing = true;
            t.fontSizeMax = baseSize;
            t.fontSizeMin = Mathf.Max(6f, baseSize * FitFloor);
            t.ForceMeshUpdate();
            ReportFit(original, translated, w, h, baseSize, t.fontSize, wrapped, !Fits(t, w, h));
        }

        private static bool Fits(TMPro.TMP_Text t, float w, float h)
            => t.preferredWidth <= w + 0.5f && t.preferredHeight <= h + 0.5f;

        // Debug channel: every label that needed adjusting, so overflowing translations
        // can be found without hunting through screenshots. OVERFLOW marks the ones the
        // floor size still could not save -- those need a shorter wording, not a fit.
        private static string _fitReportPath;
        private static readonly HashSet<string> _fitSeen = new HashSet<string>();

        private static void ReportFit(string original, string translated, float w, float h,
                                      float baseSize, float finalSize, bool wrapped, bool overflows)
        {
            if (!Plugin.Diag) return;   // ui_fit_report.txt -- диагностика, а не часть поставки
            try
            {
                if (_fitReportPath == null)
                    _fitReportPath = System.IO.Path.Combine(
                        System.IO.Path.GetDirectoryName(typeof(Patches).Assembly.Location), "ui_fit_report.txt");
                if (!_fitSeen.Add(original + "" + translated)) return;
                System.IO.File.AppendAllText(_fitReportPath, string.Format(
                    "{0}\t{1}\t{2}\trect={3:0}x{4:0}\tsize {5:0.#}->{6:0.#}\t{7}\n",
                    overflows ? "OVERFLOW" : "fit", original.Replace("\n", "\\n"), translated.Replace("\n", "\\n"),
                    w, h, baseSize, finalSize, wrapped ? "wrapped" : "single"));
            }
            catch { }
        }

        // Nav station modules derive from NavModBase : MonoBehaviour, not GUIData, so
        // GUIDataInitPostfix never walked them -- which is why panel labels stayed
        // English even though strings.json already had translations for them. Only
        // NavModWeaponsControl overrides Start, and it chains to base, so a postfix
        // here fires for every module, including ones instantiated later.
        private static readonly Dictionary<string, string> EmptyMap = new Dictionary<string, string>();

        public static void NavModBaseStartPostfix(Ostranauts.ShipGUIs.NavStation.NavModBase __instance)
        {
            if (!LangPack.Active || __instance == null) return;
            try
            {
                // The module's own title sits on the draggable wrapper above it.
                var root = __instance.transform.parent != null ? __instance.transform.parent : __instance.transform;
                LocalizeHierarchy(root, EmptyMap);
            }
            catch (Exception ex)
            {
                WarnOnce("navmod", "[i18n] NavModBaseStartPostfix failed: " + ex.Message);
            }
        }

        public static void LocalizeHierarchy(Transform root, Dictionary<string, string> map)
        {
            if (root == null) return;
            var tmpTexts = root.GetComponentsInChildren<TMPro.TMP_Text>(true);
            if (tmpTexts != null)
            {
                foreach (var t in tmpTexts)
                {
                    if (t == null || string.IsNullOrEmpty(t.text)) continue;
                    var norm = t.text.Trim().Replace("\r\n", "\n").Replace("\r", "\n");
                    string key;
                    if (map.TryGetValue(norm, out key))
                    {
                        var localized = I18n.Get(key);
                        if (!string.IsNullOrEmpty(localized) && localized != key)
                        {
                            FitLocalized(t, norm, localized);
                        }
                    }
                    else
                    {
                        var noTags = System.Text.RegularExpressions.Regex.Replace(norm, "<[^>]+>", "").Trim();
                        if (map.TryGetValue(noTags, out key))
                        {
                            var localized = I18n.Get(key);
                            if (!string.IsNullOrEmpty(localized) && localized != key)
                            {
                                FitLocalized(t, norm, localized);
                            }
                        }
                        else
                        {
                            // Screen-level maps like ChargenBodyTextMap only cover the screen they
                            // were written for. Plenty of other UI labels (console button text,
                            // menu chrome) are baked into scenes as static TMP/UI Text that no C#
                            // code ever reads through DataHandler.GetString -- so LangPack.Strings
                            // already carries a translation for them (keyed by their own English
                            // text, same convention as DataHandler.GetString), it just never gets
                            // applied because nothing walks the hierarchy for them. Try that before
                            // giving up, so any such label already translated in strings.json
                            // works everywhere, not only on screens with a bespoke map.
                            if (LangPack.Strings.TryGetValue(norm, out var direct) && direct != norm)
                            {
                                FitLocalized(t, norm, direct);
                            }
                            else
                            {
                                I18n.RecordUntranslated("UI_TEXT", norm, t.transform.name);
                            }
                        }
                    }
                }
            }

            var uiTexts = root.GetComponentsInChildren<UnityEngine.UI.Text>(true);
            if (uiTexts != null)
            {
                foreach (var t in uiTexts)
                {
                    if (t == null || string.IsNullOrEmpty(t.text)) continue;
                    var norm = t.text.Trim().Replace("\r\n", "\n").Replace("\r", "\n");
                    string key;
                    if (map.TryGetValue(norm, out key))
                    {
                        var localized = I18n.Get(key);
                        if (!string.IsNullOrEmpty(localized) && localized != key)
                        {
                            FitLocalized(t, norm, localized);
                        }
                    }
                    else
                    {
                        var noTags = System.Text.RegularExpressions.Regex.Replace(norm, "<[^>]+>", "").Trim();
                        if (map.TryGetValue(noTags, out key))
                        {
                            var localized = I18n.Get(key);
                            if (!string.IsNullOrEmpty(localized) && localized != key)
                            {
                                FitLocalized(t, norm, localized);
                            }
                        }
                        else
                        {
                            // Screen-level maps like ChargenBodyTextMap only cover the screen they
                            // were written for. Plenty of other UI labels (console button text,
                            // menu chrome) are baked into scenes as static TMP/UI Text that no C#
                            // code ever reads through DataHandler.GetString -- so LangPack.Strings
                            // already carries a translation for them (keyed by their own English
                            // text, same convention as DataHandler.GetString), it just never gets
                            // applied because nothing walks the hierarchy for them. Try that before
                            // giving up, so any such label already translated in strings.json
                            // works everywhere, not only on screens with a bespoke map.
                            if (LangPack.Strings.TryGetValue(norm, out var direct) && direct != norm)
                            {
                                FitLocalized(t, norm, direct);
                            }
                            else
                            {
                                I18n.RecordUntranslated("UI_TEXT", norm, t.transform.name);
                            }
                        }
                    }
                }
            }
        }

        // Some tutorial beats build ObjectiveDesc at runtime as EnglishText + InputManager.GetGlyphString(key) + MoreText,
        // so the icon shown always matches the player's current input device (keyboard vs gamepad). A plain static
        // TUT_DESC_ translation would either lose that icon or freeze it to one device. Instead, TUT_DESC_ for these
        // beats holds a "{0}"-templated Russian string, and we resolve the same glyph key ourselves and format it in.
        // Beat name -> the input actions its ObjectiveDesc concatenates, in the order they appear.
        // TUT_DESC_ for these holds "{0}" (and "{1}" where the beat splices in two different
        // glyphs, e.g. OpenInventory). Language-neutral by design: the same map serves every
        // language pack, since only the surrounding prose is translated, never the action name.
        private static readonly Dictionary<string, string[]> TutorialGlyphActions = new Dictionary<string, string[]>
        {
            { "ForwardThrust", new[] { "Thrust Up" } },
            { "RightThrust", new[] { "Thrust Right" } },
            { "LeftThrust", new[] { "Thrust Left" } },
            { "RearThrust", new[] { "Thrust Down" } },
            { "CalibrateCW", new[] { "Turn CW" } },
            { "CalibrateCCW", new[] { "Turn CCW" } },
            { "MatchSpeed", new[] { "Toggle station keeping" } },
            { "StopSpin", new[] { "Attitude" } },
            { "SwitchToComms", new[] { "Click" } },
            { "DerelictComms", new[] { "Click" } },
            { "SelectMTT", new[] { "RightClick" } },
            { "SelectCompartment", new[] { "RightClick" } },
            { "NavUseShow", new[] { "RightClick" } },
            { "RestoreNavStation", new[] { "RightClick" } },
            { "DmgVizOff", new[] { "Toggle PDA Power Vizor" } },
            { "DmgVizShow", new[] { "Toggle PDA Power Vizor" } },
            { "VisualisePower", new[] { "Toggle PDA Power Vizor" } },
            { "HallwayConduit2", new[] { "RightClick" } },
            { "HallwayConduit4", new[] { "Click" } },
            { "HallwayConduit8", new[] { "Quick Move Item" } },
            { "HighlightObjects", new[] { "Show Hotkeys & Interactables" } },
            { "MouseoverObjective", new[] { "Click" } },
            { "OpenInventory", new[] { "Click", "Player Inventory" } },
            { "PickUpPermit", new[] { "RightClick" } },
            { "ToggleLightSwitch", new[] { "RightClick" } },
            { "UnpauseWorld", new[] { "Pause" } },
        };

        // Shared by fresh-creation and save-load paths: applies TUT_NAME_/TUT_DESC_/TUT_COMP_
        // for a given TutorialBeat onto an Objective's display fields.
        private static void ApplyTutorialObjectiveTranslation(Ostranauts.Core.Tutorials.TutorialBeat tutorialBeat, Ostranauts.Objectives.Objective objective)
        {
            string beatName = tutorialBeat.GetType().Name;
            string nameKey = "TUT_NAME_" + beatName;
            string descKey = "TUT_DESC_" + beatName;
            string compKey = "TUT_COMP_" + beatName;

            string nameTr = I18n.Get(nameKey);
            if (!string.IsNullOrEmpty(nameTr) && nameTr != nameKey)
                objective.strDisplayName = nameTr;

            string descTr = I18n.Get(descKey);
            if (!string.IsNullOrEmpty(descTr) && descTr != descKey)
            {
                if (TutorialGlyphActions.TryGetValue(beatName, out var actions) && descTr.Contains("{0}"))
                {
                    try
                    {
                        var glyphs = new object[actions.Length];
                        for (int i = 0; i < actions.Length; i++)
                            glyphs[i] = Ostranauts.InputControl.InputManager.GetGlyphString(actions[i]);
                        descTr = string.Format(descTr, glyphs);
                    }
                    catch (Exception ex) { Plugin.Log.LogWarning("[i18n] glyph format failed for " + beatName + ": " + ex.Message); }
                }
                objective.strDisplayDesc = descTr;
            }

            string compTr = I18n.Get(compKey);
            if (!string.IsNullOrEmpty(compTr) && compTr != compKey)
                objective.strDisplayDescComplete = compTr;

            // Once per beat: shows whether the key resolved and what the description ended up as,
            // so a "still English on screen" report can be traced without another guess.
            if (_tutDiag.Add(beatName))
                Plugin.Log.LogInfo("[i18n] tut '" + beatName + "': descKey=" + (descTr != descKey ? "ok" : "MISSING")
                    + " -> " + (objective.strDisplayDesc ?? "<null>"));
        }

        private static readonly HashSet<string> _tutDiag = new HashSet<string>();

        // Objective.MakeTutorialObjective -> localizes tutorial objective name and descriptions
        public static void MakeTutorialObjectivePostfix(Ostranauts.Core.Tutorials.TutorialBeat tutorialBeat, ref Ostranauts.Objectives.Objective __result)
        {
            if (!LangPack.Active || __result == null || tutorialBeat == null) return;
            try
            {
                ApplyTutorialObjectiveTranslation(tutorialBeat, __result);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[i18n] MakeTutorialObjectivePostfix failed: " + ex.Message);
            }
        }

        // ObjectiveTracker.LoadObjectives -> save games store strDisplayName/strDisplayDesc/
        // strDisplayDescComplete verbatim (Objective.GetJSON) and LoadObjectives restores them
        // verbatim too, bypassing MakeTutorialObjectivePostfix entirely. Without this, a tutorial
        // objective's text is frozen at whatever it was translated to (or not) the moment it was
        // first saved, even after strings.json is fixed. Re-apply the same TUT_* lookup here for
        // every reloaded objective that got a fresh TutorialBeat instance (unfinished tutorials).
        public static void ObjectiveTrackerLoadObjectivesPostfix(Ostranauts.Objectives.ObjectiveTracker __instance)
        {
            if (!LangPack.Active || __instance == null) return;
            try
            {
                foreach (var objective in __instance.AllObjectives)
                {
                    if (objective == null || !objective.bTutorial || objective.TutorialBeat == null) continue;
                    ApplyTutorialObjectiveTranslation(objective.TutorialBeat, objective);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[i18n] ObjectiveTrackerLoadObjectivesPostfix failed: " + ex.Message);
            }
        }

        // ObjectivePanel.CompleteObjective -> localizes "Objective complete" title banner
        public static void ObjectivePanelCompleteObjectivePostfix(Ostranauts.Objectives.ObjectivePanel __instance)
        {
            if (!LangPack.Active || (UnityEngine.Object)(object)__instance == (UnityEngine.Object)null) return;
            try
            {
                var titleField = HarmonyLib.AccessTools.Field(typeof(Ostranauts.Objectives.ObjectivePanel), "_txtTitle");
                if (titleField != null)
                {
                    var txt = titleField.GetValue(__instance) as TMPro.TMP_Text;
                    if (txt != null)
                    {
                        var tr = I18n.Get("OBJECTIVE_COMPLETE");
                        if (!string.IsNullOrEmpty(tr) && tr != "OBJECTIVE_COMPLETE")
                        {
                            txt.text = tr.TrimEnd(':', ' ');
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[i18n] ObjectivePanelCompleteObjectivePostfix failed: " + ex.Message);
            }
        }

        // DerelictShipEntry.SetData -> localizes broker ship entry labels
        public static void DerelictShipEntrySetDataPostfix(Ostranauts.ShipGUIs.ShipBroker.DerelictShipEntry __instance)
        {
            if (!LangPack.Active || (UnityEngine.Object)(object)__instance == (UnityEngine.Object)null) return;
            try
            {
                var txtPublicNameField = HarmonyLib.AccessTools.Field(typeof(Ostranauts.ShipGUIs.ShipBroker.DerelictShipEntry), "txtPublicName");
                if (txtPublicNameField != null)
                {
                    var txt = txtPublicNameField.GetValue(__instance) as TMPro.TMP_Text;
                    if (txt != null && txt.text.StartsWith("Name: "))
                    {
                        var tr = I18n.Get("Name: ");
                        if (!string.IsNullOrEmpty(tr) && tr != "Name: ")
                            txt.text = tr + txt.text.Substring(6);
                    }
                }

                var txtLastVisitedField = HarmonyLib.AccessTools.Field(typeof(Ostranauts.ShipGUIs.ShipBroker.DerelictShipEntry), "txtLastVisited");
                if (txtLastVisitedField != null)
                {
                    var txt = txtLastVisitedField.GetValue(__instance) as TMPro.TMP_Text;
                    if (txt != null)
                    {
                        var tr = I18n.Get(txt.text);
                        if (!string.IsNullOrEmpty(tr) && tr != txt.text)
                            txt.text = tr;
                    }
                }

                var txtModelMakeField = HarmonyLib.AccessTools.Field(typeof(Ostranauts.ShipGUIs.ShipBroker.DerelictShipEntry), "txtModelMake");
                if (txtModelMakeField != null)
                {
                    var txt = txtModelMakeField.GetValue(__instance) as TMPro.TMP_Text;
                    if (txt != null)
                    {
                        var s = txt.text;
                        if (s.StartsWith("Model: "))
                            s = I18n.Get("Model: ") + s.Substring(7);
                        if (s.Contains(" Make: "))
                            s = s.Replace(" Make: ", I18n.Get(" Make: "));
                        txt.text = s;
                    }
                }

                var txtEstField = HarmonyLib.AccessTools.Field(typeof(Ostranauts.ShipGUIs.ShipBroker.DerelictShipEntry), "txtEstimatedValue");
                if (txtEstField != null)
                {
                    var txt = txtEstField.GetValue(__instance) as TMPro.TMP_Text;
                    if (txt != null && txt.text.StartsWith("Estimated value: $"))
                    {
                        txt.text = I18n.Get("Estimated value: $") + txt.text.Substring(18);
                    }
                }

                var txtRoomsField = HarmonyLib.AccessTools.Field(typeof(Ostranauts.ShipGUIs.ShipBroker.DerelictShipEntry), "txtRooms");
                if (txtRoomsField != null)
                {
                    var txt = txtRoomsField.GetValue(__instance) as TMPro.TMP_Text;
                    if (txt != null && txt.text == "No room specializations")
                    {
                        txt.text = I18n.Get("No room specializations");
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[i18n] DerelictShipEntrySetDataPostfix failed: " + ex.Message);
            }
        }

        // GUISaveIndicator.EstablishSave -> localizes "Last Save: ..."
        public static void SaveIndicatorEstablishSavePostfix(GUISaveIndicator __instance)
        {
            if (!LangPack.Active || (UnityEngine.Object)(object)__instance == (UnityEngine.Object)null) return;
            try
            {
                var tmp = __instance._SaveTime;
                if (tmp != null && tmp.text != null && tmp.text.StartsWith("Last Save:"))
                {
                    var tr = I18n.Get("Last Save:");
                    tmp.text = (!string.IsNullOrEmpty(tr) && tr != "Last Save:")
                        ? tmp.text.Replace("Last Save:", tr)
                        : tmp.text.Replace("Last Save:", "Последнее сохранение:");
                }
            }
            catch { }
        }

        // GUISaveIndicator.Reset -> localizes "No Save" / empty state
        public static void SaveIndicatorResetPostfix(GUISaveIndicator __instance)
        {
            if (!LangPack.Active || (UnityEngine.Object)(object)__instance == (UnityEngine.Object)null) return;
            try
            {
                if (__instance._SaveTime != null)
                {
                    var tr = I18n.Get("No Save");
                    __instance._SaveTime.text = (!string.IsNullOrEmpty(tr) && tr != "No Save") ? tr : "Нет сохранения";
                }
            }
            catch { }
        }

        /// Алиас "3rd" -- третий персонаж разговора. Владельца у него в строке
        /// нет, поэтому ваниль оставляет InflectionIndex = First (ноль), и все
        /// формы уходили в 1-е лицо: «офицер имею сведения», «мой убийца»,
        /// «сбить меня со следа» вместо «его». Настоящее время в русском рода не
        /// различает, поэтому 3-е лицо единственного числа здесь безопасно;
        /// если владелец всё же известен, род берётся у него.
        // Первое лицо бывает только у игрока ("us"): у любого другого алиаса
        // InflectionIndex = First -- это значение по умолчанию, а не «я».
        // Так "[racing_icon-subj]" превращалось в «я» вместо «он» (сюжет
        // Whodunnit: «так как я, вероятно, был трезв»).
        private static int ThirdPersonFallback(string alias, GrammarUtils.SentenceEntity ent, int idx)
        {
            if (idx != (int)GrammarUtils.PronounInflection.First) return idx;
            if (string.Equals(alias, "us", StringComparison.Ordinal)) return idx;
            try
            {
                if (ent.CondOwner != null && ent.CondOwner.HasCond("IsFemale"))
                    return (int)GrammarUtils.PronounInflection.ThirdFeminine;
            }
            catch { }
            return (int)GrammarUtils.PronounInflection.ThirdMasculine;
        }

        internal static string VerbPresent(string key, int personIdx, string fallback)
        {
            if (TryGetVerb(key, out var vf) && vf.Present != null && vf.Present.Length > 0)
                return vf.Present[Math.Min(personIdx, vf.Present.Length - 1)];
            return fallback;
        }

        // Interaction.ApplyEffects -> localizes biography logs in character creation & in-game
        public static void InteractionApplyEffectsPostfix(List<string> aLog)
        {
            if (aLog == null || !LangPack.Active || !string.Equals(LangPack.Code, "ru", StringComparison.OrdinalIgnoreCase)) return;
            try
            {
                for (int i = 0; i < aLog.Count; i++)
                {
                    string s = aLog[i];
                    if (string.IsNullOrEmpty(s)) continue;
                    if (s.StartsWith("New "))
                    {
                        s = "Новый контакт: " + s.Substring(4);
                        s = s.Replace(" from ", " из ");
                        aLog[i] = s;
                    }
                    else if (s.Contains(" becomes a "))
                    {
                        s = s.Replace(" becomes a ", " теперь ").Replace(" to ", " для ");
                        aLog[i] = s;
                    }
                    if (s.Contains(" gains ") || s.Contains(" loses "))
                    {
                        // VerbForms.Present is [1s, 2s, 3m, 3f, 3pl, 3n]
                        int personIdx = 2; // Default 3rd person singular
                        if (s.StartsWith("You ")) personIdx = 1; // 2nd person singular
                        else if (s.StartsWith("They ")) personIdx = 4; // 3rd person plural

                        if (s.Contains(" gains "))
                            s = s.Replace(" gains ", " " + VerbPresent("gains", personIdx, "получает") + " ");

                        if (s.Contains(" loses "))
                            s = s.Replace(" loses ", " " + VerbPresent("loses", personIdx, "теряет") + " ");

                        aLog[i] = s;
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[i18n] InteractionApplyEffectsPostfix failed: " + ex.Message);
            }
        }

        // Ledger.RecordTransaction -> localizes payer name for career events
        public static void LedgerRecordTransactionPrefix(ref string COThemFriendlyName)
        {
            if (!LangPack.Active || !string.Equals(LangPack.Code, "ru", StringComparison.OrdinalIgnoreCase)) return;
            try
            {
                if (COThemFriendlyName == "Career Event")
                {
                    COThemFriendlyName = "события карьеры";
                }
            }
            catch { }
        }

        // GUIPAXIntro.Show -> localizes Welcome / Early Access feedback splash screen
        public static void GUIPAXIntroShowPostfix(GUIPAXIntro __instance)
        {
            if (!LangPack.Active || !string.Equals(LangPack.Code, "ru", StringComparison.OrdinalIgnoreCase)) return;
            try
            {
                var texts = __instance.GetComponentsInChildren<TMP_Text>(true);
                foreach (var t in texts)
                {
                    if (t == null) continue;
                    var txt = t.text;
                    if (string.IsNullOrEmpty(txt)) continue;

                    FontFallback.EnsureCyrillicFont(t);
                    t.fontStyle = FontStyles.Normal;
                    t.enableAutoSizing = true;
                    t.fontSizeMin = 8f;
                    t.fontSizeMax = Math.Max(t.fontSize, 26f);
                    t.overflowMode = TextOverflowModes.Overflow;
                    t.enableWordWrapping = true;

                    if (txt.IndexOf("WHAT'S NEW", StringComparison.OrdinalIgnoreCase) >= 0 || txt.IndexOf("WHAT", StringComparison.OrdinalIgnoreCase) >= 0 || txt.IndexOf("ЧТО НОВОГО", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        t.text = "ЧТО НОВОГО?";
                    }
                    else if (txt.IndexOf("WELCOME", StringComparison.OrdinalIgnoreCase) >= 0 || txt.IndexOf("ДОБРО ПОЖАЛОВАТЬ", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        t.text = "ДОБРО ПОЖАЛОВАТЬ В OSTRANAUTS";
                    }
                    else if (txt.IndexOf("FEEDBACK", StringComparison.OrdinalIgnoreCase) >= 0 || txt.IndexOf("ОТЗЫВ", StringComparison.OrdinalIgnoreCase) >= 0 || txt.IndexOf("ЦЕНИМ", StringComparison.OrdinalIgnoreCase) >= 0 || txt == "М")
                    {
                        t.text = "МЫ ЦЕНИМ ОТЗЫВЫ!";
                    }
                    else if (txt.IndexOf("active on Discord", StringComparison.OrdinalIgnoreCase) >= 0 || txt.IndexOf("Discord", StringComparison.OrdinalIgnoreCase) >= 0 && txt.IndexOf("сообществ", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        t.text = "Мы активно общаемся в Discord и других сообществах, где игроки помогают нам развивать игру.";
                    }
                    else if (txt.IndexOf("New Plot", StringComparison.OrdinalIgnoreCase) >= 0 || txt.IndexOf("Новый сюжет", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        t.text = "<indent=2.5em>• Новый сюжет и концовки\n• Система контрактов на головы\n• Новые карты станций\n• Поддержка Мастерской Steam\n• Достижения</indent>";
                    }
                    else if (txt.IndexOf("Click Anywhere", StringComparison.OrdinalIgnoreCase) >= 0 || txt.IndexOf("Нажмите в любом месте", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        t.text = "[ Нажмите в любом месте, чтобы продолжить ]";
                    }
                    else if (txt.IndexOf("links to these resources", StringComparison.OrdinalIgnoreCase) >= 0 || txt.IndexOf("Ссылки на эти ресурсы", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        t.text = "Ссылки на эти ресурсы доступны в главном меню и в настройках во время игры.";
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[i18n] GUIPAXIntroShowPostfix failed: " + ex.Message);
            }
        }

        // GUIChargenCareer.PageEvent -> fits ship specs text so it doesn't overlap the Take Ship button
        public static void GUIChargenCareerPageEventPostfix(GUIChargenCareer __instance)
        {
            try
            {
                var tfMain = Traverse.Create(__instance).Field("tfMain").GetValue<Transform>();
                if (tfMain == null) return;
                foreach (Transform child in tfMain)
                {
                    if (child.name.Contains("pnlShipInfo"))
                    {
                        var tmp = child.GetComponentInChildren<TMP_Text>();
                        if (tmp != null)
                        {
                            tmp.fontSize = 14f;
                            tmp.lineSpacing = -5f;
                            if (tmp.text.Contains("\n\n"))
                                tmp.text = tmp.text.Replace("\n\n", "\n");
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[i18n] GUIChargenCareerPageEventPostfix failed: " + ex.Message);
            }
        }

        // GUIRosterRow.SetOwner -> localizes crew roster duties toggles
        public static void GUIRosterRowSetOwnerPostfix(GUIRosterRow __instance)
        {
            if (!LangPack.Active || !string.Equals(LangPack.Code, "ru", StringComparison.OrdinalIgnoreCase)) return;
            try
            {
                var tr = Traverse.Create(__instance);
                TranslateToggleText(tr.Field("chkShore").GetValue<Toggle>(), "УВОЛЬНЕНИЕ");
                TranslateToggleText(tr.Field("chkAirlock").GetValue<Toggle>(), "ШЛЮЗЫ");
                TranslateToggleText(tr.Field("chkRestore").GetValue<Toggle>(), "РЕМОНТ");
                TranslateToggleText(tr.Field("chkBatteries").GetValue<Toggle>(), "БАТАРЕИ");
                TranslateToggleText(tr.Field("chkBottles").GetValue<Toggle>(), "КИСЛОРОД");
                TranslateToggleText(tr.Field("chkUnwear").GetValue<Toggle>(), "СНЯТЬ ШЛЕМ");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[i18n] GUIRosterRowSetOwnerPostfix failed: " + ex.Message);
            }
        }

        private static void TranslateToggleText(Toggle toggle, string newText)
        {
            if (toggle == null) return;
            var tmp = toggle.GetComponentInChildren<TMP_Text>();
            if (tmp != null) tmp.text = newText;
            var txt = toggle.GetComponentInChildren<Text>();
            if (txt != null) txt.text = newText;
        }

        // Ship.LogGetHeader -> translates vessel metadata header in ship terminal logs
        public static void ShipLogGetHeaderPostfix(List<JsonShipLog> __result)
        {
            if (__result == null || !LangPack.Active || !string.Equals(LangPack.Code, "ru", StringComparison.OrdinalIgnoreCase)) return;
            try
            {
                for (int i = 0; i < __result.Count; i++)
                {
                    var entry = __result[i];
                    if (entry == null || string.IsNullOrEmpty(entry.strEntry)) continue;
                    var s = entry.strEntry;
                    if (s.StartsWith("Vessel Name: ")) s = "Название судна: " + s.Substring(13);
                    else if (s.StartsWith("REGID: ")) s = "Регистрация: " + s.Substring(7);
                    else if (s.StartsWith("Date of Construction: ")) s = "Дата постройки: " + s.Substring(22);
                    else if (s.StartsWith("Make: ")) s = "Производитель: " + s.Substring(6);
                    else if (s.StartsWith("Model: ")) s = "Модель: " + s.Substring(7);
                    else if (s.StartsWith("Homeport: ")) s = "Порт приписки: " + s.Substring(10);
                    else if (s.StartsWith("Designation: ")) s = "Назначение: " + s.Substring(13);
                    else if (s.StartsWith("Total Mass: ")) s = "Общая масса: " + s.Substring(12);
                    entry.strEntry = s;
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[i18n] ShipLogGetHeaderPostfix failed: " + ex.Message);
            }
        }

        // ShipStatus.PrintStatus -> translates ship diagnostic report
        public static void ShipStatusPrintStatusPostfix(ref string[] aValues)
        {
            if (aValues == null || !LangPack.Active || !string.Equals(LangPack.Code, "ru", StringComparison.OrdinalIgnoreCase)) return;
            try
            {
                ShipStatus.aNames = new string[]
                {
                    "КЛАССИФИКАЦИЯ СУДНА:", "МАССА СУДНА:", "ТРАНСПОНДЕР:", "АНТЕННА ТРАНСПОНДЕРА:", "НАВ. СТАНЦИЯ:", "РЕАКТОР:", "РЕАКТОР HE3:", "РЕАКТОР D2O:", "МАНЕВРОВЫЕ ДВИГАТЕЛИ:", "РАСПРЕДЕЛИТЕЛЬ РСУ:",
                    "РАБОЧЕЕ ТЕЛО РСУ:", "РЕЗЕРВНОЕ ПИТАНИЕ:", "НАСОСЫ О2 ЖИЗНЕОБЕСПЕЧЕНИЯ:", "ЗАПАСЫ О2 ЖИЗНЕОБЕСПЕЧЕНИЯ:", "ОБОГРЕВ ЖИЗНЕОБЕСПЕЧЕНИЯ:", "ОХЛАЖДЕНИЕ ЖИЗНЕОБЕСПЕЧЕНИЯ:"
                };

                for (int i = 0; i < aValues.Length; i++)
                {
                    if (aValues[i] == null) continue;
                    aValues[i] = aValues[i]
                        .Replace("ONLINE", "В СЕТИ")
                        .Replace("OFFLINE", "ОТКЛЮЧЕН")
                        .Replace("NOT FOUND", "НЕ НАЙДЕН")
                        .Replace("ERROR", "ОШИБКА");
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[i18n] ShipStatusPrintStatusPostfix failed: " + ex.Message);
            }
        }

        private static readonly System.Reflection.PropertyInfo _mfdTitleProp = AccessTools.Property(typeof(Ostranauts.ShipGUIs.MFD.MFDPage), "Title");
        private static readonly System.Reflection.PropertyInfo _mfdLeftProp = AccessTools.Property(typeof(Ostranauts.ShipGUIs.MFD.MFDPage), "Left");
        private static readonly System.Reflection.PropertyInfo _mfdRightProp = AccessTools.Property(typeof(Ostranauts.ShipGUIs.MFD.MFDPage), "Right");

        // MFDPage.UpdateDisplay -> localizes comms, docking, and sensor MFD interface
        public static void MFDUpdateDisplayPrefix(Ostranauts.ShipGUIs.MFD.MFDPage __instance)
        {
            if (!LangPack.Active || !string.Equals(LangPack.Code, "ru", StringComparison.OrdinalIgnoreCase)) return;
            try
            {
                var title = _mfdTitleProp?.GetValue(__instance) as string;
                if (!string.IsNullOrEmpty(title))
                {
                    if (title == "MAIN MENU") _mfdTitleProp.SetValue(__instance, "ГЛАВНОЕ МЕНЮ");
                    else if (title.StartsWith("CONNECTED WITH - ")) _mfdTitleProp.SetValue(__instance, "СВЯЗЬ:    " + title.Substring(17));
                    else if (title.StartsWith("СВЯЗЬ: ") && !title.StartsWith("СВЯЗЬ:   ")) _mfdTitleProp.SetValue(__instance, "СВЯЗЬ:    " + title.Substring(7));
                    else if (title.StartsWith("DOCKED WITH: ")) _mfdTitleProp.SetValue(__instance, "ПРИСТЫКОВАН К:    " + title.Substring(13));
                    else if (title == "SELECT TARGET") _mfdTitleProp.SetValue(__instance, "ВЫБОР ЦЕЛИ");
                    else if (title == "NO TARGETS IN RANGE") _mfdTitleProp.SetValue(__instance, "НЕТ ЦЕЛЕЙ В РАДИУСЕ");
                }

                var left = _mfdLeftProp?.GetValue(__instance) as List<string>;
                if (left != null)
                {
                    for (int i = 0; i < left.Count; i++)
                    {
                        var s = left[i];
                        if (string.IsNullOrEmpty(s)) continue;
                        if (s.StartsWith("ATC CHANNEL: ")) s = "ДИСПЕТЧЕР: " + s.Substring(13);
                        else if (s == "<LOCAL CHANNEL") s = "<ОБЩИЙ КАНАЛ";
                        else if (s == "<MESSAGE LOG") s = "<ЖУРНАЛ СВЯЗИ";
                        else if (s == "<DOCK INFO") s = "<СТЫКОВКА";
                        else if (s == "<UNREAD MESSAGES") s = "<НЕПРОЧИТАННЫЕ";
                        else if (s == "<SHOW ON NAV MAP") s = "<НА КАРТУ";
                        else if (s == "<PREVIOUS PAGE") s = "<ПРЕД. СТР.";
                        else if (s == "<CYCLE PAGE") s = "<СМЕНА СТР.";
                        else if (s == "NO CLEARANCE") s = "НЕТ РАЗРЕШЕНИЯ";
                        else if (s == "<REQUEST CLEARANCE") s = "<ЗАПРОС ДОПУСКА";
                        else if (s == "CLEARANCE AVAILABLE") s = "ЕСТЬ РАЗРЕШЕНИЕ";
                        else if (s == "<DOCKING") s = "<СТЫКОВКА";
                        else if (s == "Message sent") s = "Отправлено";
                        else if (s == "Waiting for response") s = "Ожидание ответа";
                        else if (s == "Port Open") s = "Порт открыт";
                        else if (s.StartsWith("Docked: ")) s = "Стыковка: " + s.Substring(8);
                        else if (s.IndexOf("расстыковк", StringComparison.OrdinalIgnoreCase) >= 0 || s.IndexOf("отстыковк", StringComparison.OrdinalIgnoreCase) >= 0) s = "< Отстыковка";
                        else if (s.IndexOf("стыковк", StringComparison.OrdinalIgnoreCase) >= 0) s = "< Стыковка";
                        else if (s.IndexOf("рынок", StringComparison.OrdinalIgnoreCase) >= 0 || s.IndexOf("рыночн", StringComparison.OrdinalIgnoreCase) >= 0) s = "< Рынок";
                        else if (s.IndexOf("экипаж", StringComparison.OrdinalIgnoreCase) >= 0) s = "< Экипаж";
                        else if (s.IndexOf("топлив", StringComparison.OrdinalIgnoreCase) >= 0) s = "< SOS: Топливо";
                        else if (s.IndexOf("угроз", StringComparison.OrdinalIgnoreCase) >= 0 || s.IndexOf("нападен", StringComparison.OrdinalIgnoreCase) >= 0) s = "< SOS: Угроза";
                        left[i] = s;
                    }
                }

                var right = _mfdRightProp?.GetValue(__instance) as List<string>;
                if (right != null)
                {
                    for (int i = 0; i < right.Count; i++)
                    {
                        var s = right[i];
                        if (string.IsNullOrEmpty(s)) continue;
                        if (s == "HAIL SHIP>") s = "ВЫЗОВ>";
                        else if (s == "NEXT PAGE>") s = "СЛЕД. СТР.>";
                        else if (s.IndexOf("расстыковк", StringComparison.OrdinalIgnoreCase) >= 0 || s.IndexOf("отстыковк", StringComparison.OrdinalIgnoreCase) >= 0) s = "Отстыковка >";
                        else if (s.IndexOf("стыковк", StringComparison.OrdinalIgnoreCase) >= 0) s = "Стыковка >";
                        else if (s.IndexOf("рынок", StringComparison.OrdinalIgnoreCase) >= 0 || s.IndexOf("рыночн", StringComparison.OrdinalIgnoreCase) >= 0) s = "Рынок >";
                        else if (s.IndexOf("экипаж", StringComparison.OrdinalIgnoreCase) >= 0) s = "Экипаж >";
                        else if (s.IndexOf("топлив", StringComparison.OrdinalIgnoreCase) >= 0) s = "SOS: Топливо >";
                        else if (s.IndexOf("угроз", StringComparison.OrdinalIgnoreCase) >= 0 || s.IndexOf("нападен", StringComparison.OrdinalIgnoreCase) >= 0) s = "SOS: Угроза >";
                        right[i] = s;
                    }
                }

                // NOTE: no character-count clamping here any more. Cyrillic in
                // 'pixelmid' is 1.7-2.8x wider than Latin, so counting characters
                // both over- and under-shoots; GUIMFDDisplayShowMenuPostfix measures
                // the real pixel width instead and shrinks/truncates there.
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[i18n] MFDUpdateDisplayPrefix failed: " + ex.Message);
            }
        }

        // ---- MFD line fitter ----------------------------------------------------
        // The comms MFD is 13 fixed lines glued with '\n' into two legacy Text
        // components that share ONE full-width rect (left-aligned + right-aligned),
        // and each line index maps to a physical bezel button. Two consequences:
        //   * horizontalOverflow is Wrap in the prefab, so one overlong line wraps
        //     and shifts every button below it down by one row;
        //   * the columns are not separated, so a wide left line runs straight into
        //     the right one.
        // Cyrillic in 'pixelmid' is 1.7-2.8x wider than Latin, so the character
        // budgets baked into the game (MFDPage.ClampText: 20/44) are meaningless for
        // us. We re-emit both columns ourselves, measuring every line in pixels and
        // shrinking the pair (left[i] + right[i] must shrink together, they are
        // separate Text components and must keep identical line heights) until it
        // fits, truncating only as a last resort.
        private static readonly System.Reflection.FieldInfo _mfdTxtLeft = AccessTools.Field(typeof(Ostranauts.ShipGUIs.MFD.GUIMFDDisplay), "txtLeft");
        private static readonly System.Reflection.FieldInfo _mfdTxtRight = AccessTools.Field(typeof(Ostranauts.ShipGUIs.MFD.GUIMFDDisplay), "txtRight");
        private static readonly System.Reflection.FieldInfo _mfdTxtTitle = AccessTools.Field(typeof(Ostranauts.ShipGUIs.MFD.GUIMFDDisplay), "txtTitle");

        // Bezel arrows ("<BACK", "HAIL SHIP>") mark which physical button a row belongs
        // to; they are layout, not language, so we strip them before the dictionary
        // lookup and put them back after. That also lets "<MAIN MENU" (left bezel) and
        // "MAIN MENU>" (right bezel) share one key while rendering differently.
        // Lines that end in live data ("ATC CHANNEL: OKLG") are matched by their fixed
        // head; only the head is translated, the payload passes through untouched.
        private static readonly string[] _mfdPrefixes =
        {
            "ATC CHANNEL: ", "CONNECTED WITH - ", "DOCKED WITH: ", "MOORED WITH ", "DOCKED WITH ",
            "Docked: ", "CLEARED TO ", "Listening to ", "Connected with ",
            "OPEN CHANNEL TO ", "ATC Regional Control - ", "PUSHBACK & TAXI "
        };

        // Rows carrying pure telemetry -- ranges, reg IDs, callsigns, bare "?" -- are
        // data, not language. Recording them buries the real misses in the dump.
        private static readonly System.Text.RegularExpressions.Regex _mfdDataLine =
            // Deliberately narrow: single unspaced tokens only, so genuinely untranslated
            // multi-word labels ("NO CLEARANCE") still get reported.
            new System.Text.RegularExpressions.Regex(@"^(\?|-+|[0-9][0-9.,]*\s*(km|m|au|s|kg)?|[A-Z][A-Z0-9_-]{0,9})$");

        private static string LocalizeMFDLine(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            string core = s.Trim();
            if (core.Length == 0) return s;

            // Some rows arrive pre-wrapped in a colour tag ("<color=#A0AFE790><CYCLE
            // PAGE</color>"). Peel the wrapper off for the lookup and re-apply it, so
            // the pack keys stay plain English instead of carrying markup.
            string wrapOpen = "", wrapClose = "";
            var wrap = System.Text.RegularExpressions.Regex.Match(core, "^(<(?:color|size)=[^>]+>)(.*)(</(?:color|size)>)$");
            if (wrap.Success)
            {
                wrapOpen = wrap.Groups[1].Value;
                wrapClose = wrap.Groups[3].Value;
                core = wrap.Groups[2].Value.Trim();
                if (core.Length == 0) return s;
            }

            // Arrow-qualified key wins, so a pack can render the left-bezel "<MAIN MENU"
            // and the right-bezel "MAIN MENU>" differently; the bare key is the fallback.
            string exact;
            if (LangPack.Strings.TryGetValue(core, out exact) && exact != core) return wrapOpen + exact + wrapClose;

            string pre = "", post = "";
            if (core.StartsWith("< ")) { pre = "< "; core = core.Substring(2); }
            else if (core.StartsWith("<") && !core.StartsWith("<color") && !core.StartsWith("<size")) { pre = "<"; core = core.Substring(1); }
            if (core.EndsWith(" >")) { post = " >"; core = core.Substring(0, core.Length - 2); }
            else if (core.EndsWith(">") && !core.EndsWith("</color>") && !core.EndsWith("</size>")) { post = ">"; core = core.Substring(0, core.Length - 1); }

            if (core.Length == 0) return s;
            // Separator rules and anything already Cyrillic need no lookup.
            if (core[0] == '-' || HasCyrillic(core)) return s;

            string tr;
            if (LangPack.Strings.TryGetValue(core, out tr) && tr != core) return wrapOpen + pre + tr + post + wrapClose;

            // MFDShipSelect composes this from a mode index plus two flags
            // ("Mode [1] NAME | Derelicts: ON"), so no single literal can cover it.
            var mode = System.Text.RegularExpressions.Regex.Match(core, @"^Mode \[(\d)\] (CALL|NAME) \| Derelicts: (ON|OFF)$");
            if (mode.Success)
                return wrapOpen + "Режим [" + mode.Groups[1].Value + "] "
                     + (mode.Groups[2].Value == "CALL" ? "ПОЗЫВНОЙ" : "ИМЯ")
                     + " | Дереликты: " + (mode.Groups[3].Value == "ON" ? "ВКЛ" : "ВЫКЛ") + wrapClose;

            foreach (var p in _mfdPrefixes)
            {
                if (!core.StartsWith(p, StringComparison.Ordinal)) continue;
                var head = p.TrimEnd();
                if (LangPack.Strings.TryGetValue(head, out tr) && tr != head)
                    return wrapOpen + pre + tr + p.Substring(head.Length) + core.Substring(p.Length) + post + wrapClose;
                break;
            }

            if (!_mfdDataLine.IsMatch(core)) I18n.RecordUntranslated("MFD_LINE", core, "mfd");
            return s;
        }

        private static bool HasCyrillic(string s)
        {
            for (int i = 0; i < s.Length; i++) if (s[i] >= 'Ѐ' && s[i] <= 'ӿ') return true;
            return false;
        }

        // Size ladder as a fraction of the line's vanilla size. Floor is ~0.62 --
        // below that 'pixelmid' stops being legible on the CRT overlay.
        private static readonly float[] _mfdLadder = { 1f, 0.9f, 0.8f, 0.72f, 0.66f, 0.62f };
        private const string MfdClrEven = "<color=#007FD8FF>";
        private const string MfdClrOdd = "<color=#a0afe7ff>";
        // Transparent glyph at the line's ORIGINAL size, injected only into lines we
        // actually shrank: legacy Text derives line height from the tallest glyph on
        // the line, so without it a shrunk line would pull everything below it up.
        // Tail on the left column / head on the right column keeps it in the gutter,
        // so neither column's outer edge alignment moves.
        private const string MfdSpacerChar = ".";

        public static void GUIMFDDisplayShowMenuPostfix(Ostranauts.ShipGUIs.MFD.GUIMFDDisplay __instance, string id, Ostranauts.Events.DTOs.MFDDTO mfdDto)
        {
            if (!LangPack.Active || mfdDto == null) return;
            if (__instance.PanelId != id) return;
            try
            {
                var tl = _mfdTxtLeft?.GetValue(__instance) as Text;
                var tr = _mfdTxtRight?.GetValue(__instance) as Text;
                if (tl == null || tr == null) return;

                // Wrap is what makes the buttons drift. Kill it on both columns.
                tl.horizontalOverflow = HorizontalWrapMode.Overflow;
                tr.horizontalOverflow = HorizontalWrapMode.Overflow;

                bool isComms = (id == Ostranauts.ShipGUIs.MFD.GUIMFDPageHost.DefaultCommsScreen);
                int rows = isComms ? 13 : 6;
                var left = Pad(mfdDto.Left, rows);
                var right = Pad(mfdDto.Right, rows);

                // Second translation pass. MFDUpdateDisplayPrefix mutates MFDPage.Left/
                // Right in place, which silently does nothing for pages that expose them
                // as expression-bodied getters returning a fresh list (MFDMessageLog) --
                // that is why the log screen stayed English. mfdDto holds the materialized
                // lists, so translating here catches every page uniformly.
                for (int i = 0; i < rows; i++)
                {
                    left[i] = LocalizeMFDLine(left[i]);
                    right[i] = LocalizeMFDLine(right[i]);
                }
                var txtTitle = _mfdTxtTitle?.GetValue(__instance) as Text;
                if (txtTitle != null) txtTitle.text = LocalizeMFDLine(txtTitle.text);

                float width = tl.rectTransform.rect.width;
                var sbL = new System.Text.StringBuilder();
                var sbR = new System.Text.StringBuilder();

                for (int i = 0; i < rows; i++)
                {
                    // Vanilla Format() renders even rows at 30 and odd rows at the
                    // component's own fontSize; FormatShort() renders every row at it.
                    bool small = isComms && (i % 2 == 0);
                    int baseSize = small ? 30 : tl.fontSize;
                    string clr = isComms ? ((i % 2 == 0) ? MfdClrEven : MfdClrOdd) : MfdClrOdd;

                    string l = left[i], r = right[i];
                    int size = FitPair(tl, tr, ref l, ref r, baseSize, width);

                    bool shrunk = size != baseSize;
                    string spacer = shrunk ? "<size=" + baseSize + "><color=#00000000>" + MfdSpacerChar + "</color></size>" : "";
                    string open = (size != baseSize || small || !isComms) ? "<size=" + size + ">" : "";
                    string close = string.IsNullOrEmpty(open) ? "" : "</size>";

                    // Leading space reproduces vanilla Format()'s indent on small rows.
                    sbL.Append(small ? " " : "").Append(open).Append(clr).Append(l).Append("</color>").Append(close).Append(spacer).Append('\n');
                    sbR.Append(spacer).Append(small ? " " : "").Append(open).Append(clr).Append(r).Append("</color>").Append(close).Append('\n');
                }

                tl.text = sbL.ToString();
                tr.text = sbR.ToString();
            }
            catch (Exception ex)
            {
                WarnOnce("mfdfit", "[i18n] MFD fitter failed: " + ex.Message);
            }
        }

        private static List<string> Pad(List<string> src, int rows)
        {
            var list = new List<string>(rows);
            if (src != null) list.AddRange(src);
            while (list.Count < rows) list.Add("");
            if (list.Count > rows) list.RemoveRange(rows, list.Count - rows);
            for (int i = 0; i < rows; i++) if (list[i] == null) list[i] = "";
            return list;
        }

        // Picks the largest size on the ladder at which left+right fit side by side.
        // If even the floor size overflows, truncates the longer side to reclaim the
        // difference. Returns the chosen size; l/r may be rewritten.
        private static int FitPair(Text tl, Text tr, ref string l, ref string r, int baseSize, float width)
        {
            if (string.IsNullOrEmpty(l) && string.IsNullOrEmpty(r)) return baseSize;

            // Two populated halves must not butt up against each other: without a
            // gutter "РЕЖИМЫ" and "ГЛАВНОЕ МЕНЮ>" render as one run of text.
            bool both = !string.IsNullOrEmpty(l) && !string.IsNullOrEmpty(r);
            float gutter = both ? MeasureWidth(tl, "MM", baseSize) : 0f;

            int chosen = baseSize;
            for (int s = 0; s < _mfdLadder.Length; s++)
            {
                int size = Mathf.Max(8, Mathf.RoundToInt(baseSize * _mfdLadder[s]));
                // The spacer only exists on lines we shrank, so it only costs budget there.
                float budget = width - gutter - ((s == 0) ? 0f : 2f * MeasureWidth(tl, MfdSpacerChar, baseSize));
                if (MeasureWidth(tl, l, size) + MeasureWidth(tr, r, size) <= budget) return size;
                chosen = size;
            }

            // Floor reached and still too wide: shave the longer side.
            float over = MeasureWidth(tl, l, chosen) + MeasureWidth(tr, r, chosen)
                         - (width - gutter - 2f * MeasureWidth(tl, MfdSpacerChar, baseSize));
            if (MeasureWidth(tl, l, chosen) >= MeasureWidth(tr, r, chosen))
                l = TrimToWidth(tl, l, MeasureWidth(tl, l, chosen) - over, chosen, true);
            else
                r = TrimToWidth(tr, r, MeasureWidth(tr, r, chosen) - over, chosen, false);
            return chosen;
        }

        // Drops characters from the middle-facing end until the string fits, keeping
        // the "<" / ">" bezel arrow that tells the player which button the row belongs to.
        private static string TrimToWidth(Text t, string s, float target, int size, bool isLeft)
        {
            if (string.IsNullOrEmpty(s) || target <= 0f) return s;
            string clean = System.Text.RegularExpressions.Regex.Replace(s, "<.*?>", "");
            string prefix = "", suffix = "";
            if (isLeft && clean.StartsWith("<")) { prefix = clean.StartsWith("< ") ? "< " : "<"; clean = clean.Substring(prefix.Length); }
            if (!isLeft && clean.EndsWith(">")) { suffix = clean.EndsWith(" >") ? " >" : ">"; clean = clean.Substring(0, clean.Length - suffix.Length); }

            while (clean.Length > 1 && MeasureWidth(t, prefix + clean + ".." + suffix, size) > target)
                clean = clean.Substring(0, clean.Length - 1);
            return prefix + clean.TrimEnd() + ".." + suffix;
        }

        private static float MeasureWidth(Text t, string s, int size)
        {
            if (string.IsNullOrEmpty(s)) return 0f;
            var settings = t.GetGenerationSettings(new Vector2(0f, 0f));
            settings.fontSize = size;
            settings.resizeTextForBestFit = false;
            return t.cachedTextGeneratorForLayout.GetPreferredWidth(s, settings) / t.pixelsPerUnit;
        }

        private static readonly System.Reflection.FieldInfo _msgStatusList = AccessTools.Field(typeof(Ostranauts.ShipGUIs.NavStation.GUIMessageDisplay), "_statusMessages");
        private static readonly System.Reflection.FieldInfo _msgTxtStatus = AccessTools.Field(typeof(Ostranauts.ShipGUIs.NavStation.GUIMessageDisplay), "txtStatus");
        private static readonly System.Reflection.FieldInfo _msgTxtComms = AccessTools.Field(typeof(Ostranauts.ShipGUIs.NavStation.GUIMessageDisplay), "txtComms");

        public static void GUIMessageDisplayPreSetupPrefix(Ostranauts.ShipGUIs.NavStation.GUIMessageDisplay __instance)
        {
            if (!LangPack.Active || !string.Equals(LangPack.Code, "ru", StringComparison.OrdinalIgnoreCase)) return;
            try
            {
                var list = _msgStatusList?.GetValue(__instance) as List<string>;
                if (list != null && list.Count > 0)
                {
                    for (int i = 0; i < list.Count; i++)
                    {
                        var s = list[i];
                        if (s.IndexOf("incoming port", StringComparison.OrdinalIgnoreCase) >= 0) list[i] = "Открытие входящего порта";
                        else if (s.IndexOf("routing table", StringComparison.OrdinalIgnoreCase) >= 0) list[i] = "Таблица маршрутизации";
                        else if (s.IndexOf("kernel driver", StringComparison.OrdinalIgnoreCase) >= 0) list[i] = "Загрузка драйвера ядра";
                        else if (s.IndexOf("message Processor", StringComparison.OrdinalIgnoreCase) >= 0) list[i] = "Обработчик сообщений интерфейса";
                    }
                }
            }
            catch { }
        }

        public static void GUIMessageDisplayUpdatePostfix(Ostranauts.ShipGUIs.NavStation.GUIMessageDisplay __instance)
        {
            if (!LangPack.Active || !string.Equals(LangPack.Code, "ru", StringComparison.OrdinalIgnoreCase)) return;
            try
            {
                var txtStatus = _msgTxtStatus?.GetValue(__instance) as TMPro.TMP_Text;
                if (txtStatus != null && !string.IsNullOrEmpty(txtStatus.text))
                {
                    if (txtStatus.text.Contains("DONE") || txtStatus.text.Contains("OPERATIONAL") || txtStatus.text.Contains("Connection established") || txtStatus.text.Contains("incoming port"))
                    {
                        txtStatus.text = txtStatus.text
                            .Replace("Open incoming port", "Открытие входящего порта")
                            .Replace("Build routing table", "Таблица маршрутизации")
                            .Replace("Load kernel driver", "Загрузка драйвера ядра")
                            .Replace("Interface message Processor", "Обработчик сообщений интерфейса")
                            .Replace("DONE", "ГОТОВО")
                            .Replace("OPERATIONAL", "РАБОТАЕТ")
                            .Replace("Connection established", "Соединение установлено");
                    }
                }

                var txtComms = _msgTxtComms?.GetValue(__instance) as TMPro.TMP_Text;
                if (txtComms != null && !string.IsNullOrEmpty(txtComms.text))
                {
                    if (txtComms.text.Contains("Connected with ") || txtComms.text.Contains("Automated Response Service") || txtComms.text.Contains("Inventory of "))
                    {
                        var t = txtComms.text
                            .Replace("Connected with OKLG ARS 2000 - Automated Response Service of the K-Leg: Port Azikiwe", "Соединение: ARS 2000 OKLG — Автоответчик станции K-Leg: Порт Азикиве")
                            .Replace("Connected with ", "Соединение: ")
                            .Replace("Automated Response Service of the K-Leg: Port Azikiwe", "Автоответчик станции K-Leg: Порт Азикиве")
                            .Replace("Automated Response Service", "Автоответчик")
                            .Replace("Port Azikiwe", "Порт Азикиве");
                        txtComms.text = LocalizeMarketString(t);
                    }
                }
            }
            catch { }
        }

        public static string LocalizeMarketString(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            return text
                .Replace("Inventory of AnyConsumerGoods at ", "Запас (Ширпотреб): ")
                .Replace("Inventory of AnyControlSystems at ", "Запас (Системы управления): ")
                .Replace("Inventory of AnyFood at ", "Запас (Продовольствие): ")
                .Replace("Inventory of AnyFurniture at ", "Запас (Мебель): ")
                .Replace("Inventory of AnyHull at ", "Запас (Детали корпуса): ")
                .Replace("Inventory of AnyIndustrialProducts at ", "Запас (Промтовары): ")
                .Replace("Inventory of AnyLifeSupport at ", "Запас (Системы СЖО): ")
                .Replace("Inventory of AnyMedia at ", "Запас (Медиа): ")
                .Replace("Inventory of AnyOres at ", "Запас (Руда): ")
                .Replace("Inventory of AnySensors at ", "Запас (Сенсоры): ")
                .Replace("Inventory of AnyTools at ", "Запас (Инструменты): ")
                .Replace("Inventory of AnyD2O at ", "Запас (D2O): ")
                .Replace("Inventory of AnyElectronics at ", "Запас (Электроника): ")
                .Replace("Inventory of AnyFusionParts at ", "Запас (Детали термояда): ")
                .Replace("Inventory of AnyHe3 at ", "Запас (Гелий-3): ")
                .Replace("Inventory of AnyHVAC at ", "Запас (Климат-контроль): ")
                .Replace("Inventory of AnyIntoxicants at ", "Запас (Дурман): ")
                .Replace("Inventory of AnyLuxuryGoods at ", "Запас (Предметы роскоши): ")
                .Replace("Inventory of AnyMedical at ", "Запас (Медикаменты): ")
                .Replace("Inventory of AnyMetal at ", "Запас (Металл): ")
                .Replace("Inventory of AnyPlastics at ", "Запас (Пластик): ")
                .Replace("Inventory of AnyScience at ", "Запас (Научные материалы): ")
                .Replace("Inventory of AnySpaceSuits at ", "Запас (Скафандры): ")
                .Replace("Inventory of AnyTextiles at ", "Запас (Текстиль): ")
                .Replace("Inventory of AnyTrash at ", "Запас (Мусор): ")
                .Replace("Inventory of AnyVolatiles at ", "Запас (Летучие вещества): ")
                .Replace("Inventory of AnyWater at ", "Запас (Вода): ")
                .Replace("Inventory of AnyWeapons at ", "Запас (Оружие): ")
                .Replace("Inventory of ", "Запас: ")
                .Replace(" at ", " — ")
                .Replace("Not producing at the moment", "В данный момент производство не ведётся");
        }

        public static void ShipMarketGetMarketDescriptionPostfix(ref string __result)
        {
            if (!LangPack.Active || !string.Equals(LangPack.Code, "ru", StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(__result)) return;
            __result = LocalizeMarketString(__result);
        }

        public static void GUIMessageDisplayAddMessagePrefix(ref Ostranauts.Ships.Comms.ShipMessage mfdMessage)
        {
            if (!LangPack.Active || !string.Equals(LangPack.Code, "ru", StringComparison.OrdinalIgnoreCase) || mfdMessage == null) return;
            try
            {
                if (!string.IsNullOrEmpty(mfdMessage.MessageText))
                {
                    var text = mfdMessage.MessageText;
                    if (text.StartsWith("Connected with "))
                    {
                        text = "Соединение: " + text.Substring(15);
                    }
                    if (text.IndexOf("Automated Response Service", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        text = text.Replace("Automated Response Service of the K-Leg: Port Azikiwe", "Автоответчик станции K-Leg: Порт Азикиве")
                                   .Replace("Automated Response Service", "Автоответчик");
                    }
                    mfdMessage.MessageText = LocalizeMarketString(text);
                }
            }
            catch { }
        }

        // GUITooltip2.SetToolTip -> translates ValueModule rough/precise value tooltips
        public static void TooltipSetToolTipPrefix(ref string strTitle, ref string strBody)
        {
            if (!LangPack.Active || !string.Equals(LangPack.Code, "ru", StringComparison.OrdinalIgnoreCase)) return;
            try
            {
                if (strTitle == "Rough Value")
                {
                    strTitle = "Приблизительная стоимость";
                    strBody = "Оценка стоимости предмета на глаз неопытным космиком.";
                }
                else if (strTitle == "Precise Value")
                {
                    strTitle = "Точная стоимость";
                    strBody = "Точная оценка стоимости опытным специалистом.";
                }
                else if (strTitle == "Shift and Active Effects")
                {
                    strTitle = "Эффекты смены и активности";
                }
                else if (strTitle == "Fast-Forward Risks")
                {
                    strTitle = "Риски перемотки времени";
                    strBody = "Эти состояния опасны для жизни, перемотка времени может привести к гибели!";
                }
            }
            catch { }
        }

        // New in game 18.11.2026: the 4-arg overload was renamed to SetToolTip_1 and grew a
        // leading subtitle argument -> (strSubtitle, strTitle, strBody, show). Same translation
        // table as the 3-arg version, plus the subtitle slot.
        public static void TooltipSetToolTipV1Prefix(ref string strSubtitle, ref string strTitle, ref string strBody)
        {
            string sub = strSubtitle;
            TooltipSetToolTipPrefix(ref strTitle, ref strBody);
            try
            {
                if (!LangPack.Active || !string.Equals(LangPack.Code, "ru", StringComparison.OrdinalIgnoreCase)) return;
                if (sub == "Rough Value") strSubtitle = "Приблизительная стоимость";
                else if (sub == "Precise Value") strSubtitle = "Точная стоимость";
                else if (sub == "Shift and Active Effects") strSubtitle = "Эффекты смены и активности";
                else if (sub == "Fast-Forward Risks") strSubtitle = "Риски перемотки времени";
            }
            catch { }
        }

        // GUITooltip.TooltipTextFormat4 -> translates interaction tooltip effects, needs, items
        public static void TooltipTextFormat4Postfix(ref string __result)
        {
            if (string.IsNullOrEmpty(__result) || !LangPack.Active || !string.Equals(LangPack.Code, "ru", StringComparison.OrdinalIgnoreCase)) return;
            try
            {
                __result = __result.Replace("<b>Effects:</b>", "<b>Эффекты:</b>")
                                   .Replace("<b>We need:</b>", "<b>Нам нужно:</b>")
                                   .Replace("<b>We can't be:</b>", "<b>Мы не можем быть:</b>")
                                   .Replace("<b>Tools required:</b>", "<b>Требуются инструменты:</b>")
                                   .Replace("<b>Input items required:</b>", "<b>Требуются предметы:</b>")
                                   .Replace("<b>Items given:</b>", "<b>Получаемые предметы:</b>")
                                   .Replace("<b>Items consumed:</b>", "<b>Расходуемые предметы:</b>")
                                   .Replace("Us: ", "Ты: ")
                                   .Replace("Them: ", "Собеседник: ")
                                   .Replace("Not always available.", "Доступно не всегда.")
                                   .Replace("Keeps control.", "Сохраняет контроль.");
            }
            catch { }
        }

        private static readonly Dictionary<string, string> PDAJobButtonMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "HULL", "КОРП" },
            { "HVAC", "КЛИМ" },
            { "POWR", "ЭНЕР" },
            { "SENS", "СЕНС" },
            { "CTRL", "УПР" },
            { "FURN", "МЕБ" },
            { "APPS", "ПРИЛ" },
            { "MISC", "РАЗН" },
            { "CANC", "ОТМН" },
            { "UNIN", "ДЕМО" },
            { "SCRA", "ЛОМ" },
            { "REPR", "РЕМ" },
            { "DISM", "РАЗБ" },
            { "HAUL", "ТАСК" },
            { "MINE", "ДОБ" },
            { "LOAD", "ЗАГР" }
        };

        // GUIPDA.ShowJobPaintUI -> localizes PDA construction categories and action button labels
        public static void ShowJobPaintUIPostfix(GUIPDA __instance)
        {
            if (!LangPack.Active || __instance == null || !string.Equals(LangPack.Code, "ru", StringComparison.OrdinalIgnoreCase)) return;
            try
            {
                var texts = __instance.GetComponentsInChildren<TMPro.TextMeshProUGUI>(true);
                foreach (var t in texts)
                {
                    if (t == null || string.IsNullOrEmpty(t.text)) continue;
                    var trimmed = t.text.Trim();
                    if (PDAJobButtonMap.TryGetValue(trimmed, out var localized))
                    {
                        FontFallback.EnsureCyrillicFont(t);
                        t.text = localized;
                    }
                }
            }
            catch { }
        }

        public static class InteractionLogContext
        {
            [ThreadStatic] public static Interaction CurrentIA;
            [ThreadStatic] public static Dictionary<CondOwner, List<CondOwner>> AddedItemsMap = new Dictionary<CondOwner, List<CondOwner>>();
            [ThreadStatic] public static Dictionary<CondOwner, List<CondOwner>> DroppedItemsMap = new Dictionary<CondOwner, List<CondOwner>>();
        }

        public static void InteractionApplyEffectsPrefix(Interaction __instance)
        {
            InteractionLogContext.CurrentIA = __instance;
            if (InteractionLogContext.AddedItemsMap == null) InteractionLogContext.AddedItemsMap = new Dictionary<CondOwner, List<CondOwner>>();
            if (InteractionLogContext.DroppedItemsMap == null) InteractionLogContext.DroppedItemsMap = new Dictionary<CondOwner, List<CondOwner>>();
            InteractionLogContext.AddedItemsMap.Clear();
            InteractionLogContext.DroppedItemsMap.Clear();
        }

        public static void InteractionApplyEffectsCtxPostfix()
        {
            InteractionLogContext.CurrentIA = null;
        }

        public static void CondOwnerAddCOPrefix(CondOwner __instance, CondOwner objCO)
        {
            if (InteractionLogContext.CurrentIA != null && objCO != null)
            {
                if (!InteractionLogContext.AddedItemsMap.ContainsKey(__instance)) InteractionLogContext.AddedItemsMap[__instance] = new List<CondOwner>();
                InteractionLogContext.AddedItemsMap[__instance].Add(objCO);
            }
        }

        public static void CondOwnerDropCOPrefix(CondOwner __instance, CondOwner objCO)
        {
            if (InteractionLogContext.CurrentIA != null && objCO != null)
            {
                if (!InteractionLogContext.DroppedItemsMap.ContainsKey(__instance)) InteractionLogContext.DroppedItemsMap[__instance] = new List<CondOwner>();
                InteractionLogContext.DroppedItemsMap[__instance].Add(objCO);
            }
        }

        // verbs.json is keyed by the English 3rd-person form the game itself emits
        // ("gains", "gives", "takes", "loses"), while the log templates address the
        // verb by its bare stem ("<verb:gain>"). Accept either spelling, otherwise
        // the tag falls through to the raw English word.
        private static bool TryGetVerb(string key, out OstraI18n.Core.VerbForms vf)
        {
            vf = null;
            if (string.IsNullOrEmpty(key)) return false;
            if (LangPack.Verbs.TryGetValue(key, out vf)) return true;
            if (!key.EndsWith("s"))
            {
                if (LangPack.Verbs.TryGetValue(key + "s", out vf)) return true;
                if (LangPack.Verbs.TryGetValue(key + "es", out vf)) return true;
                if (key.EndsWith("y") && LangPack.Verbs.TryGetValue(key.Substring(0, key.Length - 1) + "ies", out vf)) return true;
            }
            vf = null;
            return false;
        }

        // Английские глаголы, которые игра пишет в лог словами. Последний шанс:
        // если движок не отдал ни предметов, ни цели, шаблон собрать нельзя, но
        // глагол всё равно обязан стать русским.
        private static readonly string[,] _logVerbFragments =
        {
            { " gains ", "gain" }, { " gives ", "give" },
            { " takes ", "take" }, { " loses ", "lose" },
        };

        // Имена предметов движок хранит с заглавной («Обогреватель», «Баллон N2»), а в
        // середине русского предложения это обычные нарицательные. Опускаем только
        // начальную заглавную кириллическую букву обычного слова; аббревиатуры («КПК»),
        // бренды латиницей и имена людей не трогаем.
        private static string LowerLogName(string name)
        {
            if (string.IsNullOrEmpty(name)) return name ?? "";
            name = name.Trim();
            if (name.Length < 2 || !char.IsUpper(name[0]) || !char.IsLower(name[1])) return name;
            char first = name[0];
            if (first == 'Ё' || (first >= 'А' && first <= 'Я'))
                return char.ToLowerInvariant(first) + name.Substring(1);
            return name;
        }

        private static string ReplaceLogVerbFragments(string msg, CondOwner subj)
        {
            if (string.IsNullOrEmpty(msg)) return msg;
            for (int i = 0; i < _logVerbFragments.GetLength(0); i++)
            {
                string en = _logVerbFragments[i, 0];
                if (msg.IndexOf(en, StringComparison.Ordinal) < 0) continue;
                if (!TryGetVerb(_logVerbFragments[i, 1], out var vf) || vf.Present == null || vf.Present.Length == 0) continue;
                bool isYou = subj != null && string.Equals(subj.ShortName, LangPack.YouWord, StringComparison.OrdinalIgnoreCase);
                string form = GrammarUtils.SetCase(vf.Present[isYou ? 1 : Math.Min(2, vf.Present.Length - 1)]);
                msg = msg.Replace(en, " " + form + " ");
            }
            return msg;
        }

        /// Собирает склеенную строку лога по шаблону из pack.json -> logTemplates.
        /// Игра строит такие строки кодом ("Имя is low on power."), поэтому
        /// переводить их можно только целой фразой: {0} -- текст перед фрагментом,
        /// {1} -- после. Падежи внутри шаблона задаются токенами (<gen>{0}</gen>),
        /// так что имя встаёт в нужную форму, а не приклеивается как есть.
        // Склеенные строки с ВНУТРЕННЕЙ структурой ("A changed their view of",
        // "B by 0.15", "A becomes a B to C"). Простой подстановкой фрагмента их
        // не перевести: имя требует падежа, а числовой хвост должен уехать в
        // свою позицию. Паттерн -> шаблон, группы подставляются по имени.
        private static readonly string[,] _logSentencePatterns =
        {
            { @"^(?<a>.+?) changed their view of (?<b>.+?) by (?<n>-?[0-9]+(?:[.,][0-9]+)?)$",
              "<nom>{a}</nom> меняет мнение о <prep>{b}</prep> на {n}." },
            { @"^(?<a>.+?) becomes a (?<b>.+?) to (?<c>.+?)\.$",
              "<nom>{a}</nom> становится <ins>{b}</ins> для <gen>{c}</gen>." },
            { @"^(?<a>.+?) replying to (?<b>.+?) \((?<c>.*)\):$",
              "<nom>{a}</nom> отвечает <dat>{b}</dat> ({c}):" },
            // Смена работы: имя смены игра подставляет из JsonShift ("Sleep",
            // "Work"), а глагол в русском зависит от рода владельца.
            { @"^(?<a>.+?) изменил(?:а)? рабочую смену на: (?<s>.+?)\.$",
              "{a} [g:сменил|сменила] рабочую смену: [ui:{s}]." },
            // Смерть члена экипажа: игра склеивает FriendlyName + GetString("CREW_DEAD")
            // (decompiled/CondOwner.cs:542), а прошедшее время в русском согласуется с
            // родом погибшего. Скобочный хак "(ла)" в значении раскрываем здесь, где
            // подлежащее известно и [g:...] ещё может развернуться.
            { @"^(?<a>.+?) погиб\(ла\)\.$",
              "{a} [g:погиб|погибла]." },
            // Отношения: игра склеивает "Имя now considers Имя a(n) знакомый!".
            { @"^(?<a>.+?) no longer considers (?<b>.+?) a\(n\) (?<r>.+?)!$",
              "{a} больше не считает {b} <ins>{r}</ins>." },
            { @"^(?<a>.+?) now considers (?<b>.+?) a\(n\) (?<r>.+?)!$",
              "{a} теперь считает {b} <ins>{r}</ins>." },
            // Предлог + имя в именительном: игра склеивает "для " + FriendlyName.
            { @"^(?<pre>Недостаточно места в инвентаре для|Нет прямой видимости до|Вне зоны досягаемости от) (?<item>.+?)\.$",
              "{pre} <gen>{item}</gen>." },
            // Список спецификаций: "Не хватает предмета: Is Ручной, Клин, and ...".
            // "Is " -- начало RulesInfo (CondTrigger.cs), а не часть вашего текста.
            { @"^(?<pre>.+?: )Is (?<list>.+?)\.$",
              "{pre}{list}." },
        };

        private static string ApplyLogSentencePatterns(string msg, CondOwner co)
        {
            int n = _logSentencePatterns.GetLength(0);
            for (int i = 0; i < n; i++)
            {
                var m = System.Text.RegularExpressions.Regex.Match(msg, _logSentencePatterns[i, 0]);
                if (!m.Success) continue;
                string tpl = _logSentencePatterns[i, 1];
                for (int g = 0; g < m.Groups.Count; g++)
                {
                    var grp = m.Groups[g];
                    if (grp == null || !grp.Success || string.IsNullOrEmpty(grp.Name)) continue;
                    tpl = tpl.Replace("{" + grp.Name + "}", grp.Value);
                }
                return ProcessI18nTags(tpl, co);
            }
            return msg;
        }

        private static string ApplyLogTemplates(string msg, CondOwner co)
        {
            if (string.IsNullOrEmpty(msg)) return msg;

            string patterned = ApplyLogSentencePatterns(msg, co);
            if (!string.Equals(patterned, msg, StringComparison.Ordinal)) return patterned;

            // Единственная склеенная строка с ещё одним английским предлогом
            // внутри хвоста: "Reputation increased by +5 for Фракция".
            var rep = System.Text.RegularExpressions.Regex.Match(
                msg, @"^Reputation increased by \+([^ ]+) for (.+)$");
            if (rep.Success)
                return ProcessI18nTags("Репутация с фракцией <ins>" + rep.Groups[2].Value
                    + "</ins> выросла на +" + rep.Groups[1].Value + ".", co);

            var tpl = LangPack.LogTemplates;
            if (tpl == null || tpl.Length == 0) return msg;
            for (int i = 0; i < tpl.Length; i++)
            {
                string key = tpl[i].Key;
                int at = msg.IndexOf(key, StringComparison.Ordinal);
                if (at < 0) continue;
                string pre = msg.Substring(0, at);
                string post = msg.Substring(at + key.Length);
                string value = tpl[i].Value.Replace("{0}", pre).Replace("{1}", post);
                return ProcessI18nTags(value, co);
            }
            return msg;
        }

        /// Применяет таблицу фрагментов пакета (" gains " -> " получает ").
        /// Игра склеивает такие строки кодом, поэтому ключи с пробелом по краю
        /// нельзя найти целой строкой -- их место внутри строки. Длинные фразы
        /// идут первыми, иначе " no longer has power!" испортится коротким куском.
        private static string ApplyStringFragments(string msg)
        {
            var frags = LangPack.Fragments;
            if (string.IsNullOrEmpty(msg) || frags == null || frags.Length == 0) return msg;
            for (int i = 0; i < frags.Length; i++)
            {
                var f = frags[i];
                if (msg.IndexOf(f.Key, StringComparison.Ordinal) >= 0)
                    msg = msg.Replace(f.Key, f.Value);
            }
            return msg;
        }

        // Падеж для склеенной фразы: игра подставляет имя предмета в
        // именительном прямо в предлог ("для Огнетушитель Halvorson").
        // Логика -- в ядре (TokenResolver.ResolvePhrase): пословное склонение с
        // properName=true, чтобы фамилия на -е осталась в именительном.
        // Раньше этот путь звал 5-арг Resolve (properName=false) и давал
        // «Спенсера Ловя» вместо «Спенсера Лове»; вынос в ядро заодно делает
        // этот путь проверяемым тестами ядра.
        private static string ResolvePhrase(string strName, string shortName, string caseCode)
        {
            return LangPack.Resolver.ResolvePhrase(strName, shortName, caseCode);
        }

        private static string ProcessI18nTags(string text, CondOwner subject)
        {
            // Род: прошедшее время русского глагола согласуется с подлежащим, а игра
            // пишет одно сообщение и для Камилы, и для Спенсера. Шаблон несёт оба
            // варианта: "сменил[g:|а]" -> "сменил" / "сменила".
            bool female = subject != null && subject.HasCond("IsFemale");
            text = System.Text.RegularExpressions.Regex.Replace(text, @"\[g:([^|\]]*)\|([^\]]*)\]",
                m => female ? m.Groups[2].Value : m.Groups[1].Value);

            // Перевод куска, который игра подставила сама: имена смен ("Sleep",
            // "Work") живут в объектах JsonShift, а не в таблице строк.
            text = System.Text.RegularExpressions.Regex.Replace(text, @"\[ui:([^\]]*)\]",
                m => UiStrings.Translate(m.Groups[1].Value));

            text = System.Text.RegularExpressions.Regex.Replace(text, @"<verb:(.*?)>", m =>
            {
                string verbKey = m.Groups[1].Value;
                if (TryGetVerb(verbKey, out var vf) && vf.Present != null && vf.Present.Length > 0)
                {
                    int idx = string.Equals(subject.ShortName, LangPack.YouWord, StringComparison.OrdinalIgnoreCase) ? 1 : 2;
                    return GrammarUtils.SetCase(vf.Present[Math.Min(idx, vf.Present.Length - 1)]);
                }
                return verbKey;
            });

            text = System.Text.RegularExpressions.Regex.Replace(text, @"<(acc|dat|gen|ins|prep|nom)>(.*?)</\1>", m =>
            {
                string caseCode = m.Groups[1].Value;
                string itemsStr = m.Groups[2].Value;
                
                var parts = itemsStr.Split(new[] { ", " }, StringSplitOptions.None);
                for (int i = 0; i < parts.Length; i++)
                {
                    string part = parts[i];
                    if (string.IsNullOrWhiteSpace(part)) continue;
                    
                    string strName = part;
                    string shortName = part;
                    if (part.Contains("|"))
                    {
                        var s = part.Split('|');
                        strName = s[0];
                        shortName = s[1];
                    }
                    parts[i] = ResolvePhrase(strName, shortName, caseCode);
                }
                return string.Join(", ", parts);
            });
            // "Is Hand, Wedge, and Firm" -- RulesInfo склеивает имена условий
            // английским союзом. В русском тексте ", and " не встречается никогда,
            // поэтому замена безопасна и чинит все такие списки сразу.
            text = text.Replace(", and ", " и ");

            return text;
        }

        public static bool CondOwnerLogMessagePrefix(CondOwner __instance, ref string strMsg, string strColor, string strOwner, string strShort)
        {
            if (string.IsNullOrEmpty(strMsg) || !LangPack.Active) return true;

            try
            {
                // Строку про предметы игра склеивает кодом ("Имя gains Предмет."),
                // причём не всегда внутри Interaction.ApplyEffects -- контекст
                // CurrentIA бывает пуст (отложенные и сюжетные интеракции). Раньше
                // такой лог уходил в английском виде и в дамп не попадал, потому что
                // строка смешанная. Распознаём по тексту, контекст -- уточнение.
                bool looksLikeItemLog = strMsg.EndsWith(".")
                    && (strMsg.Contains(" gains ") || strMsg.Contains(" gives ")
                        || strMsg.Contains(" takes ") || strMsg.Contains(" loses "));
                if (looksLikeItemLog)
                {
                    var ia = InteractionLogContext.CurrentIA;
                    string templateKey = null;
                    string defaultTemplate = null;
                    CondOwner subject = null;
                    List<CondOwner> items = null;
                    CondOwner target = null;

                    if (strMsg.Contains(" gains "))
                    {
                        templateKey = "InteractionLog_Gains";
                        defaultTemplate = "{0} <verb:gain> <acc>{1}</acc>.";
                        subject = __instance;

                        if (InteractionLogContext.AddedItemsMap != null
                            && InteractionLogContext.AddedItemsMap.TryGetValue(subject, out var added))
                        {
                            items = new List<CondOwner>(added);
                            added.Clear();
                        }
                    }
                    else if (strMsg.Contains(" gives "))
                    {
                        templateKey = "InteractionLog_Gives";
                        defaultTemplate = "{0} <verb:give> <acc>{1}</acc> <dat>{2}</dat>.";
                        subject = (ia != null ? ia.objUs : null) ?? __instance;
                        target = ia != null ? ia.objThem : null;
                        if (ia != null) items = ia.aLootItemGiveContract;
                    }
                    else if (strMsg.Contains(" takes "))
                    {
                        templateKey = "InteractionLog_Takes";
                        defaultTemplate = "{0} <verb:take> <acc>{1}</acc> у <gen>{2}</gen>.";
                        subject = (ia != null ? ia.objUs : null) ?? __instance;
                        target = ia != null ? ia.objThem : null;
                        if (ia != null) items = ia.aLootItemTakeContract;
                    }
                    else if (strMsg.Contains(" loses "))
                    {
                        templateKey = "InteractionLog_Loses";
                        defaultTemplate = "{0} <verb:lose> <acc>{1}</acc>.";
                        subject = __instance;
                        if (InteractionLogContext.DroppedItemsMap != null
                            && InteractionLogContext.DroppedItemsMap.TryGetValue(subject, out var dropped))
                        {
                            items = new List<CondOwner>(dropped);
                            dropped.Clear();
                        }
                    }

                    if (templateKey != null)
                    {
                        // Английская строка — единственный источник деталей, когда движок
                        // не собрал список предметов. Разбираем её ВСЕГДА: пустой itemsStr
                        // давал в логе обрубок («Вен Фан получает .»), из-за которого строки
                        // выглядели пропавшими.
                        string rxSubj = null, rxItem = null, rxTgt = null;
                        var m = System.Text.RegularExpressions.Regex.Match(
                            strMsg, @"^(.*?) (gains|gives|takes|loses) (.*?)(?: (to|from) (.*?))?\.$");
                        if (m.Success)
                        {
                            rxSubj = m.Groups[1].Value;
                            rxItem = m.Groups[3].Value;
                            if (m.Groups[5].Success) rxTgt = m.Groups[5].Value;
                        }

                        string itemsStr = "";
                        if (items != null && items.Count > 0)
                            itemsStr = string.Join(", ", items.Select(i => string.IsNullOrEmpty(i.ShortName) ? ((i.strName ?? "") + "|") : LowerLogName(i.ShortName)));
                        if (itemsStr.Length == 0) itemsStr = LowerLogName(rxItem);

                        string targetStr = "";
                        bool targetIsHuman = false;
                        bool targetIsInstallPlaceholder = false;
                        if (target != null)
                        {
                            try { targetIsHuman = target.HasCond("IsHuman"); } catch { }
                            // В установке цель -- не человек, а объект-заполнитель. Ему нельзя «дать» деталь:
                            // это звучало бы как «даёт обогреватель обогревателю».
                            targetIsInstallPlaceholder = !targetIsHuman && !string.IsNullOrEmpty(target.strPlaceholderInstallFinish);
                            targetStr = string.IsNullOrEmpty(target.ShortName)
                                ? ((target.strName ?? "") + "|")
                                : (targetIsHuman ? target.ShortName : LowerLogName(target.ShortName));
                        }
                        if (targetStr.Length == 0 && !string.IsNullOrEmpty(rxTgt))
                        {
                            // Без контекста интеракции цель из одного имени с предметом — вещь, а не имя человека.
                            targetStr = (target == null && string.Equals(rxTgt, rxItem, StringComparison.Ordinal)) ? LowerLogName(rxTgt) : rxTgt;
                        }

                        string subjStr = (subject != null && !string.IsNullOrEmpty(subject.ShortName))
                            ? subject.ShortName : (rxSubj ?? "");
                        var subjCO = subject ?? __instance;

                        bool needsTarget = targetIsHuman && (templateKey == "InteractionLog_Gives" || templateKey == "InteractionLog_Takes");
                        if (subjStr.Length == 0 || itemsStr.Length == 0 || (needsTarget && targetStr.Length == 0))
                        {
                            // Детали восстановить не удалось: не сочиняем обрубок, а
                            // переводим хотя бы глагол — строка остаётся видимой целиком,
                            // а в дамп попадает для следующего прохода по данным.
                            I18n.RecordMixed("LOG_INCOMPLETE", strMsg);
                            strMsg = ReplaceLogVerbFragments(strMsg, subjCO);
                            return true;
                        }

                        // Дательный адресата уместен только для человека. Вещь переходит «для установки»
                        // в объект-заполнитель либо просто передаётся без бессмысленного «вещь вещи».
                        // Тот же принцип для takes: у нечеловеческой цели не пишем «у обогревателя».
                        bool givesToNonHuman = templateKey == "InteractionLog_Gives" && !targetIsHuman;
                        bool takesFromNonHuman = templateKey == "InteractionLog_Takes" && !targetIsHuman;
                        string renderKey = templateKey;
                        string fallbackTemplate = defaultTemplate;
                        if (givesToNonHuman && targetIsInstallPlaceholder)
                        {
                            renderKey = "InteractionLog_GivesForInstall";
                            fallbackTemplate = "{0} <verb:hands> <acc>{1}</acc> для установки.";
                        }
                        else if (givesToNonHuman)
                        {
                            renderKey = "InteractionLog_GivesToObject";
                            fallbackTemplate = "{0} <verb:hands> <acc>{1}</acc>.";
                        }
                        else if (takesFromNonHuman)
                        {
                            renderKey = "InteractionLog_TakesFromObject";
                            fallbackTemplate = "{0} <verb:take> <acc>{1}</acc>.";
                        }
                        string template = LangPack.Strings.TryGetValue(renderKey, out var t) ? t : fallbackTemplate;
                        string formatted = string.Format(template, subjStr, itemsStr, targetStr);

                        strMsg = ProcessI18nTags(formatted, subjCO);
                        I18n.RecordMixed("LOG_RESULT", strMsg);
                        return true;
                    }
                }

                // Сообщения игрового лога не проходят ни через Localisation.Get,
                // ни через DataHandler.GetString, поэтому захардкоженные строки
                // вроде "Welcome back, Captain." оставались английскими. Совпадение
                // строгое, по всей строке: сообщения с подставленными именами и
                // числами сюда не попадут, а значит и не будут испорчены.
                if (LangPack.Strings.TryGetValue(strMsg, out var whole))
                {
                    strMsg = whole;
                    return true;
                }

                // Склеенные строки: сначала шаблоны (целая фраза с падежами),
                // потом фрагменты (короткие вставки вроде " gains "). Без этого
                // английские глаголы в логе остаются на месте.
                strMsg = ApplyLogTemplates(strMsg, __instance);
                strMsg = ApplyStringFragments(strMsg);

                // Союз "no longer" переводим ПОСЛЕ шаблонов: иначе английский ключ
                // " no longer has power!" в шаблоне уже не найти.
                if (strMsg.Contains(" no longer "))
                {
                    strMsg = strMsg.Replace(" no longer ", LangPack.Strings.TryGetValue("no_longer", out var noLong) ? noLong : " больше не ");
                }

                // Не нашли -- запишем в дамп, чтобы строка попала в следующий проход.
                // Кроме служебных идентификаторов вроде "IsStartingLeftSneaker":
                // это внутренние маркеры состояний, а не текст для игрока, и
                // переводить их не нужно -- они бы только засоряли дамп.
                if (strMsg.IndexOf(' ') >= 0)
                {
                    try { I18n.RecordUntranslated("LOG", strMsg); } catch { }
                    // Заодно ловим смешанные строки: одна кириллица в них уже есть,
                    // поэтому RecordUntranslated их молча выбрасывал.
                    try { I18n.RecordMixed("LOG_MIXED", strMsg); } catch { }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[i18n] CondOwnerLogMessagePrefix error: " + ex);
            }
            return true;
        }

        private static readonly Dictionary<string, string> ObjectiveTranslations = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static bool _objectivesLoaded;

        public static void EnsureObjectiveTranslationsLoaded()
        {
            if (_objectivesLoaded) return;
            _objectivesLoaded = true;
            try
            {
                var path = System.IO.Path.Combine(Plugin.DataDir.Value, "langs", LangPack.Code, "data", "tutorial_objectives.json");
                if (System.IO.File.Exists(path))
                {
                    var json = System.IO.File.ReadAllText(path);
                    using var doc = System.Text.Json.JsonDocument.Parse(json);
                    foreach (var prop in doc.RootElement.EnumerateObject())
                    {
                        string key = prop.Name;
                        if (key.StartsWith("\"") && key.EndsWith("\""))
                        {
                            key = key.Substring(1, key.Length - 2);
                            key = key.Replace("\\\"", "\"");
                        }
                        // Beats whose ObjectiveName/Desc is literally "" (CrowbarHallwayStart et al.)
                        // were extracted as the key "\"\"", which unquotes to the empty string. An
                        // empty key makes the substring pass below call Replace("", ...), which
                        // throws -- silently killing every translation after the first miss.
                        if (key.Length == 0) continue;
                        ObjectiveTranslations[key] = prop.Value.GetString();
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[i18n] EnsureObjectiveTranslationsLoaded failed: " + ex.Message);
            }
        }

        public static string TranslateObjectiveText(string text)
        {
            if (string.IsNullOrEmpty(text) || !LangPack.Active || !string.Equals(LangPack.Code, "ru", StringComparison.OrdinalIgnoreCase))
                return text;

            EnsureObjectiveTranslationsLoaded();

            if (ObjectiveTranslations.TryGetValue(text, out var direct))
                return direct;

            var res = text;
            foreach (var kv in ObjectiveTranslations)
            {
                if (kv.Key.Length == 0) continue;   // Replace("") throws; see loader above
                if (res.Contains(kv.Key))
                    res = res.Replace(kv.Key, kv.Value);
            }
            return res;
        }

        // For a tutorial panel, re-derive both labels from the beat's TUT_* keys and repaint.
        // Used by BOTH SetData and RefreshText: the panel can be painted from an Objective whose
        // strDisplayDesc is still the raw English (a save restores it verbatim, and AddObjective
        // may build the panel before any model-level fix-up runs), and RefreshText repaints from
        // the beat directly. Re-running the lookup here makes the view correct no matter which
        // order those happened in. Returns false when this is not a tutorial panel, so the caller
        // falls back to the literal-catalogue path used by plot objectives.
        private static bool TryRepaintTutorialPanel(Ostranauts.Objectives.ObjectivePanel instance)
        {
            var tr = Traverse.Create(instance);
            var objective = tr.Field("_objective").GetValue<Ostranauts.Objectives.Objective>();
            if (objective == null || objective.TutorialBeat == null) return false;

            ApplyTutorialObjectiveTranslation(objective.TutorialBeat, objective);

            var txtTitle = tr.Field("_txtTitle").GetValue<TMPro.TextMeshProUGUI>();
            if (txtTitle != null && !string.IsNullOrEmpty(objective.strDisplayName))
            {
                FontFallback.EnsureCyrillicFont(txtTitle);
                txtTitle.text = objective.strDisplayName;
            }
            var txtDesc = tr.Field("_txtDescription").GetValue<TMPro.TextMeshProUGUI>();
            if (txtDesc != null && !string.IsNullOrEmpty(objective.strDisplayDesc))
            {
                FontFallback.EnsureCyrillicFont(txtDesc);
                txtDesc.text = objective.strDisplayDesc;
            }
            return true;
        }

        // ObjectivePanel.SetData & RefreshText -> localizes objectives list entries in PDA
        public static void ObjectivePanelSetDataPostfix(Ostranauts.Objectives.ObjectivePanel __instance)
        {
            if (!LangPack.Active || __instance == null) return;
            try
            {
                if (TryRepaintTutorialPanel(__instance)) return;

                if (!string.Equals(LangPack.Code, "ru", StringComparison.OrdinalIgnoreCase)) return;
                var tr = Traverse.Create(__instance);
                var txtTitle = tr.Field("_txtTitle").GetValue<TMPro.TextMeshProUGUI>();
                var txtDesc = tr.Field("_txtDescription").GetValue<TMPro.TextMeshProUGUI>();
                if (txtTitle != null && !string.IsNullOrEmpty(txtTitle.text))
                {
                    FontFallback.EnsureCyrillicFont(txtTitle);
                    txtTitle.text = TranslateObjectiveText(txtTitle.text);
                }
                if (txtDesc != null && !string.IsNullOrEmpty(txtDesc.text))
                {
                    FontFallback.EnsureCyrillicFont(txtDesc);
                    txtDesc.text = TranslateObjectiveText(txtDesc.text);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[i18n] ObjectivePanelSetDataPostfix failed: " + ex.Message);
            }
        }

        // ObjectivePanel.RefreshText runs on every input-device change and repaints BOTH labels
        // straight from TutorialBeat.ObjectiveName/ObjectiveDesc -- raw English, bypassing the
        // translated strDisplayName/strDisplayDesc. Falling through to the literal-catalogue
        // lookup below can only rescue the title: ObjectiveDesc arrives with the input glyph
        // already spliced in, so the runtime string never equals any catalogue key (the catalogue
        // stores the C# source expression). That mismatch is exactly the "translated title over
        // English description" state. So for tutorial objectives, re-run the TUT_* lookup for the
        // beat -- which also re-resolves the glyphs for the device that just changed -- and repaint
        // from the objective instead. Non-tutorial panels keep the old catalogue path.
        public static void ObjectivePanelRefreshTextPostfix(Ostranauts.Objectives.ObjectivePanel __instance)
        {
            if (!LangPack.Active || (UnityEngine.Object)(object)__instance == (UnityEngine.Object)null) return;
            try
            {
                if (!TryRepaintTutorialPanel(__instance))
                    ObjectivePanelSetDataPostfix(__instance);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[i18n] ObjectivePanelRefreshTextPostfix failed: " + ex.Message);
            }
        }

        public static void ObjectivePlotPanelSetDataPostfix(Ostranauts.Objectives.ObjectivePlotPanel __instance)
        {
            if (!LangPack.Active || __instance == null || !string.Equals(LangPack.Code, "ru", StringComparison.OrdinalIgnoreCase)) return;
            try
            {
                var tr = Traverse.Create(__instance);
                var txtTitle = tr.Field("_txtTitle").GetValue<TMPro.TextMeshProUGUI>();
                var txtDesc = tr.Field("_txtDescription").GetValue<TMPro.TextMeshProUGUI>();
                if (txtTitle != null && !string.IsNullOrEmpty(txtTitle.text))
                {
                    FontFallback.EnsureCyrillicFont(txtTitle);
                    txtTitle.text = TranslateObjectiveText(txtTitle.text);
                }
                if (txtDesc != null && !string.IsNullOrEmpty(txtDesc.text))
                {
                    FontFallback.EnsureCyrillicFont(txtDesc);
                    txtDesc.text = TranslateObjectiveText(txtDesc.text);
                }
            }
            catch { }
        }

        // Interaction.FailReasons -> translate hardcoded English failure strings
        public static void FailReasonsPostfix(ref string __result)
        {
            if (!LangPack.Active || !string.Equals(LangPack.Code, "ru", StringComparison.OrdinalIgnoreCase)) return;
            if (string.IsNullOrEmpty(__result)) return;
            try
            {
                __result = __result
                    .Replace(" Missing item x", " Не хватает предметов x")
                    .Replace(" Missing item: ", " Не хватает предмета: ")
                    .Replace(" Item present but, ", " Предмет есть, но: ")
                    .Replace(" x Not Enough: ", " x недостаточно: ")
                    .Replace(" Item present but, Not Enough: ", " Предмет есть, но мало: ")
                    .Replace(" We are ", " Мы: ")
                    .Replace(" Target is ", " Цель: ")
                    .Replace(" Room is ", " Помещение: ")
                    .Replace(" 3rd party is ", " Третья сторона: ")
                    .Replace("Невозможно выполнить.", "Невозможно выполнить.")
                    .Replace("Can't do this.", "Невозможно выполнить.");

                // "Is " -- префикс списка спецификаций из CondTrigger.RulesInfo, а не
                // часть фразы. Раньше правило снимало его только перед латиницей,
                // поэтому в панелях оставалось "Is Ручной, Клин".
                __result = System.Text.RegularExpressions.Regex.Replace(
                    __result, @"\bIs (?=[А-Яа-яЁёA-Za-z])", "");
                // Список спецификаций склеен английским союзом: "А, Б, and В".
                __result = __result.Replace(", and ", " и ");
                // Склейка частей оставляет двойные пробелы ("выполнить.  Не хватает"),
                // в панели это видно как лишний отступ.
                __result = System.Text.RegularExpressions.Regex.Replace(__result, @" {2,}", " ");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[i18n] FailReasonsPostfix failed: " + ex.Message);
            }
        }

        // GUIReactor.Awake -> translate fusion reactor Chinese/English panel labels
        public static void GUIReactorAwakePostfix(GUIReactor __instance)
        {
            if (!LangPack.Active || !string.Equals(LangPack.Code, "ru", StringComparison.OrdinalIgnoreCase)) return;
            try
            {
                var texts = __instance.GetComponentsInChildren<Text>(true);
                if (texts != null)
                {
                    foreach (var t in texts)
                    {
                        if (t == null || string.IsNullOrEmpty(t.text)) continue;
                        t.text = TranslateReactorText(t.text);
                    }
                }
                var tmpTexts = __instance.GetComponentsInChildren<TMP_Text>(true);
                if (tmpTexts != null)
                {
                    foreach (var t in tmpTexts)
                    {
                        if (t == null || string.IsNullOrEmpty(t.text)) continue;
                        FontFallback.EnsureCyrillicFont(t);
                        t.text = TranslateReactorText(t.text);
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[i18n] GUIReactorAwakePostfix failed: " + ex.Message);
            }
        }

        private static string TranslateReactorText(string orig)
        {
            if (string.IsNullOrEmpty(orig)) return orig;
            var s = orig.Trim();
            if (_reactorDict.TryGetValue(s, out var tr)) return tr;
            if (_reactorDict.TryGetValue(orig, out var trExact)) return trExact;
            return orig;
        }

        private static readonly Dictionary<string, string> _reactorDict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "初始化 / IGNITION SEQUENCE", "ЗАПУСК / ПОСЛЕДОВАТЕЛЬНОСТЬ" },
            { "1. 母线 / PWR BUS", "1. СЕТЬ / PWR BUS" },
            { "2. 炉腔泄压 / CORE PURGE", "2. ПРОДУВКА / CORE PURGE" },
            { "3. 激光电容器 / LAS CAP", "3. КОНДЕНСАТОР / LAS CAP" },
            { "4. 激光校准 / LAS ALIGN", "4. ЮСТИРОВКА / LAS ALIGN" },
            { "5. 靶丸给料 / PELL FEED", "5. ПОДАЧА ТОПЛИВА / PELL FEED" },
            { "6. 低温 / CRYO", "6. КРИОГЕНИКА / CRYO" },
            { "7. 燃油管制 / FUEL REG", "7. РЕГУЛЯТОР / FUEL REG" },
            { "8. 磁场线圈 / FIELD COILS", "8. КАТУШКИ / FIELD COILS" },
            { "9. 发电机 / MHD", "9. МГД-ГЕНЕРАТОР / MHD" },
            { "10. 点火 / IGNITION", "10. ЗАЖИГАНИЕ / IGNITION" },
            { "功率 / POWER (TW)", "МОЩНОСТЬ / POWER (TW)" },
            { "炉腔温度\nCORE TEMP\n(MeV)", "ТЕМПЕРАТУРА В РЕАКТОРЕ / CORE TEMP (MeV)" },
            { "炉腔温度 / CORE TEMP", "ТЕМПЕРАТУРА / CORE TEMP" },
            { "炉腔负压 / CORE PRESSURE", "ДАВЛЕНИЕ В РЕАКТОРЕ / CORE PRESSURE" },
            { "电容器充电 / CAPACITOR CHARGE", "ЗАРЯД КОНДЕНСАТОРОВ / CAPACITOR CHARGE" },
            { "燃料 / FUEL", "ТОПЛИВО / FUEL" },
            { "磁场线圈 / FIELD COILS", "МАГНИТНЫЕ КАТУШКИ / FIELD COILS" },
            { "点火\nIGNITION", "ЗАЖИГАНИЕ\nIGNITION" },
            { "点火 / IGNITION", "ЗАЖИГАНИЕ / IGNITION" },
            { "电池\nBATT.\n(%)", "АКБ\nBATT.\n(%)" },
            { "电池 / BATT.", "АКБ / BATT." },
            { "流量\nFLOW", "РАСХОД\nFLOW" },
            { "流量 / FLOW", "РАСХОД / FLOW" },
            { "总电力\nTOTAL", "ВСЕГО\nTOTAL" },
            { "总电力 / TOTAL", "ВСЕГО / TOTAL" },
            { "聚变炉\nFUS", "РЕАКТОР\nFUS" },
            { "聚变炉 / FUS", "РЕАКТОР / FUS" },
            { "磁流机\nMHD", "МГД\nMHD" },
            { "磁流机 / MHD", "МГД / MHD" },
            { "推进器\nTHR", "ДВИГ.\nTHR" },
            { "推进器 / THR", "ДВИГ. / THR" },
            { "配荷\nLOAD", "НАГРУЗКА\nLOAD" },
            { "配荷 / LOAD", "НАГРУЗКА / LOAD" },
            { "推进器 / THRUST", "ТЯГА / THRUST" },
            { "循环 / CYCLE", "ЦИКЛ / CYCLE" },
            { "开启 / OPEN", "ОТКРЫТО / OPEN" },
            { "关/ CLOSED", "ЗАКРЫТО / CLOSED" },
            { "关 / CLOSED", "ЗАКРЫТО / CLOSED" },
            { "关/ OFF", "ВЫКЛ / OFF" },
            { "关 / OFF", "ВЫКЛ / OFF" },
            { "活性 / ACTIVE", "АКТИВНО / ACTIVE" },
            { "低温\nCRYO", "КРИО\nCRYO" },
            { "低温 / CRYO", "КРИО / CRYO" },
            { "前置\nFWD", "ПЕРЕД\nFWD" },
            { "前置 / FWD", "ПЕРЕД / FWD" },
            { "后\nREAR", "ЗАД\nREAR" },
            { "后 / REAR", "ЗАД / REAR" },
            { "燃料调控\nFUEL REG", "РЕГУЛ.\nFUEL REG" },
            { "燃料调控 / FUEL REG", "РЕГУЛ. / FUEL REG" },
            { "附近车站/STATION\nPROXIMITY", "СТАНЦИЯ РЯДОМ / STATION PROXIMITY" },
            { "附近车站 / STATION PROXIMITY", "СТАНЦИЯ РЯДОМ / STATION PROXIMITY" },
            { "母线 / PWR BUS", "СЕТЬ / PWR BUS" },
            { "充电 / CHRG", "ЗАРЯД / CHRG" },
            { "电池 / BATT", "АКБ / BATT" },
            { "零 / ZERO", "НОЛЬ / ZERO" },
            { "最大 / MAX", "МАКС / MAX" },
            { "真空\nVAC", "ВАКУУМ\nVAC" },
            { "粗\nROUGH", "ФОРВАК.\nROUGH" },
            { "危险\nDANGER", "ОПАСНО\nDANGER" },
            { "亏电\nEMPTY", "РАЗРЯД\nEMPTY" },
            { "就绪\nREADY", "ГОТОВО\nREADY" },
            { "X射线\nX-RAY", "РЕНТГЕН\nX-RAY" },
            { "熔蚀层\nCORE LINER", "ФУТЕРОВКА\nCORE LINER" },
            { "激光电容器\nLAS CAP", "КОНДЕНСАТОР\nLAS CAP" },
            { "激光校准\nLAS ALIGN", "ЮСТИРОВКА\nLAS ALIGN" },
            { "靶丸给料\nPELL FEED", "ПОДАЧА\nPELL FEED" },
            { "警报\nWARN", "ТРЕВОГА\nWARN" },
            { "炉腔泄压\nCORE PURGE", "ПРОДУВКА\nCORE PURGE" },
            { "粗抽 / RGH", "ФОРВАКУУМ / RGH" },
            { "涡度 / TRB", "ТУРБО / TRB" }
        };

        // The "Restore" action's interaction id is not a fixed value: the base game ships an
        // ACTUndamage* family (ACTUndamageTEMP, ACTUndamageNoSparksTEMP, ...) while the live
        // tutorial fires ACTStationNavUndamage, which exists in neither the base data nor the
        // language packs -- it is assembled at runtime. So match the stable "Undamage" stem
        // instead of enumerating ids. Ids are never translated (data files are keyed by them and
        // only strTitle/strDesc are overlaid), which is what makes this language-proof, and the
        // caller additionally requires the target to be the tutorial's own nav station, so the
        // loose stem match cannot fire on an unrelated repair action.
        private const string RestoreInteractionStem = "Undamage";

        private static readonly HashSet<string> _qabDiag = new HashSet<string>();

        // RestoreNavStation.OnQuickActionButton gates completion on `iA.strTitle == "Restore"`.
        // strTitle is a DISPLAY string that the content overlay localizes ("Восстановить"), so in
        // any non-English pack that comparison can never be true and the tutorial step is
        // unfinishable -- the translation itself breaks game progression. Re-run the same check
        // here against the interaction ID instead and complete the beat ourselves.
        public static void RestoreNavStationOnQuickActionButtonPostfix(
            Ostranauts.Core.Tutorials.RestoreNavStation __instance, GUIQuickActionButton qab)
        {
            if (!LangPack.Active || __instance == null || __instance.Finished) return;
            try
            {
                if ((UnityEngine.Object)(object)qab == (UnityEngine.Object)null) return;
                var ia = qab.IA;
                if (ia == null) return;

                var nav = CrewSimTut.playerShipNavStationRef;
                // One line per distinct interaction clicked while this beat is open: shows the ID
                // actually fired and whether the target matched, so a "trigger never fires" report
                // can be read straight off the log instead of guessed at.
                if (_qabDiag.Add(ia.strName ?? "<null>"))
                    Plugin.Log.LogInfo("[i18n] RestoreNavStation ждёт: клик id='" + (ia.strName ?? "<null>")
                        + "' title='" + (ia.strTitle ?? "<null>")
                        + "' them=" + (((UnityEngine.Object)(object)ia.objThem != (UnityEngine.Object)null) ? ia.objThem.strID : "<null>")
                        + " nav=" + (((UnityEngine.Object)(object)nav != (UnityEngine.Object)null) ? nav.strID : "<null>"));

                if (string.IsNullOrEmpty(ia.strName)
                    || ia.strName.IndexOf(RestoreInteractionStem, StringComparison.OrdinalIgnoreCase) < 0) return;
                if ((UnityEngine.Object)(object)ia.objThem == (UnityEngine.Object)null
                    || (UnityEngine.Object)(object)nav == (UnityEngine.Object)null) return;
                if (ia.objThem.strID != nav.strID) return;

                __instance.Finished = true;
                Plugin.Log.LogInfo("[i18n] RestoreNavStation: завершено по ID взаимодействия '"
                    + ia.strName + "' (локализованный strTitle обошёл ванильную проверку)");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[i18n] RestoreNavStationOnQuickActionButtonPostfix: " + ex.Message);
            }
        }
        public static void GUIGameCreditsInitPostfix() {}
    }
}
