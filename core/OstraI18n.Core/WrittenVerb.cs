using System;
using System.Collections.Generic;

namespace OstraI18n.Core
{
    /// Падеж, который требует ГЛАГОЛ, уже стоящий в тексте перед токеном-объектом.
    ///
    /// Зачем. В английском объект и субъект не различаются формой слова, поэтому
    /// движок передаёт голый токен "[them]" и в шаблоне не зашито, в каком падеже
    /// стоит дополнение. По-русски «успокаивает вы» вместо «успокаивает вас»
    /// получалось именно из-за этого: категории у токена нет, падеж никто не
    /// назначил, и подставлялся именительный.
    ///
    /// Правило. Если прямо перед токеном в уже собранном тексте стоит известная
    /// форма русского глагола, дополнение к нему почти всегда винительное
    /// («вижу его», «успокаивает вас», «устанавливает баллон»). Глаголы с другим
    /// управлением объявляют падеж в verbs.json ("case": "dat" -- «жалуется
    /// вам», «помогает ему»).
    ///
    /// Языково-нейтрально: самих глаголов и падежей в коде нет, всё приходит
    /// данными пака. Core-only, без BepInEx, поэтому проверяется тестами.
    public static class WrittenVerb
    {
        /// Падеж дополнения по умолчанию: винительный.
        public const string DefaultCase = "acc";

        /// Падеж, который требует глагол, форма которого стоит последним словом
        /// в тексте. false -- последнее слово не глагол (или текста ещё нет),
        /// и падеж назначать нельзя.
        public static bool TryResolve(
            string outputSoFar,
            IReadOnlyDictionary<string, string> governments,
            out string caseCode)
        {
            caseCode = null;
            if (string.IsNullOrEmpty(outputSoFar) || governments == null || governments.Count == 0) return false;
            string last = LastWord(outputSoFar);
            if (last == null) return false;
            string governed;
            if (!governments.TryGetValue(last, out governed)) return false;
            caseCode = string.IsNullOrEmpty(governed) ? DefaultCase : governed;
            return true;
        }


        /// Расширенный разбор: спрягаемые формы (таблица управления из
        /// verbs.json), затем инфинитивы из таблицы пака. Инфинитивов в
        /// verbs.json нет, а в шаблонах дополнение часто стоит именно после них
        /// («собираетесь установить [them]»), поэтому падеж для них задаётся
        /// отдельной таблицей: по умолчанию винительный, исключения -- данные.
        /// Хвостовой эвристики здесь нет намеренно: «смерть», «ночь», «смерти»
        /// оканчиваются как инфинитивы, и угадывание давало бы ложный падеж.
        public static bool TryResolve(
            string outputSoFar,
            IReadOnlyDictionary<string, string> governments,
            IReadOnlyDictionary<string, string> extraCases,
            out string caseCode)
        {
            if (TryResolve(outputSoFar, governments, out caseCode)) return true;
            caseCode = null;
            string last = LastWord(outputSoFar);
            if (last == null || extraCases == null) return false;
            string explicitCase;
            if (!extraCases.TryGetValue(last, out explicitCase) || string.IsNullOrEmpty(explicitCase)) return false;
            caseCode = explicitCase;
            return true;
        }

        /// Последнее слово текста без хвостовой пунктуации и пробелов.
        /// Дефис внутри слова -- часть слова («из-за», «кто-то»), апостроф тоже.
        public static string LastWord(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            int i = text.Length - 1;
            while (i >= 0 && !char.IsLetter(text[i]) && text[i] != '-') i--;
            if (i < 0) return null;
            int end = i + 1;
            while (i >= 0 && (char.IsLetter(text[i]) || text[i] == '-' || text[i] == '\'')) i--;
            int start = i + 1;
            if (start >= end) return null;
            return text.Substring(start, end - start).ToLowerInvariant();
        }
    }
}
