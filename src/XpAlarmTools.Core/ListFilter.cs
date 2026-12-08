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

        /// <summary>The state levels to show; all of them when nothing is set.</summary>
        public HashSet<int> States { get; } = new HashSet<int>(FilterChoice.States.Select(s => s.Level));

        public HashSet<int> Priorities { get; } = new HashSet<int>(FilterChoice.Priorities.Select(p => p.Level));

        public bool IsEmpty => States.Count == FilterChoice.States.Count && Priorities.Count == FilterChoice.Priorities.Count;

        public void Clear()
        {
            States.UnionWith(FilterChoice.States.Select(s => s.Level));
            Priorities.UnionWith(FilterChoice.Priorities.Select(p => p.Level));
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
}
