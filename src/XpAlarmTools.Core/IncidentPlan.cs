using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace XpAlarmTools.Core
{
    /// <summary>
    /// The video an incident gets from the selected alarms or events: one clip per camera and stretch (overlapping
    /// stretches of one camera become one clip, as for the export list), minus the cameras the operator removed,
    /// plus cameras the operator added, which cover the whole stretch of the selection.
    /// </summary>
    public static class IncidentPlan
    {
        public static IReadOnlyList<Clip> Clips(IEnumerable<ClipSource> sources, ExportWindow window, IEnumerable<Guid> removed, IEnumerable<Guid> added)
        {
            List<ClipSource> list = (sources ?? Enumerable.Empty<ClipSource>()).Where(s => s != null).ToList();
            var gone = new HashSet<Guid>(removed ?? Enumerable.Empty<Guid>());
            var clips = ClipPlanner.Plan(list, window).Where(c => !gone.Contains(c.Camera)).ToList();
            if (list.Count == 0) return clips;

            DateTime from = window.From(list.Min(s => s.At));
            DateTime to = window.To(list.Max(s => s.At));
            foreach (Guid camera in (added ?? Enumerable.Empty<Guid>()).Distinct())
            {
                if (camera == Guid.Empty || gone.Contains(camera) || clips.Any(c => c.Camera == camera)) continue;
                clips.Add(new Clip(camera, from, to));
            }

            return clips;
        }

        /// <summary>The incident's start and end: around its clips, else around the alarms themselves.</summary>
        public static (DateTime From, DateTime To) Span(IReadOnlyList<Clip> clips, IEnumerable<DateTime> times, ExportWindow window)
        {
            if (clips != null && clips.Count > 0) return (clips.Min(c => c.From), clips.Max(c => c.To));
            var all = (times ?? Enumerable.Empty<DateTime>()).ToList();
            if (all.Count == 0) throw new ArgumentException("Nothing selected.", nameof(times));
            return (window.From(all.Min()), window.To(all.Max()));
        }
    }

    /// <summary>One incident offered by "Add to Incident": what the list shows of it, and how the find box matches it.</summary>
    public sealed class IncidentChoice
    {
        public IncidentChoice(long id, string type, string status, DateTime? startedLocal, string description, int clips)
        {
            Id = id;
            Type = type ?? string.Empty;
            Status = status ?? string.Empty;
            StartedLocal = startedLocal;
            Description = description ?? string.Empty;
            Clips = clips;
        }

        public long Id { get; }

        public string Type { get; }

        public string Status { get; }

        public DateTime? StartedLocal { get; }

        public string Description { get; }

        public int Clips { get; }

        /// <summary>The description's first line, for a one-line list.</summary>
        public string FirstLine => Description.Replace("\r", string.Empty).Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? string.Empty;

        /// <summary>Empty matches all; otherwise the number, or the type, status or description containing the text.</summary>
        public bool Matches(string? find)
        {
            string text = (find ?? string.Empty).Trim().TrimStart('#');
            if (text.Length == 0) return true;
            return Id.ToString(CultureInfo.InvariantCulture).IndexOf(text, StringComparison.Ordinal) >= 0
                || Type.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0
                || Status.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0
                || Description.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>"Today 4:20 PM", "Yesterday 11:48 PM", "Nov 18 9:12 AM", or with the year when not this year.</summary>
        public static string When(DateTime? local, DateTime nowLocal, CultureInfo culture)
        {
            if (local == null) return string.Empty;
            DateTime at = local.Value;
            string time = at.ToString("t", culture);
            if (at.Date == nowLocal.Date) return "Today " + time;
            if (at.Date == nowLocal.Date.AddDays(-1)) return "Yesterday " + time;
            string day = at.Year == nowLocal.Year ? at.ToString("MMM d", culture) : at.ToString("MMM d, yyyy", culture);
            return day + " " + time;
        }
    }
}
