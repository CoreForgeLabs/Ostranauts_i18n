using System;
using System.Collections.Generic;

namespace OstraI18n.Core
{
    /// Пометки на глагольном токене: «[us-goes@pf]» -- совершенный вид,
    /// «[us-goes@ipf]» -- несовершенный, «[us-goes@imp]» -- повелительное
    /// наклонение. Разбор пометки и выбор парадигмы живут здесь, чтобы их
    /// можно было проверить без игры (core/OstraI18n.Core.Tests).
    public static class VerbModifiers
    {
        public const string Imperative = "imp";
        public const string Perfective = "pf";
        public const string Imperfective = "ipf";

        /// <summary>Пометка в конце ключа: "goes@pf" -> modifier "pf", base "goes".</summary>
        public static string SplitKey(string key, out string modifier)
        {
            modifier = null;
            if (string.IsNullOrEmpty(key)) return key;
            var at = key.IndexOf('@');
            if (at < 0 || at == key.Length - 1) return key;
            var tail = key.Substring(at + 1).Trim();
            if (tail.Equals(Imperative, StringComparison.OrdinalIgnoreCase)
                || tail.Equals(Perfective, StringComparison.OrdinalIgnoreCase)
                || tail.Equals(Imperfective, StringComparison.OrdinalIgnoreCase))
            {
                modifier = tail.ToLowerInvariant();
                return key.Substring(0, at);
            }
            return key;   // "@у" и прочие падежи -- это не глагольная пометка
        }

        /// <summary>
        /// Ключ, по которому реально берётся парадигма: при @pf/@ipf -- видовая
        /// пара из verbs.json (AspectKey), иначе сам ключ.
        /// </summary>
        public static string ResolveAspectKey(IDictionary<string, VerbForms> verbs, string baseKey, string modifier)
        {
            if (string.IsNullOrEmpty(baseKey) || string.IsNullOrEmpty(modifier)) return baseKey;
            if (!(modifier.Equals(Perfective, StringComparison.OrdinalIgnoreCase)
                || modifier.Equals(Imperfective, StringComparison.OrdinalIgnoreCase))) return baseKey;
            VerbForms vf;
            if (verbs == null || !verbs.TryGetValue(baseKey, out vf) || vf == null) return baseKey;
            if (string.IsNullOrEmpty(vf.AspectKey)) return baseKey;

            // Ссылка «aspect» стоит у ОБЕИХ сторон пары, поэтому направление
            // выбирается по виду ключа: просили совершенный -- идём туда, где
            // aspectKind = "pf"; просили несовершенный -- остаёмся или идём
            // к "impf"-стороне. Нет нужной стороны -- остаёмся на своих формах.
            var want = modifier.Equals(Perfective, StringComparison.OrdinalIgnoreCase) ? "pf" : "impf";
            if (string.Equals(vf.AspectKind, want, StringComparison.OrdinalIgnoreCase)) return baseKey;
            VerbForms partner;
            if (verbs.TryGetValue(vf.AspectKey, out partner) && partner != null
                && string.Equals(partner.AspectKind, want, StringComparison.OrdinalIgnoreCase))
                return vf.AspectKey;
            return baseKey;
        }

        /// <summary>Форма повелительного наклонения: [к одному, к нескольким].</summary>
        public static bool TryImperative(VerbForms vf, bool plural, out string form)
        {
            form = null;
            var imp = vf != null ? vf.Imp : null;
            if (imp != null && imp.Length > 0)
            {
                form = imp[plural && imp.Length > 1 ? 1 : 0];
                return !string.IsNullOrEmpty(form);
            }
            // Фолбэк: у глагола нет "imp" в verbs.json -- берём настоящий вид
            // 2-го лица, чтобы текст не пропал. Вызывающий пишет об этом
            // предупреждение один раз на ключ.
            return false;
        }
    }
}
