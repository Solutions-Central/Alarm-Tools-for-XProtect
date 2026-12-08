using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace XpAlarmTools.Core
{
    /// <summary>
    /// Extra columns another plugin supplies for the alarm lists: a title for each, and each of its event sources'
    /// values (Intrusion Central: "Panel" and "Area" for its points, areas and panels). Sent on XProtect's message
    /// bus as "AlarmTools.SourceColumns", plain text: "v1", the publisher's id, the titles separated by "|", then
    /// one line per source, "source|value|value" (a GUID with dashes, then one value per title). In titles and
    /// values a "\" is written "\\", a "|" "\|" and a line break "\n". Each message is the publisher's whole list.
    /// Alarm Tools asks for it with "AlarmTools.SourceColumnsRequest" (text "v1").
    /// </summary>
    public static class SourceColumns
    {
        public const string Version = "v1";

        /// <summary>One publisher's columns: their titles, and each source's values in the same order.</summary>
        public sealed class Table
        {
            public Table(IReadOnlyList<string> titles, IReadOnlyDictionary<Guid, IReadOnlyList<string>> rows)
            {
                Titles = titles;
                Rows = rows;
            }

            public IReadOnlyList<string> Titles { get; }

            public IReadOnlyDictionary<Guid, IReadOnlyList<string>> Rows { get; }

            /// <summary>The source's value under this title; empty when it has none.</summary>
            public string ValueOf(Guid source, string title)
            {
                int column = -1;
                for (int i = 0; i < Titles.Count; i++)
                {
                    if (string.Equals(Titles[i], title, StringComparison.OrdinalIgnoreCase)) { column = i; break; }
                }

                return column >= 0 && Rows.TryGetValue(source, out IReadOnlyList<string>? values) && column < values.Count ? values[column] : string.Empty;
            }
        }

        public static string Write(Guid publisher, IReadOnlyList<string> titles, IEnumerable<KeyValuePair<Guid, IReadOnlyList<string>>> rows)
        {
            var text = new StringBuilder();
            text.Append(Version).Append('\n').Append(publisher.ToString("D")).Append('\n');
            text.Append(string.Join("|", (titles ?? Array.Empty<string>()).Select(Escape))).Append('\n');
            foreach (var row in rows ?? Enumerable.Empty<KeyValuePair<Guid, IReadOnlyList<string>>>())
            {
                if (row.Key == Guid.Empty || row.Value == null || row.Value.All(string.IsNullOrWhiteSpace)) continue;
                text.Append(row.Key.ToString("D"));
                foreach (string value in row.Value) text.Append('|').Append(Escape(value ?? string.Empty));
                text.Append('\n');
            }

            return text.ToString();
        }

        /// <summary>Reads <see cref="Write"/>; false for anything else. Lines it cannot read are skipped.</summary>
        public static bool TryRead(string? text, out Guid publisher, out Table table)
        {
            publisher = Guid.Empty;
            table = new Table(Array.Empty<string>(), new Dictionary<Guid, IReadOnlyList<string>>());
            string[] lines = (text ?? string.Empty).Replace("\r", string.Empty).Split('\n');
            if (lines.Length < 3 || lines[0].Trim() != Version || !Guid.TryParse(lines[1].Trim(), out publisher) || publisher == Guid.Empty) return false;

            List<string> titles = Fields(lines[2]).Select(t => t.Trim()).ToList();
            if (titles.Count == 0 || titles.Any(t => t.Length == 0)) return false;

            var rows = new Dictionary<Guid, IReadOnlyList<string>>();
            foreach (string line in lines.Skip(3))
            {
                List<string> fields = Fields(line);
                if (fields.Count < 2 || !Guid.TryParse(fields[0].Trim(), out Guid source) || source == Guid.Empty) continue;
                rows[source] = Enumerable.Range(0, titles.Count).Select(i => i + 1 < fields.Count ? fields[i + 1].Trim() : string.Empty).ToList();
            }

            table = new Table(titles, rows);
            return true;
        }

        private static string Escape(string value) =>
            value.Replace("\\", "\\\\").Replace("|", "\\|").Replace("\r", string.Empty).Replace("\n", "\\n");

        /// <summary>A line split at the "|" that are not escaped, each field unescaped.</summary>
        private static List<string> Fields(string line)
        {
            var fields = new List<string>();
            if (line.Length == 0) return fields;
            var field = new StringBuilder();
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (c == '\\' && i + 1 < line.Length)
                {
                    char next = line[++i];
                    field.Append(next == 'n' ? '\n' : next);
                }
                else if (c == '|')
                {
                    fields.Add(field.ToString());
                    field.Clear();
                }
                else
                {
                    field.Append(c);
                }
            }

            fields.Add(field.ToString());
            return fields;
        }
    }
}
