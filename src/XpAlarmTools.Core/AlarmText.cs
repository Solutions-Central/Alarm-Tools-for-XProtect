using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace XpAlarmTools.Core
{
    /// <summary>
    /// The alarm list's Message column as Alarm Tools shows it: XProtect's own wording with phrases that only add
    /// noise left out, e.g. "Door Forced Open (Access Control Events)" → "Door Forced Open". Display only: what is
    /// stored, filtered on, sorted and matched by hidden messages is XProtect's text, unchanged.
    /// </summary>
    public static class AlarmText
    {
        /// <summary>The phrases left out (any letter case), with the spaces before them.</summary>
        public static IReadOnlyList<string> LeftOut { get; } = new[] { "(Access Control Events)" };

        private static readonly Regex Phrases = new Regex(
            @"\s*(?:" + string.Join("|", LeftOut.Select(Regex.Escape)) + @")",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        /// <summary>The text without the phrases; the text as it is when nothing would be left of it.</summary>
        public static string Clean(string? text)
        {
            if (string.IsNullOrEmpty(text)) return text ?? string.Empty;
            if (text!.IndexOf('(') < 0) return text;
            string cleaned = Phrases.Replace(text, string.Empty).Trim();
            return cleaned.Length == 0 ? text : cleaned;
        }
    }
}
