using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using VideoOS.Platform;
using VideoOS.Platform.Proxy.AlarmClient;

namespace XpAlarmTools.Plugin
{
    /// <summary>
    /// Writes a line into the activity list of alarms that were sent somewhere (evidence lock, incident), as a
    /// comment under the operator's name, the same update XProtect's alarm window makes when a comment is added.
    /// An alarm whose window is open gets it through that window, so it shows there at once; the others get it
    /// through the MIP SDK (IAlarmClient.UpdateAlarmValues with "Comment"), off the UI thread. Events have no
    /// activity list and are skipped. A refusal is logged and shown; the lock or incident itself stands.
    /// </summary>
    internal static class AlarmNotes
    {
        private const string CommentKey = "Comment";

        /// <summary>UI thread.</summary>
        public static void Add(IEnumerable<SelectedRow> rows, string text)
        {
            try
            {
                text = (text ?? string.Empty).Trim();
                List<AlarmRef> alarms = (rows ?? Enumerable.Empty<SelectedRow>()).Select(r => r?.Alarm).OfType<AlarmRef>()
                    .GroupBy(a => a.Id).Select(g => g.First()).ToList();
                if (alarms.Count == 0 || text.Length == 0) return;

                List<AlarmRef> rest = alarms.Where(a => !AlarmWindowParts.Instance.TryAddNote(a.Id, text)).ToList();
                int inWindows = alarms.Count - rest.Count;
                if (rest.Count == 0)
                {
                    PluginLog.Info(nameof(AlarmNotes), "Note added to " + alarms.Count + " alarm(s) through their open alarm windows.");
                    return;
                }

                Task.Run(() => Send(rest, text, alarms.Count, inWindows));
            }
            catch (Exception ex)
            {
                PluginLog.Error(nameof(AlarmNotes), ex);
            }
        }

        private static void Send(List<AlarmRef> alarms, string text, int total, int inWindows)
        {
            var manager = new AlarmClientManager();
            var update = new[] { new KeyValuePair<string, string>(CommentKey, text) };
            int added = 0;
            string? refused = null;
            foreach (AlarmRef alarm in alarms)
            {
                try
                {
                    ServerId server = alarm.Server ?? EnvironmentManager.Instance.MasterSite.ServerId;
                    manager.GetAlarmClient(server).UpdateAlarmValues(alarm.Id, update);
                    added++;
                }
                catch (Exception ex)
                {
                    refused ??= ex.Message;
                    PluginLog.ErrorOnce(nameof(AlarmNotes), "update|" + ex.GetType().Name, ex);
                }
            }

            PluginLog.Info(nameof(AlarmNotes), "Note added to " + (added + inWindows) + " of " + total + " alarm(s)"
                + (inWindows > 0 ? " (" + inWindows + " through an open alarm window)" : string.Empty) + (refused == null ? "." : "; refused: " + refused));
            if (refused != null)
            {
                int missed = alarms.Count - added;
                Notice.Show("The note was not added to " + (missed == 1 ? "1 alarm" : missed + " alarms") + ": " + refused, true);
            }
        }
    }
}
