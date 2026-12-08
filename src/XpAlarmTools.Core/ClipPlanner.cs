using System;
using System.Collections.Generic;
using System.Linq;

namespace XpAlarmTools.Core
{
    /// <summary>One alarm or event to export: when it happened and which cameras show it.</summary>
    public sealed class ClipSource
    {
        public ClipSource(DateTime at, IEnumerable<Guid> cameras)
        {
            At = at;
            Cameras = (cameras ?? Enumerable.Empty<Guid>()).Where(c => c != Guid.Empty).Distinct().ToList();
        }

        public DateTime At { get; }

        public IReadOnlyList<Guid> Cameras { get; }
    }

    /// <summary>One line on the export list: a camera and a stretch of time.</summary>
    public sealed class Clip
    {
        public Clip(Guid camera, DateTime from, DateTime to)
        {
            Camera = camera;
            From = from;
            To = to;
        }

        public Guid Camera { get; }

        public DateTime From { get; }

        public DateTime To { get; }

        public override string ToString() => Camera + " " + From.ToString("o") + " - " + To.ToString("o");
    }

    public static class ClipPlanner
    {
        /// <summary>
        /// The export list lines for several alarms or events. When two of them show the same camera and their
        /// stretches overlap or touch, they become one line, so the same video is never exported twice.
        /// Cameras keep the order they were first named in; each camera's lines run oldest first.
        /// </summary>
        public static IReadOnlyList<Clip> Plan(IEnumerable<ClipSource> sources, ExportWindow window)
        {
            if (window == null) throw new ArgumentNullException(nameof(window));
            var order = new List<Guid>();
            var stretches = new Dictionary<Guid, List<(DateTime From, DateTime To)>>();
            foreach (ClipSource source in sources ?? Enumerable.Empty<ClipSource>())
            {
                if (source == null) continue;
                foreach (Guid camera in source.Cameras)
                {
                    if (!stretches.TryGetValue(camera, out var list))
                    {
                        list = new List<(DateTime, DateTime)>();
                        stretches[camera] = list;
                        order.Add(camera);
                    }

                    list.Add((window.From(source.At), window.To(source.At)));
                }
            }

            var clips = new List<Clip>();
            foreach (Guid camera in order)
            {
                (DateTime From, DateTime To)? open = null;
                foreach (var stretch in stretches[camera].OrderBy(s => s.From))
                {
                    if (open == null)
                    {
                        open = stretch;
                    }
                    else if (stretch.From <= open.Value.To)
                    {
                        if (stretch.To > open.Value.To) open = (open.Value.From, stretch.To);
                    }
                    else
                    {
                        clips.Add(new Clip(camera, open.Value.From, open.Value.To));
                        open = stretch;
                    }
                }

                if (open != null) clips.Add(new Clip(camera, open.Value.From, open.Value.To));
            }

            return clips;
        }
    }
}
