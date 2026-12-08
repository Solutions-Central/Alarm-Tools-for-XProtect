using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace XpAlarmTools.Core
{
    /// <summary>
    /// One choice in "Keep For". Type and units are what XProtect's evidence lock API takes
    /// (retentionType Days / Weeks / Months / Years / Indefinite / UserDefined, per Milestone's REST reference).
    /// Which choices a user may pick is set by their role's evidence lock profile; the server refuses others.
    /// </summary>
    public sealed class RetentionChoice
    {
        /// <summary>The expiry XProtect itself reports for an indefinite lock.</summary>
        public static readonly DateTime IndefiniteExpiry = new DateTime(9999, 12, 31, 22, 59, 59, DateTimeKind.Utc).AddTicks(9999999);

        public RetentionChoice(string label, string type, int units)
        {
            Label = label;
            Type = type;
            Units = units;
        }

        public string Label { get; }

        public string Type { get; }

        public int Units { get; }

        public bool IsUntilDate => Type == "UserDefined";

        public bool IsIndefinite => Type == "Indefinite";

        public static IReadOnlyList<RetentionChoice> All { get; } = new[]
        {
            new RetentionChoice("1 Day", "Days", 1),
            new RetentionChoice("3 Days", "Days", 3),
            new RetentionChoice("1 Week", "Weeks", 1),
            new RetentionChoice("2 Weeks", "Weeks", 2),
            new RetentionChoice("1 Month", "Months", 1),
            new RetentionChoice("3 Months", "Months", 3),
            new RetentionChoice("6 Months", "Months", 6),
            new RetentionChoice("1 Year", "Years", 1),
            new RetentionChoice("Indefinitely", "Indefinite", -1),
            new RetentionChoice("Until a Date", "UserDefined", 0),
        };

        /// <summary>The choice selected when the dialog opens.</summary>
        public static RetentionChoice Default => All[4];

        /// <summary>
        /// The choices an evidence lock profile offers. XProtect lists them as "Type;Units" text, e.g.
        /// "Days;1 | Weeks;1 | Month;1 | Years;1 | Indefinite;-1 | UserDefined;-1 | Years;2 | Years;5" (note "Month").
        /// Shortest first, then Indefinitely, then Until a Date. Empty when nothing can be read.
        /// </summary>
        public static IReadOnlyList<RetentionChoice> FromProfile(IEnumerable<string> options)
        {
            var found = new List<RetentionChoice>();
            foreach (string option in options ?? Enumerable.Empty<string>())
            {
                RetentionChoice? choice = FromProfileOption(option);
                if (choice != null && !found.Any(c => c.Type == choice.Type && c.Units == choice.Units)) found.Add(choice);
            }

            return found.OrderBy(c => c.SortDays).ToList();
        }

        public static RetentionChoice? FromProfileOption(string? option)
        {
            string[] parts = (option ?? string.Empty).Split(';');
            if (parts.Length < 1) return null;
            string word = parts[0].Trim().ToLowerInvariant();
            int units = parts.Length > 1 && int.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int u) ? u : 1;
            switch (word)
            {
                case "day": case "days": return units > 0 ? new RetentionChoice(Count(units, "Day"), "Days", units) : null;
                case "week": case "weeks": return units > 0 ? new RetentionChoice(Count(units, "Week"), "Weeks", units) : null;
                case "month": case "months": return units > 0 ? new RetentionChoice(Count(units, "Month"), "Months", units) : null;
                case "year": case "years": return units > 0 ? new RetentionChoice(Count(units, "Year"), "Years", units) : null;
                case "indefinite": return new RetentionChoice("Indefinitely", "Indefinite", -1);
                case "userdefined": return new RetentionChoice("Until a Date", "UserDefined", 0);
                default: return null;
            }
        }

        private static string Count(int units, string noun) => units.ToString(CultureInfo.InvariantCulture) + " " + noun + (units == 1 ? string.Empty : "s");

        private double SortDays
        {
            get
            {
                switch (Type)
                {
                    case "Days": return Units;
                    case "Weeks": return Units * 7;
                    case "Months": return Units * 30.5;
                    case "Years": return Units * 365.25;
                    case "Indefinite": return double.MaxValue - 1;
                    default: return double.MaxValue;
                }
            }
        }

        /// <summary>When the lock ends (UTC). untilUtc is used only for "Until a Date".</summary>
        public DateTime ExpiresUtc(DateTime nowUtc, DateTime? untilUtc)
        {
            switch (Type)
            {
                case "Days": return nowUtc.AddDays(Units);
                case "Weeks": return nowUtc.AddDays(7 * Units);
                case "Months": return nowUtc.AddMonths(Units);
                case "Years": return nowUtc.AddYears(Units);
                case "Indefinite": return IndefiniteExpiry;
                default: return untilUtc ?? nowUtc;
            }
        }

        public override string ToString() => Label;

        /// <summary>How many ways <see cref="TypeJson"/> can write the type.</summary>
        public const int TypeStyles = 3;

        /// <summary>
        /// The retention type as a JSON value, in one of the forms XProtect uses: 0 = "Months" (Milestone's REST
        /// reference), 1 = "months" (lower camel case, as XProtect's REST device types are written), 2 = 3 (the
        /// number of XProtect's RetentionOptionType: Unused 0, Days 1, Weeks 2, Months 3, Years 4, UserDefined 5,
        /// Indefinite 6). A server that rejects one form as an unknown value creates nothing, so the next is tried.
        /// </summary>
        public string TypeJson(int style)
        {
            switch (style)
            {
                case 1: return "\"" + char.ToLowerInvariant(Type[0]) + Type.Substring(1) + "\"";
                case 2: return TypeNumber.ToString(CultureInfo.InvariantCulture);
                default: return "\"" + Type + "\"";
            }
        }

        public int TypeNumber
        {
            get
            {
                switch (Type)
                {
                    case "Days": return 1;
                    case "Weeks": return 2;
                    case "Months": return 3;
                    case "Years": return 4;
                    case "UserDefined": return 5;
                    case "Indefinite": return 6;
                    default: return 0;
                }
            }
        }
    }

    /// <summary>What the Create Evidence Lock dialog starts with, and the checks before it may be sent.</summary>
    public static class EvidenceLockPlan
    {
        public const int MaxHeaderLength = 100;

        /// <summary>
        /// The stretch to lock: from the earliest alarm minus the "before" time to the latest alarm plus the "after"
        /// time, so one lock covers every selected alarm.
        /// </summary>
        public static (DateTime FromUtc, DateTime ToUtc) Interval(IEnumerable<DateTime> alarmTimesUtc, ExportWindow window)
        {
            var times = (alarmTimesUtc ?? Enumerable.Empty<DateTime>()).ToList();
            if (times.Count == 0) throw new ArgumentException("No alarm times.", nameof(alarmTimesUtc));
            return (window.From(times.Min()), window.To(times.Max()));
        }

        /// <summary>"Door Forced Open", or "3 Alarms: Door Forced Open, Motion and 1 More".</summary>
        public static string Header(IReadOnlyList<string> names, bool events)
        {
            var distinct = (names ?? Array.Empty<string>()).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).Distinct().ToList();
            int count = names?.Count ?? 0;
            string noun = events ? "Events" : "Alarms";
            string text;
            if (count <= 1) text = distinct.FirstOrDefault() ?? (events ? "Event" : "Alarm");
            else if (distinct.Count == 0) text = count + " " + noun;
            else if (distinct.Count == 1) text = count + " " + noun + ": " + distinct[0];
            else if (distinct.Count == 2) text = count + " " + noun + ": " + distinct[0] + " and " + distinct[1];
            else text = count + " " + noun + ": " + distinct[0] + ", " + distinct[1] + " and " + (distinct.Count - 2) + " More";
            return text.Length <= MaxHeaderLength ? text : text.Substring(0, MaxHeaderLength - 1) + "…";
        }

        /// <summary>The problems that stop the lock being sent, in the order the dialog shows them; empty when it may go.</summary>
        public static IReadOnlyList<string> Problems(string header, DateTime fromUtc, DateTime toUtc, int cameras, RetentionChoice? keep, DateTime? untilUtc, DateTime nowUtc)
        {
            var problems = new List<string>();
            if (string.IsNullOrWhiteSpace(header)) problems.Add("Give the evidence lock a header.");
            else if (header.Trim().Length > MaxHeaderLength) problems.Add("Keep the header to " + MaxHeaderLength + " characters.");
            if (toUtc <= fromUtc) problems.Add("The end must be after the start.");
            if (cameras <= 0) problems.Add("Choose at least one camera.");
            if (keep == null) problems.Add("Choose how long to keep it.");
            else if (keep.IsUntilDate && (untilUtc == null || untilUtc.Value <= nowUtc)) problems.Add("Choose a date in the future to keep it until.");
            return problems;
        }

        /// <summary>"10:42:18 AM · Door Forced Open · Lobby Entrance Door", one line per alarm, for the description.</summary>
        public static string DescriptionLine(DateTime localTime, string name, string source) =>
            localTime.ToString("g", CultureInfo.CurrentCulture) + " · " + (string.IsNullOrWhiteSpace(name) ? "Alarm" : name.Trim())
            + (string.IsNullOrWhiteSpace(source) ? string.Empty : " · " + source.Trim());
    }
}
