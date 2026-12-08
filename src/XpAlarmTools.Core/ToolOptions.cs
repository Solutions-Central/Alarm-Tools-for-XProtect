using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace XpAlarmTools.Core
{
    /// <summary>What a colour rule looks at in a row of the alarm list.</summary>
    public enum RuleField
    {
        Message,
        Source,
        Name,
        Priority,
        State,
        Owner,
    }

    public enum RuleMatch
    {
        Is,
        Contains,
        StartsWith,
    }

    public enum RuleScope
    {
        AlarmsAndEvents,
        Alarms,
        Events,
    }

    /// <summary>A named text colour an operator can choose.</summary>
    public sealed class RuleColor
    {
        private RuleColor(string name, string hex)
        {
            Name = name;
            Hex = hex;
        }

        public string Name { get; }

        /// <summary>"#RRGGBB", readable on the Smart Client's dark rows.</summary>
        public string Hex { get; }

        public static IReadOnlyList<RuleColor> All { get; } = new[]
        {
            new RuleColor("Red", "#FF5C61"),
            new RuleColor("Amber", "#FFC647"),
            new RuleColor("Green", "#5CD68A"),
            new RuleColor("Blue", "#68AEE0"),
            new RuleColor("Purple", "#C792EA"),
            new RuleColor("Grey", "#9AA0A6"),
        };

        public static RuleColor ByName(string? name) => All.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)) ?? All[0];

        public override string ToString() => Name;
    }

    /// <summary>"When Message contains Door Forced, colour the row Red (alarms and events)".</summary>
    public sealed class ColorRule : IEquatable<ColorRule>
    {
        public ColorRule(RuleField field, RuleMatch match, string text, RuleColor color, RuleScope scope)
        {
            Field = field;
            Match = match;
            Text = (text ?? string.Empty).Trim();
            Color = color ?? RuleColor.All[0];
            Scope = scope;
        }

        public RuleField Field { get; }

        public RuleMatch Match { get; }

        public string Text { get; }

        public RuleColor Color { get; }

        public RuleScope Scope { get; }

        /// <summary>True when the rule applies to this kind of row and the row's value matches (case is ignored).</summary>
        public bool Matches(bool isEvent, Func<RuleField, string?> valueOf)
        {
            if (Text.Length == 0) return false;
            if (Scope == RuleScope.Alarms && isEvent) return false;
            if (Scope == RuleScope.Events && !isEvent) return false;
            string value = (valueOf(Field) ?? string.Empty).Trim();
            switch (Match)
            {
                case RuleMatch.Contains: return value.IndexOf(Text, StringComparison.OrdinalIgnoreCase) >= 0;
                case RuleMatch.StartsWith: return value.StartsWith(Text, StringComparison.OrdinalIgnoreCase);
                default: return string.Equals(value, Text, StringComparison.OrdinalIgnoreCase);
            }
        }

        /// <summary>"When Message Contains "Door Forced" · Red · Alarms and Events".</summary>
        public string Describe() => "When " + Field + " " + Words(Match) + " \"" + Text + "\" · " + Color.Name + " · " + Words(Scope);

        public static string Words(RuleMatch match) => match == RuleMatch.StartsWith ? "Starts With" : match.ToString();

        public static string Words(RuleScope scope) => scope == RuleScope.AlarmsAndEvents ? "Alarms and Events" : scope.ToString();

        public bool Equals(ColorRule? other) =>
            other != null && other.Field == Field && other.Match == Match && string.Equals(other.Text, Text, StringComparison.OrdinalIgnoreCase)
            && other.Color.Name == Color.Name && other.Scope == Scope;

        public override bool Equals(object? obj) => Equals(obj as ColorRule);

        public override int GetHashCode() => (int)Field * 31 + Text.ToLowerInvariant().GetHashCode();
    }

    public static class ColorRules
    {
        /// <summary>The colour of the first rule the row matches, or null to leave the row as XProtect draws it.</summary>
        public static RuleColor? Pick(IEnumerable<ColorRule> rules, bool isEvent, Func<RuleField, string?> valueOf)
        {
            foreach (ColorRule rule in rules ?? Enumerable.Empty<ColorRule>())
            {
                if (rule != null && rule.Matches(isEvent, valueOf)) return rule.Color;
            }

            return null;
        }
    }

    /// <summary>
    /// The operator's Alarm Tools settings on this PC, kept as key=value lines in one file:
    /// the export window, whether the list switches to alarms when one arrives, and the colour rules (in order).
    /// </summary>
    public sealed class ToolOptions
    {
        public ToolOptions(ExportWindow window, bool switchToAlarms, IEnumerable<ColorRule> rules, IEnumerable<string>? hidden = null,
            string? ruleLockKeep = null, string? ruleIncidentType = null, int? ruleGroupMinutes = null)
        {
            RuleGroupMinutes = GroupChoice.ByMinutes(ruleGroupMinutes ?? GroupChoice.Default.Minutes).Minutes;
            Window = window ?? ExportWindow.Default;
            SwitchToAlarms = switchToAlarms;
            Rules = (rules ?? Enumerable.Empty<ColorRule>()).Where(r => r != null && r.Text.Length > 0).ToList();
            Hidden = (hidden ?? Enumerable.Empty<string>()).Where(h => !string.IsNullOrWhiteSpace(h)).Select(h => h.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            RuleLockKeep = string.IsNullOrWhiteSpace(ruleLockKeep) ? RetentionChoice.Default.Label : ruleLockKeep!.Trim();
            RuleIncidentType = (ruleIncidentType ?? string.Empty).Trim();
        }

        public static ToolOptions Default => new ToolOptions(ExportWindow.Default, true, Array.Empty<ColorRule>());

        /// <summary>How long evidence locks made by XProtect rules are kept: a <see cref="RetentionChoice"/> label, "1 Month" unless set.</summary>
        public string RuleLockKeep { get; }

        /// <summary>The Incident Manager type (by its title) of incidents made by XProtect rules; empty = no type.</summary>
        public string RuleIncidentType { get; }

        /// <summary>
        /// How long a source's rule incident keeps taking that source's later events (rule action "Add the Event's
        /// Video to the Newest Incident From Its Source"), in minutes from when it was started: one of <see cref="GroupChoice.All"/>.
        /// </summary>
        public int RuleGroupMinutes { get; }

        /// <summary>Messages hidden from every alarm list (e.g. "Database Deleting Recordings Before Set Retention Size").</summary>
        public IReadOnlyList<string> Hidden { get; }

        public ExportWindow Window { get; }

        /// <summary>When the list shows events and an alarm comes in, switch it back to alarms. On unless turned off.</summary>
        public bool SwitchToAlarms { get; }

        public IReadOnlyList<ColorRule> Rules { get; }

        public ToolOptions With(ExportWindow? window = null, bool? switchToAlarms = null, IEnumerable<ColorRule>? rules = null, IEnumerable<string>? hidden = null,
            string? ruleLockKeep = null, string? ruleIncidentType = null, int? ruleGroupMinutes = null) =>
            new ToolOptions(window ?? Window, switchToAlarms ?? SwitchToAlarms, rules ?? Rules, hidden ?? Hidden, ruleLockKeep ?? RuleLockKeep, ruleIncidentType ?? RuleIncidentType,
                ruleGroupMinutes ?? RuleGroupMinutes);

        public string ToText()
        {
            var text = new StringBuilder(Window.ToText());
            text.Append("switchToAlarms=").Append(SwitchToAlarms ? "true" : "false").Append('\n');
            text.Append("ruleLockKeep=").Append(Escape(RuleLockKeep)).Append('\n');
            text.Append("ruleIncidentGroup=").Append(RuleGroupMinutes.ToString(CultureInfo.InvariantCulture)).Append('\n');
            if (RuleIncidentType.Length > 0) text.Append("ruleIncidentType=").Append(Escape(RuleIncidentType)).Append('\n');
            foreach (ColorRule rule in Rules)
            {
                text.Append("color=").Append(rule.Field).Append('|').Append(rule.Match).Append('|').Append(rule.Scope).Append('|')
                    .Append(rule.Color.Name).Append('|').Append(Escape(rule.Text)).Append('\n');
            }

            foreach (string message in Hidden) text.Append("hide=").Append(Escape(message)).Append('\n');
            return text.ToString();
        }

        /// <summary>Reads <see cref="ToText"/>. Anything it cannot read falls back to the default for it; bad rules are skipped.</summary>
        public static ToolOptions Parse(string? text)
        {
            ExportWindow window = ExportWindow.Parse(text);
            bool switchToAlarms = true;
            var rules = new List<ColorRule>();
            var hidden = new List<string>();
            string? lockKeep = null;
            string? incidentType = null;
            int? groupMinutes = null;
            foreach (string raw in (text ?? string.Empty).Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                int equals = line.IndexOf('=');
                if (equals <= 0) continue;
                string key = line.Substring(0, equals).Trim().ToLowerInvariant();
                string value = line.Substring(equals + 1);
                if (key == "switchtoalarms") switchToAlarms = !string.Equals(value.Trim(), "false", StringComparison.OrdinalIgnoreCase);
                else if (key == "color" && TryRule(value, out ColorRule? rule)) rules.Add(rule!);
                else if (key == "hide") hidden.Add(Unescape(value));
                else if (key == "rulelockkeep") lockKeep = Unescape(value);
                else if (key == "ruleincidenttype") incidentType = Unescape(value);
                else if (key == "ruleincidentgroup" && int.TryParse(value.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int minutes)) groupMinutes = minutes;
            }

            return new ToolOptions(window, switchToAlarms, rules, hidden, lockKeep, incidentType, groupMinutes);
        }

        private static bool TryRule(string value, out ColorRule? rule)
        {
            rule = null;
            string[] parts = value.Split(new[] { '|' }, 5);
            if (parts.Length < 5) return false;
            if (!Enum.TryParse(parts[0].Trim(), true, out RuleField field)) return false;
            if (!Enum.TryParse(parts[1].Trim(), true, out RuleMatch match)) return false;
            if (!Enum.TryParse(parts[2].Trim(), true, out RuleScope scope)) return false;
            string text = Unescape(parts[4]);
            if (text.Trim().Length == 0) return false;
            rule = new ColorRule(field, match, text, RuleColor.ByName(parts[3].Trim()), scope);
            return true;
        }

        // Rule text may hold anything an alarm message holds; only line breaks and backslashes need escaping.
        private static string Escape(string text) => text.Replace("\\", "\\\\").Replace("\n", "\\n").Replace("\r", string.Empty);

        private static string Unescape(string text)
        {
            var result = new StringBuilder();
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '\\' && i + 1 < text.Length)
                {
                    char next = text[++i];
                    result.Append(next == 'n' ? '\n' : next);
                }
                else
                {
                    result.Append(text[i]);
                }
            }

            return result.ToString();
        }
    }
}
