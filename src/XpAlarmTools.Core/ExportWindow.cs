using System;
using System.Globalization;

namespace XpAlarmTools.Core
{
    /// <summary>
    /// How much video around each alarm or event goes on the export list: so many seconds before it and so many
    /// after. 30 seconds before and 1 minute after unless the operator changes it in the Smart Client's settings.
    /// </summary>
    public sealed class ExportWindow : IEquatable<ExportWindow>
    {
        /// <summary>One hour either side is the most the settings page allows.</summary>
        public const int MaxSeconds = 3600;

        public static readonly ExportWindow Default = new ExportWindow(30, 60);

        public ExportWindow(int beforeSeconds, int afterSeconds)
        {
            BeforeSeconds = Clamp(beforeSeconds);
            AfterSeconds = Clamp(afterSeconds);
        }

        public int BeforeSeconds { get; }

        public int AfterSeconds { get; }

        public DateTime From(DateTime at) => at.AddSeconds(-BeforeSeconds);

        /// <summary>The end of the clip. Never the same moment as its start, so a 0 / 0 setting still exports a second.</summary>
        public DateTime To(DateTime at) => at.AddSeconds(BeforeSeconds + AfterSeconds == 0 ? 1 : AfterSeconds);

        /// <summary>"30 s Before to 1 min After", for the settings page and the log.</summary>
        public string Describe() => DurationText.Of(BeforeSeconds) + " Before to " + DurationText.Of(AfterSeconds) + " After";

        /// <summary>The settings file's text: one key=value line each.</summary>
        public string ToText() =>
            "before=" + BeforeSeconds.ToString(CultureInfo.InvariantCulture) + "\n" +
            "after=" + AfterSeconds.ToString(CultureInfo.InvariantCulture) + "\n";

        /// <summary>Reads <see cref="ToText"/>. A missing, unreadable or out-of-range value falls back to the default for it.</summary>
        public static ExportWindow Parse(string? text)
        {
            int before = Default.BeforeSeconds;
            int after = Default.AfterSeconds;
            foreach (string raw in (text ?? string.Empty).Split('\n'))
            {
                string line = raw.Trim();
                int equals = line.IndexOf('=');
                if (equals <= 0) continue;
                string key = line.Substring(0, equals).Trim().ToLowerInvariant();
                if (!int.TryParse(line.Substring(equals + 1).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)) continue;
                if (value < 0 || value > MaxSeconds) continue;
                if (key == "before") before = value;
                else if (key == "after") after = value;
            }

            return new ExportWindow(before, after);
        }

        public bool Equals(ExportWindow? other) => other != null && other.BeforeSeconds == BeforeSeconds && other.AfterSeconds == AfterSeconds;

        public override bool Equals(object? obj) => Equals(obj as ExportWindow);

        public override int GetHashCode() => BeforeSeconds * 7919 + AfterSeconds;

        private static int Clamp(int seconds) => seconds < 0 ? 0 : seconds > MaxSeconds ? MaxSeconds : seconds;
    }

    public static class DurationText
    {
        /// <summary>"0 s", "45 s", "1 min", "1 min 30 s", "60 min".</summary>
        public static string Of(int seconds)
        {
            if (seconds < 60) return seconds.ToString(CultureInfo.InvariantCulture) + " s";
            int minutes = seconds / 60;
            int rest = seconds % 60;
            string text = minutes.ToString(CultureInfo.InvariantCulture) + " min";
            return rest == 0 ? text : text + " " + rest.ToString(CultureInfo.InvariantCulture) + " s";
        }

        /// <summary>
        /// Reads what an operator types for a duration: "30", "30 s", "45sec", "1 min", "2m", "1 min 30 s", "1:30".
        /// A bare number is seconds. False when it cannot be read or is over <see cref="ExportWindow.MaxSeconds"/>.
        /// </summary>
        public static bool TryParse(string? text, out int seconds)
        {
            seconds = 0;
            string s = (text ?? string.Empty).Trim().ToLowerInvariant();
            if (s.Length == 0) return false;

            int colon = s.IndexOf(':');
            if (colon > 0)
            {
                if (!int.TryParse(s.Substring(0, colon), NumberStyles.None, CultureInfo.InvariantCulture, out int m)
                    || !int.TryParse(s.Substring(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int sec) || sec > 59) return false;
                seconds = m * 60 + sec;
                return seconds <= ExportWindow.MaxSeconds;
            }

            int total = 0;
            int i = 0;
            bool any = false;
            while (i < s.Length)
            {
                while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
                if (i >= s.Length) break;
                int start = i;
                while (i < s.Length && char.IsDigit(s[i])) i++;
                if (i == start) return false;
                if (!int.TryParse(s.Substring(start, i - start), NumberStyles.None, CultureInfo.InvariantCulture, out int number) || number > ExportWindow.MaxSeconds) return false;
                while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
                int unitStart = i;
                while (i < s.Length && char.IsLetter(s[i])) i++;
                string unit = s.Substring(unitStart, i - unitStart);
                if (unit.Length == 0 || unit == "s" || unit == "sec" || unit == "secs" || unit == "second" || unit == "seconds") total += number;
                else if (unit == "m" || unit == "min" || unit == "mins" || unit == "minute" || unit == "minutes") total += number * 60;
                else return false;
                any = true;
                if (total > ExportWindow.MaxSeconds) return false;
            }

            seconds = total;
            return any;
        }
    }
}
