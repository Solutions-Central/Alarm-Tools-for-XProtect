using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace XpAlarmTools.Core
{
    /// <summary>
    /// What another plugin tells Alarm Tools about the cameras that go with its event sources, when the Smart Client
    /// cannot find them itself. Intrusion Central's points, for one, are XProtect Access Control units, whose
    /// associated cameras are kept by the Event Server's access control service and not in the Smart Client's
    /// configuration. Sent on XProtect's message bus as "AlarmTools.SourceCameras", plain text:
    /// "v1", the publisher's id, then one line per source, "source|camera,camera" (ids as 32-digit GUIDs with
    /// dashes). Each message is the publisher's whole list: it replaces what that publisher sent before.
    /// Alarm Tools asks for it with "AlarmTools.SourceCamerasRequest" (text "v1").
    /// </summary>
    public static class SourceCameras
    {
        public const string Version = "v1";

        public static string Write(Guid publisher, IEnumerable<KeyValuePair<Guid, IReadOnlyList<Guid>>> sources)
        {
            var text = new StringBuilder();
            text.Append(Version).Append('\n').Append(publisher.ToString("D")).Append('\n');
            foreach (var source in sources ?? Enumerable.Empty<KeyValuePair<Guid, IReadOnlyList<Guid>>>())
            {
                var cameras = (source.Value ?? Array.Empty<Guid>()).Where(c => c != Guid.Empty).Distinct().ToList();
                if (source.Key == Guid.Empty || cameras.Count == 0) continue;
                text.Append(source.Key.ToString("D")).Append('|').Append(string.Join(",", cameras.Select(c => c.ToString("D")))).Append('\n');
            }

            return text.ToString();
        }

        /// <summary>Reads <see cref="Write"/>; false for anything else. Lines it cannot read are skipped.</summary>
        public static bool TryRead(string? text, out Guid publisher, out IReadOnlyDictionary<Guid, IReadOnlyList<Guid>> sources)
        {
            publisher = Guid.Empty;
            sources = new Dictionary<Guid, IReadOnlyList<Guid>>();
            string[] lines = (text ?? string.Empty).Replace("\r", string.Empty).Split('\n');
            if (lines.Length < 2 || lines[0].Trim() != Version || !Guid.TryParse(lines[1].Trim(), out publisher) || publisher == Guid.Empty) return false;

            var read = new Dictionary<Guid, IReadOnlyList<Guid>>();
            foreach (string line in lines.Skip(2))
            {
                int bar = line.IndexOf('|');
                if (bar <= 0 || !Guid.TryParse(line.Substring(0, bar).Trim(), out Guid source) || source == Guid.Empty) continue;
                var cameras = new List<Guid>();
                foreach (string part in line.Substring(bar + 1).Split(','))
                {
                    if (Guid.TryParse(part.Trim(), out Guid camera) && camera != Guid.Empty && !cameras.Contains(camera)) cameras.Add(camera);
                }

                if (cameras.Count > 0) read[source] = cameras;
            }

            sources = read;
            return true;
        }
    }
}
