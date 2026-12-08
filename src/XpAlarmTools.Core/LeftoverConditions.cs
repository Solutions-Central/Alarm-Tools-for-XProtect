using System;
using System.Collections.Generic;
using System.Linq;

namespace XpAlarmTools.Core
{
    /// <summary>
    /// Conditions earlier Alarm Tools builds left in XProtect's saved alarm / event list filters.
    ///
    /// Those builds added the filter bar's conditions to XProtect's own filter object. XProtect saves that filter with
    /// the view when a list page closes, and reading it back maps each condition onto one field of its filter panel:
    /// "message is not X" became "message contains X" (events) or "message is X" (alarms), and "priority is not N"
    /// became "priority is N". The list then asked for exactly what was hidden, and showed nothing until a filter was
    /// clicked. This finds both forms so they can be taken out of the saved filters and the page on screen.
    /// </summary>
    public static class LeftoverConditions
    {
        /// <summary>The indexes of the conditions to take out, in order.</summary>
        public static IReadOnlyList<int> Find(IReadOnlyList<FilterTerm> conditions, IEnumerable<string> hidden)
        {
            var hiddenMessages = new HashSet<string>(hidden.Select(Plain).Where(h => h.Length > 0), StringComparer.OrdinalIgnoreCase);
            var found = new List<int>();
            for (int i = 0; i < conditions.Count; i++)
            {
                if (IsTheBars(conditions[i]) || IsReadBack(conditions[i], conditions, hiddenMessages)) found.Add(i);
            }

            return found;
        }

        /// <summary>XProtect's own filter never says "is not", except "state is not Closed"; the bar's conditions do.</summary>
        private static bool IsTheBars(FilterTerm c) =>
            c.Operator == "NotEquals" && (c.Target == "Message" || c.Target == "Priority" || (c.Target == "State" && !IsClosed(c.Value)));

        /// <summary>
        /// The form XProtect read a bar condition back as: a message the bar hides, or a value the same filter also
        /// excludes (both at once can only come from reading the bar's condition back).
        /// </summary>
        private static bool IsReadBack(FilterTerm c, IReadOnlyList<FilterTerm> all, HashSet<string> hiddenMessages)
        {
            if (c.Operator != "Equals" && c.Operator != "Contains") return false;
            if (c.Target == "Message" && c.Value is string text && hiddenMessages.Contains(Plain(text))) return true;
            return all.Any(o => o.Operator == "NotEquals" && o.Target == c.Target && SameValue(o.Value, c.Value));
        }

        private static bool IsClosed(object value) => value is int level ? level == 11 : string.Equals(Convert.ToString(value)?.Trim(), "11", StringComparison.Ordinal);

        private static bool SameValue(object a, object b) =>
            a is int x && b is int y ? x == y : string.Equals(Plain(Convert.ToString(a) ?? string.Empty), Plain(Convert.ToString(b) ?? string.Empty), StringComparison.OrdinalIgnoreCase);

        /// <summary>Trimmed, and without the "[[]" XProtect writes for "[" in text conditions.</summary>
        private static string Plain(string text) => (text ?? string.Empty).Replace("[[]", "[").Trim();
    }
}
