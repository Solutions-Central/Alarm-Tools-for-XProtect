using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace XpAlarmTools.Core
{
    /// <summary>
    /// What a rule action sends to the Smart Clients for their export lists: a title (the event, for the notice) and
    /// the clips. Plain text, one line each, so it crosses XProtect's message bus as a string:
    /// "v1", the title, then "camera|fromTicks|toTicks" per clip (UTC ticks).
    /// </summary>
    public static class ClipMessage
    {
        private const string Version = "v1";

        public static string Write(string title, IEnumerable<Clip> clips)
        {
            var text = new StringBuilder();
            text.Append(Version).Append('\n');
            text.Append((title ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim()).Append('\n');
            foreach (Clip clip in clips ?? Enumerable.Empty<Clip>())
            {
                text.Append(clip.Camera.ToString("D")).Append('|')
                    .Append(clip.From.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture)).Append('|')
                    .Append(clip.To.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture)).Append('\n');
            }

            return text.ToString();
        }

        /// <summary>Reads <see cref="Write"/>; false for anything else. Unreadable clip lines are skipped.</summary>
        public static bool TryRead(string? text, out string title, out IReadOnlyList<Clip> clips)
        {
            title = string.Empty;
            clips = Array.Empty<Clip>();
            string[] lines = (text ?? string.Empty).Replace("\r", string.Empty).Split('\n');
            if (lines.Length < 2 || lines[0] != Version) return false;
            title = lines[1].Trim();
            var read = new List<Clip>();
            foreach (string line in lines.Skip(2))
            {
                string[] parts = line.Split('|');
                if (parts.Length != 3 || !Guid.TryParse(parts[0], out Guid camera)) continue;
                if (!long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out long from)) continue;
                if (!long.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out long to)) continue;
                if (from < DateTime.MinValue.Ticks || to > DateTime.MaxValue.Ticks || to <= from) continue;
                read.Add(new Clip(camera, new DateTime(from, DateTimeKind.Utc), new DateTime(to, DateTimeKind.Utc)));
            }

            clips = read;
            return true;
        }
    }

    /// <summary>
    /// Keeps a rule that fires in a storm (a point flapping, a camera fault repeating) from flooding evidence locks or
    /// incidents: each action runs at most so many times in a sliding window; the rest are skipped and counted.
    /// </summary>
    public sealed class RuleThrottle
    {
        private readonly int _max;
        private readonly TimeSpan _window;
        private readonly Dictionary<string, Queue<DateTime>> _runs = new Dictionary<string, Queue<DateTime>>();
        private readonly object _gate = new object();

        public RuleThrottle(int max, TimeSpan window)
        {
            _max = Math.Max(1, max);
            _window = window;
        }

        /// <summary>True when the action may run now (and counts it); false when it already ran the most allowed.</summary>
        public bool Allow(string action, DateTime nowUtc)
        {
            lock (_gate)
            {
                if (!_runs.TryGetValue(action, out Queue<DateTime>? runs))
                {
                    runs = new Queue<DateTime>();
                    _runs[action] = runs;
                }

                while (runs.Count > 0 && nowUtc - runs.Peek() >= _window) runs.Dequeue();
                if (runs.Count >= _max) return false;
                runs.Enqueue(nowUtc);
                return true;
            }
        }
    }

    public static class RuleText
    {
        /// <summary>An evidence lock header for a rule: "Point Alarm · Point 14 · Back Door", at most the header limit.</summary>
        public static string Header(string name, string source)
        {
            string text = (string.IsNullOrWhiteSpace(name) ? "Event" : name.Trim()) + (string.IsNullOrWhiteSpace(source) ? string.Empty : " · " + source.Trim());
            return text.Length <= EvidenceLockPlan.MaxHeaderLength ? text : text.Substring(0, EvidenceLockPlan.MaxHeaderLength - 1) + "…";
        }

        /// <summary>The retention a label names (not "Until a Date", which a rule cannot ask for); the default otherwise.</summary>
        public static RetentionChoice Keep(string? label)
        {
            string text = (label ?? string.Empty).Trim();
            RetentionChoice? known = RetentionChoice.All.FirstOrDefault(c => string.Equals(c.Label, text, StringComparison.OrdinalIgnoreCase));
            if (known != null) return known.IsUntilDate ? RetentionChoice.Default : known;

            // A profile's own choice, e.g. "5 Years".
            string[] parts = text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            RetentionChoice? read = parts.Length == 2 && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int units)
                ? RetentionChoice.FromProfileOption(parts[1] + ";" + units.ToString(CultureInfo.InvariantCulture))
                : null;
            return read == null || read.IsUntilDate ? RetentionChoice.Default : read;
        }
    }

    /// <summary>
    /// How long a source's rule incident keeps taking that source's later events (the rule action "Add the
    /// Event's Video to the Newest Incident From Its Source"), counted from when the incident was started.
    /// </summary>
    public sealed class GroupChoice
    {
        private GroupChoice(int minutes, string label)
        {
            Minutes = minutes;
            Label = label;
        }

        public int Minutes { get; }

        public string Label { get; }

        public static IReadOnlyList<GroupChoice> All { get; } = new[]
        {
            new GroupChoice(15, "15 Minutes"),
            new GroupChoice(30, "30 Minutes"),
            new GroupChoice(60, "1 Hour"),
            new GroupChoice(240, "4 Hours"),
            new GroupChoice(720, "12 Hours"),
            new GroupChoice(1440, "1 Day"),
        };

        public static GroupChoice Default => All[2];

        /// <summary>The choice for these minutes; the default for anything else.</summary>
        public static GroupChoice ByMinutes(int minutes) => All.FirstOrDefault(c => c.Minutes == minutes) ?? Default;

        public static GroupChoice ByLabel(string? label) =>
            All.FirstOrDefault(c => string.Equals(c.Label, (label ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase)) ?? Default;

        public override string ToString() => Label;
    }

    /// <summary>
    /// For the rule action "Add the Event's Video to the Newest Incident From Its Source": the incident a rule last
    /// started for each source and the video already in it. A source's later events go into that incident, with
    /// only the video it does not have yet, until the incident is older than the grouping time; then a new one is
    /// started. Kept in memory by the Event Server, so after a restart a source's next event starts a new incident.
    /// </summary>
    public sealed class IncidentGroups<T> where T : class
    {
        /// <summary>The most sources remembered; the oldest are forgotten first.</summary>
        public const int MaxSources = 1000;

        /// <summary>Pieces of video shorter than this are not worth a clip of their own.</summary>
        public static readonly TimeSpan ShortestPiece = TimeSpan.FromSeconds(1);

        private sealed class Group
        {
            public Group(T incident, DateTime startedUtc)
            {
                Incident = incident;
                StartedUtc = startedUtc;
            }

            public T Incident { get; }

            public DateTime StartedUtc { get; }

            public Dictionary<Guid, List<(DateTime From, DateTime To)>> Covered { get; } = new Dictionary<Guid, List<(DateTime, DateTime)>>();
        }

        private readonly Dictionary<string, Group> _groups = new Dictionary<string, Group>(StringComparer.OrdinalIgnoreCase);
        private readonly object _gate = new object();

        /// <summary>The source's incident when one was started less than <paramref name="keepOpen"/> ago; null otherwise.</summary>
        public T? Current(string source, DateTime nowUtc, TimeSpan keepOpen)
        {
            if (string.IsNullOrEmpty(source)) return null;
            lock (_gate)
            {
                if (!_groups.TryGetValue(source, out Group? group)) return null;
                TimeSpan age = nowUtc - group.StartedUtc;
                return age >= TimeSpan.Zero && age < keepOpen ? group.Incident : null;
            }
        }

        /// <summary>The source's events go into this incident from now on.</summary>
        public void Start(string source, T incident, DateTime nowUtc)
        {
            if (string.IsNullOrEmpty(source) || incident == null) return;
            lock (_gate)
            {
                if (!_groups.ContainsKey(source) && _groups.Count >= MaxSources)
                {
                    string oldest = _groups.OrderBy(g => g.Value.StartedUtc).First().Key;
                    _groups.Remove(oldest);
                }

                _groups[source] = new Group(incident, nowUtc);
            }
        }

        /// <summary>The source's incident can no longer be added to (deleted, refused): its next event starts a new one.</summary>
        public void Forget(string source)
        {
            if (string.IsNullOrEmpty(source)) return;
            lock (_gate) _groups.Remove(source);
        }

        /// <summary>The parts of these clips that the source's incident does not have yet; all of them when it has none.</summary>
        public IReadOnlyList<Clip> Missing(string source, IEnumerable<Clip> clips)
        {
            var wanted = (clips ?? Enumerable.Empty<Clip>()).Where(c => c != null && c.To > c.From).ToList();
            lock (_gate)
            {
                if (string.IsNullOrEmpty(source) || !_groups.TryGetValue(source, out Group? group)) return wanted;
                var missing = new List<Clip>();
                foreach (Clip clip in wanted)
                {
                    group.Covered.TryGetValue(clip.Camera, out List<(DateTime From, DateTime To)>? covered);
                    foreach (var (from, to) in Subtract(clip.From, clip.To, covered))
                    {
                        if (to - from >= ShortestPiece) missing.Add(new Clip(clip.Camera, from, to));
                    }
                }

                return missing;
            }
        }

        /// <summary>These clips are now in the source's incident.</summary>
        public void Added(string source, IEnumerable<Clip> clips)
        {
            if (string.IsNullOrEmpty(source)) return;
            lock (_gate)
            {
                if (!_groups.TryGetValue(source, out Group? group)) return;
                foreach (Clip clip in clips ?? Enumerable.Empty<Clip>())
                {
                    if (clip == null || clip.To <= clip.From) continue;
                    if (!group.Covered.TryGetValue(clip.Camera, out List<(DateTime From, DateTime To)>? covered))
                    {
                        covered = new List<(DateTime, DateTime)>();
                        group.Covered[clip.Camera] = covered;
                    }

                    covered.Add((clip.From, clip.To));
                }
            }
        }

        private static IEnumerable<(DateTime From, DateTime To)> Subtract(DateTime from, DateTime to, List<(DateTime From, DateTime To)>? covered)
        {
            DateTime at = from;
            foreach (var (start, end) in (covered ?? new List<(DateTime, DateTime)>()).OrderBy(c => c.From))
            {
                if (end <= at || start >= to) continue;
                if (start > at) yield return (at, start);
                if (end > at) at = end;
                if (at >= to) yield break;
            }

            if (at < to) yield return (at, to);
        }
    }

    /// <summary>The lines Alarm Tools writes into an alarm's activity list when the alarm is sent somewhere.</summary>
    public static class AlarmNoteText
    {
        /// <summary>The evidence lock's own summary ("Evidence lock created: … (reference).", any restriction) and how long it is kept.</summary>
        public static string EvidenceLock(string summary, RetentionChoice keep, DateTime? untilLocal, CultureInfo culture)
        {
            string kept = keep == null ? string.Empty
                : keep.IsIndefinite ? "Kept indefinitely."
                : keep.IsUntilDate ? (untilLocal == null ? string.Empty : "Kept until " + untilLocal.Value.ToString("g", culture) + ".")
                : "Kept for " + keep.Label.ToLower(culture) + ".";
            return ((summary ?? string.Empty).Trim() + " " + kept).Trim();
        }

        public static string IncidentCreated(long id, int clips) =>
            "Incident " + id.ToString(CultureInfo.InvariantCulture) + " created in Incident Manager with " + Clips(clips) + ".";

        public static string AddedToIncident(long id, int clips) =>
            "Added to incident " + id.ToString(CultureInfo.InvariantCulture) + " in Incident Manager" + (clips > 0 ? " with " + Clips(clips) : string.Empty) + ".";

        private static string Clips(int count) => count == 1 ? "1 clip" : count.ToString(CultureInfo.InvariantCulture) + " clips";
    }
}
