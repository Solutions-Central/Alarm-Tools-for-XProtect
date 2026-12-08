using System;
using System.Collections.Generic;
using System.Linq;

namespace XpAlarmTools.Core
{
    /// <summary>
    /// One condition for XProtect's alarm/event query: a target, an operator and a value, named as XProtect's
    /// own types name them (VideoOS.Platform.Proxy.Alarm.Target / Operator). Only operators XProtect's list can
    /// also check on live updates are used: Contains and NotEquals (never OneOf, which it cannot check on text).
    /// </summary>
    public sealed class FilterTerm : IEquatable<FilterTerm>
    {
        public FilterTerm(string target, string op, object value)
        {
            Target = target;
            Operator = op;
            Value = value;
        }

        public string Target { get; }

        public string Operator { get; }

        /// <summary>A string, or an int for State and Priority (XProtect unboxes those as Int32).</summary>
        public object Value { get; }

        public bool Equals(FilterTerm? other) => other != null && other.Target == Target && other.Operator == Operator && Equals(other.Value, Value);

        public override bool Equals(object? obj) => Equals(obj as FilterTerm);

        public override int GetHashCode() => (Target + "|" + Operator + "|" + Value).GetHashCode();

        public override string ToString() => Target + " " + Operator + " " + Value;

        /// <summary>
        /// Whether a row passes this condition, judged the way XProtect's own list judges live updates (text ignores
        /// case; a row without the value fails). Used to hide rows on screen that a query started before the
        /// condition was added still holds.
        /// </summary>
        public bool Allows(Func<string, object?> valueOf)
        {
            object? value = valueOf(Target);
            if (value == null) return Operator != "Equals" && Operator != "Contains";
            switch (Operator)
            {
                case "NotEquals":
                    return Value is int number ? !(value is int n && n == number) && !string.Equals(Convert.ToString(value), number.ToString(), StringComparison.Ordinal)
                        : !string.Equals(Convert.ToString(value), Convert.ToString(Value), StringComparison.OrdinalIgnoreCase);
                case "Equals":
                    return string.Equals(Convert.ToString(value), Convert.ToString(Value), StringComparison.OrdinalIgnoreCase);
                case "Contains":
                    return (Convert.ToString(value) ?? string.Empty).IndexOf(Convert.ToString(Value) ?? string.Empty, StringComparison.OrdinalIgnoreCase) >= 0;
                default:
                    return true;
            }
        }
    }

    /// <summary>A choice in the State or Priority menu: what the operator reads and the level XProtect stores.</summary>
    public sealed class FilterChoice
    {
        public FilterChoice(string label, int level)
        {
            Label = label;
            Level = level;
        }

        public string Label { get; }

        public int Level { get; }

        /// <summary>XProtect's alarm states and their fixed levels.</summary>
        public static IReadOnlyList<FilterChoice> States { get; } = new[]
        {
            new FilterChoice("New", 1),
            new FilterChoice("In Progress", 4),
            new FilterChoice("On Hold", 9),
            new FilterChoice("Closed", 11),
        };

        /// <summary>XProtect's default alarm priorities.</summary>
        public static IReadOnlyList<FilterChoice> Priorities { get; } = new[]
        {
            new FilterChoice("High", 1),
            new FilterChoice("Medium", 2),
            new FilterChoice("Low", 3),
        };
    }

    /// <summary>
    /// What the operator has set in the filter bar above one alarm list. Kept per list, so it survives the list
    /// switching between alarms and events. Hidden messages are not here: they are saved settings, shared by all
    /// lists, and passed in.
    /// </summary>
    public sealed class ListFilter
    {
        private readonly Dictionary<string, HashSet<string>> _columns = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The state levels to show; all of them when nothing is set.</summary>
        public HashSet<int> States { get; } = new HashSet<int>(FilterChoice.States.Select(s => s.Level));

        public HashSet<int> Priorities { get; } = new HashSet<int>(FilterChoice.Priorities.Select(p => p.Level));

        public bool IsEmpty => States.Count == FilterChoice.States.Count && Priorities.Count == FilterChoice.Priorities.Count && !HasColumnChoice;

        /// <summary>Something is chosen in a menu of a column another plugin supplies (Intrusion Central's Panel or Area).</summary>
        public bool HasColumnChoice => _columns.Values.Any(c => c.Count > 0);

        /// <summary>
        /// The values chosen in one supplied column's menu (the rows to show have one of them there); nothing chosen
        /// shows every row. Changing the set changes the filter.
        /// </summary>
        public HashSet<string> Chosen(string title)
        {
            if (!_columns.TryGetValue(title, out HashSet<string>? chosen))
            {
                chosen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                _columns[title] = chosen;
            }

            return chosen;
        }

        /// <summary>A copy of the supplied columns' choices, for judging rows while the operator changes them.</summary>
        public IReadOnlyList<KeyValuePair<string, HashSet<string>>> ColumnChoices() =>
            _columns.Where(c => c.Value.Count > 0)
                .OrderBy(c => c.Key, StringComparer.OrdinalIgnoreCase)
                .Select(c => new KeyValuePair<string, HashSet<string>>(c.Key, new HashSet<string>(c.Value, StringComparer.OrdinalIgnoreCase)))
                .ToList();

        /// <summary>Changes whenever a supplied column's choices change.</summary>
        public string ColumnKey => string.Join("\n", ColumnChoices().Select(c => c.Key + "=" + string.Join("|", c.Value.OrderBy(v => v, StringComparer.OrdinalIgnoreCase))));

        public void Clear()
        {
            States.UnionWith(FilterChoice.States.Select(s => s.Level));
            Priorities.UnionWith(FilterChoice.Priorities.Select(p => p.Level));
            foreach (HashSet<string> chosen in _columns.Values) chosen.Clear();
        }

        /// <summary>
        /// Whether a row passes the supplied columns' choices: in each column with something chosen, the row's value
        /// is one of them. A row without a value there (a camera's, say, under Panel) does not pass.
        /// </summary>
        public static bool ColumnsAllow(IReadOnlyList<KeyValuePair<string, HashSet<string>>> choices, Func<string, string?> valueOf)
        {
            foreach (KeyValuePair<string, HashSet<string>> column in choices)
            {
                string value = (valueOf(column.Key) ?? string.Empty).Trim();
                if (column.Value.Count > 0 && (value.Length == 0 || !column.Value.Contains(value))) return false;
            }

            return true;
        }

        /// <summary>
        /// What one supplied column's menu offers: the values of the sources that pass the choices made in the
        /// columns before it (so Area lists only the chosen panels' areas), and whatever is already chosen there so
        /// it can be unticked. In natural order: A2 before A10.
        /// </summary>
        public IReadOnlyList<string> ChoicesFor(string title, IReadOnlyList<string> titles, IEnumerable<IReadOnlyDictionary<string, string>> sources)
        {
            int position = Index(titles, title);
            var before = ColumnChoices().Where(c => position >= 0 && Index(titles, c.Key) >= 0 && Index(titles, c.Key) < position).ToList();
            var values = new HashSet<string>(Chosen(title), StringComparer.OrdinalIgnoreCase);
            foreach (IReadOnlyDictionary<string, string> source in sources ?? Enumerable.Empty<IReadOnlyDictionary<string, string>>())
            {
                if (!source.TryGetValue(title, out string? value) || string.IsNullOrWhiteSpace(value)) continue;
                if (ColumnsAllow(before, t => source.TryGetValue(t, out string? v) ? v : null)) values.Add(value.Trim());
            }

            return values.OrderBy(v => v, NaturalOrder.Instance).ToList();
        }

        /// <summary>"All", the one value chosen, or the first and how many more: "A1 - Garage +2".</summary>
        public static string ColumnSummary(ISet<string> chosen, int longest = 32)
        {
            if (chosen == null || chosen.Count == 0) return "All";
            string first = chosen.OrderBy(v => v, NaturalOrder.Instance).First();
            if (first.Length > longest) first = first.Substring(0, longest - 1).TrimEnd() + "\u2026";
            return chosen.Count == 1 ? first : first + " +" + (chosen.Count - 1);
        }

        private static int Index(IReadOnlyList<string> titles, string title)
        {
            for (int i = 0; i < titles.Count; i++)
            {
                if (string.Equals(titles[i], title, StringComparison.OrdinalIgnoreCase)) return i;
            }

            return -1;
        }

        /// <summary>"All", "None", or the chosen labels: "New, In Progress".</summary>
        public static string Summary(IReadOnlyList<FilterChoice> choices, ISet<int> chosen)
        {
            if (chosen.Count == choices.Count) return "All";
            if (chosen.Count == 0) return "None";
            return string.Join(", ", choices.Where(c => chosen.Contains(c.Level)).Select(c => c.Label));
        }

        /// <summary>
        /// The conditions to add to XProtect's own query. Every condition must hold (XProtect joins them with AND),
        /// so a state or priority the operator unticked becomes "not equal to" that level. Events have no state or
        /// priority, and XProtect's event list treats such conditions as never matching, so they are left out.
        /// </summary>
        public IReadOnlyList<FilterTerm> Terms(bool events, IEnumerable<string> hidden)
        {
            var terms = new List<FilterTerm>();
            if (!events)
            {
                foreach (FilterChoice state in FilterChoice.States.Where(s => !States.Contains(s.Level))) terms.Add(new FilterTerm("State", "NotEquals", state.Level));
                foreach (FilterChoice priority in FilterChoice.Priorities.Where(p => !Priorities.Contains(p.Level))) terms.Add(new FilterTerm("Priority", "NotEquals", priority.Level));
            }

            foreach (string message in (hidden ?? Enumerable.Empty<string>()).Where(h => !string.IsNullOrWhiteSpace(h)).Select(h => h.Trim()).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                terms.Add(new FilterTerm("Message", "NotEquals", message));
            }

            return terms;
        }
    }

    /// <summary>Text with its numbers compared as numbers, ignoring case: "A2" before "A10", "Panel 9" before "Panel 10".</summary>
    public sealed class NaturalOrder : IComparer<string>
    {
        public static readonly NaturalOrder Instance = new NaturalOrder();

        public int Compare(string? x, string? y)
        {
            x ??= string.Empty;
            y ??= string.Empty;
            int i = 0, j = 0;
            while (i < x.Length && j < y.Length)
            {
                if (char.IsDigit(x[i]) && char.IsDigit(y[j]))
                {
                    int si = i, sj = j;
                    while (i < x.Length && char.IsDigit(x[i])) i++;
                    while (j < y.Length && char.IsDigit(y[j])) j++;
                    string a = x.Substring(si, i - si).TrimStart('0'), b = y.Substring(sj, j - sj).TrimStart('0');
                    int byLength = a.Length.CompareTo(b.Length);
                    if (byLength != 0) return byLength;
                    int byDigits = string.CompareOrdinal(a, b);
                    if (byDigits != 0) return byDigits;
                }
                else
                {
                    int byChar = char.ToUpperInvariant(x[i]).CompareTo(char.ToUpperInvariant(y[j]));
                    if (byChar != 0) return byChar;
                    i++;
                    j++;
                }
            }

            int byRest = (x.Length - i).CompareTo(y.Length - j);
            return byRest != 0 ? byRest : string.Compare(x, y, StringComparison.OrdinalIgnoreCase);
        }
    }
}
