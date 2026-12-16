using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using VideoOS.Platform;
using VideoOS.Platform.Messaging;
using XpAlarmTools.Core;

namespace XpAlarmTools.Plugin
{
    /// <summary>
    /// Writes to XProtect's own log and to Alarm Tools' log: %LocalAppData%\XpAlarmTools\logs\SmartClient.log (or
    /// ManagementClient.log), and in the Event Server %ProgramData%\XpAlarmTools\logs\EventServer.log, which an
    /// administrator can always find. Never writes alarm text beyond names already on screen.
    /// </summary>
    internal static class PluginLog
    {
        private const long MaxBytes = 1024 * 1024;
        private static readonly object Gate = new object();
        private static readonly HashSet<string> Once = new HashSet<string>();
        private static string? _file;

        public static void Info(string where, string text) => Write(false, where, text);

        public static void Error(string where, Exception ex) => Write(true, where, ex.ToString());

        /// <summary>Logs a problem the first time only, for things that would otherwise repeat every few seconds.</summary>
        public static void ErrorOnce(string where, string key, Exception ex)
        {
            lock (Gate)
            {
                if (!Once.Add(where + "|" + key)) return;
            }

            Write(true, where, ex.ToString());
        }

        public static void InfoOnce(string where, string key, string text)
        {
            lock (Gate)
            {
                if (!Once.Add(where + "|" + key)) return;
            }

            Write(false, where, text);
        }

        public static string Folder => Path.Combine(Environment.GetFolderPath(InService ? Environment.SpecialFolder.CommonApplicationData : Environment.SpecialFolder.LocalApplicationData), "XpAlarmTools");

        private static bool InService => Where() == EnvironmentType.Service;

        private static string FileName => Where() == EnvironmentType.Service ? "EventServer.log" : Where() == EnvironmentType.Administration ? "ManagementClient.log" : "SmartClient.log";

        private static EnvironmentType Where()
        {
            try { return EnvironmentManager.Instance.EnvironmentType; }
            catch { return EnvironmentType.SmartClient; }
        }

        private static void Write(bool error, string where, string text)
        {
            try
            {
                EnvironmentManager.Instance.Log(error, "AlarmTools." + where, text);
            }
            catch
            {
                // Best effort.
            }

            try
            {
                lock (Gate)
                {
                    if (_file == null)
                    {
                        string folder = Path.Combine(Folder, "logs");
                        Directory.CreateDirectory(folder);
                        _file = Path.Combine(folder, FileName);
                    }

                    var info = new FileInfo(_file);
                    if (info.Exists && info.Length > MaxBytes)
                    {
                        string earlier = _file + ".1";
                        if (File.Exists(earlier)) File.Delete(earlier);
                        File.Move(_file, earlier);
                    }

                    string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
                        + (error ? " ERROR " : " INFO  ") + where + ": " + text + Environment.NewLine;
                    File.AppendAllText(_file, line);
                }
            }
            catch
            {
                // Best effort.
            }
        }
    }

    /// <summary>
    /// Alarm Tools' settings, shared by every Smart Client on the XProtect system: kept on the Management Server
    /// through the MIP SDK's options store (Configuration.GetOptionsConfiguration / SaveOptionsConfiguration with
    /// userPrivate = false). A copy is kept in %LocalAppData%\XpAlarmTools\settings.txt for when the server cannot
    /// be read. Other Smart Clients pick up a change within a minute. If the server holds no settings yet, the
    /// first Smart Client to start shares the ones it has on this PC.
    /// </summary>
    internal static class ToolSettings
    {
        /// <summary>Where the shared settings live on the Management Server. Never change it once released.</summary>
        private static readonly Guid SharedId = new Guid("d97da28a-c8e8-4fc1-ada2-9ce8df18f6a6");

        private const string Root = "AlarmTools";
        private static readonly object Gate = new object();
        private static ToolOptions? _cached;
        private static System.Threading.Timer? _poll;

        private static string FilePath => Path.Combine(PluginLog.Folder, "settings.txt");

        /// <summary>Raised (on any thread) after the settings change, here or on another Smart Client.</summary>
        public static event EventHandler? Changed;

        /// <summary>The export window alone, for the places that only need that.</summary>
        public static ExportWindow Load() => Options.Window;

        public static ToolOptions Options
        {
            get
            {
                lock (Gate)
                {
                    if (_cached != null) return _cached;
                    _cached = ReadShared(out _) ?? ReadLocal() ?? ToolOptions.Default;
                    return _cached;
                }
            }
        }

        /// <summary>Loads the shared settings (sharing this PC's when the server has none) and checks for changes every minute.</summary>
        public static void Start()
        {
            // Only settings that are really not there yet are shared from here. A read that failed (XProtect not ready, a
            // role without access) says nothing about what is on the server, and writing over it would lose it.
            ToolOptions? shared = ReadShared(out bool failed);
            if (shared == null && !failed)
            {
                ToolOptions? local = ReadLocal();
                if (local != null && TryWriteShared(local, out _)) PluginLog.Info(nameof(ToolSettings), "No shared settings on the server yet; shared this PC's settings.");
                shared = local;
            }

            lock (Gate) _cached = shared ?? ToolOptions.Default;
            _poll = new System.Threading.Timer(_ => Poll(), null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
        }

        /// <summary>
        /// In the Event Server: nothing is read or written while it starts. Its rule actions read the shared settings the
        /// first time they need them, and the settings are looked at again every minute after that. The Event Server never
        /// writes them: they are the operators' settings, shared from their Smart Clients. (1.2.0 read them, and could write
        /// its own copy over them, during start-up; with 1.2.0 on an Event Server, XProtect stopped delivering other plugins'
        /// answers by address there.)
        /// </summary>
        public static void StartInEventServer()
        {
            _poll = new System.Threading.Timer(_ => Poll(), null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
        }

        public static void Stop()
        {
            _poll?.Dispose();
            _poll = null;
        }

        /// <summary>Saves for every Smart Client. Throws when the server will not take it (the operator is told why).</summary>
        public static void Save(ToolOptions options)
        {
            if (!TryWriteShared(options, out string why)) throw new InvalidOperationException(why);
            lock (Gate) _cached = options;
            WriteLocal(options);
            PluginLog.Info(nameof(ToolSettings), "Shared settings saved: export window " + options.Window.Describe() + ", switch to alarms "
                + (options.SwitchToAlarms ? "on" : "off") + ", " + options.Rules.Count + " colour rule(s), " + options.Hidden.Count + " hidden message(s).");
            Changed?.Invoke(null, EventArgs.Empty);
        }

        public static void AddRule(ColorRule rule)
        {
            ToolOptions current = Options;
            if (current.Rules.Contains(rule)) return;
            Save(current.With(rules: current.Rules.Concat(new[] { rule }).ToList()));
        }

        public static void Hide(string message)
        {
            ToolOptions current = Options;
            if (string.IsNullOrWhiteSpace(message) || current.Hidden.Contains(message.Trim(), StringComparer.OrdinalIgnoreCase)) return;
            Save(current.With(hidden: current.Hidden.Concat(new[] { message.Trim() }).ToList()));
        }

        public static void Unhide(string message)
        {
            ToolOptions current = Options;
            Save(current.With(hidden: current.Hidden.Where(h => !string.Equals(h, message, StringComparison.OrdinalIgnoreCase)).ToList()));
        }

        private static void Poll()
        {
            try
            {
                ToolOptions? shared = ReadShared(out _);
                if (shared == null) return;
                bool changed;
                lock (Gate)
                {
                    changed = _cached == null || _cached.ToText() != shared.ToText();
                    if (changed) _cached = shared;
                }

                if (!changed) return;
                WriteLocal(shared);
                PluginLog.Info(nameof(ToolSettings), "Shared settings changed on another Smart Client; applied.");
                Changed?.Invoke(null, EventArgs.Empty);
            }
            catch (Exception ex)
            {
                PluginLog.ErrorOnce(nameof(ToolSettings), "poll", ex);
            }
        }

        /// <param name="failed">True when XProtect could not be asked, as opposed to having no shared settings.</param>
        private static ToolOptions? ReadShared(out bool failed)
        {
            failed = false;
            try
            {
                System.Xml.XmlNode? node = Configuration.Instance.GetOptionsConfiguration(SharedId, false);
                string? text = node?.LocalName == Root ? node.InnerText : node?.SelectSingleNode("//" + Root)?.InnerText;
                return string.IsNullOrWhiteSpace(text) ? null : ToolOptions.Parse(text);
            }
            catch (Exception ex)
            {
                failed = true;
                PluginLog.ErrorOnce(nameof(ToolSettings), "readShared", ex);
                return null;
            }
        }

        private static bool TryWriteShared(ToolOptions options, out string why)
        {
            why = string.Empty;
            try
            {
                var document = new System.Xml.XmlDocument();
                System.Xml.XmlElement root = document.CreateElement(Root);
                root.SetAttribute("version", "1");
                root.AppendChild(document.CreateCDataSection(options.ToText()));
                document.AppendChild(root);
                Configuration.Instance.SaveOptionsConfiguration(SharedId, false, root);
                return true;
            }
            catch (Exception ex)
            {
                PluginLog.Error(nameof(ToolSettings), ex);
                why = "XProtect did not save the shared Alarm Tools settings (" + ex.Message + "). Your role may not be allowed to change shared settings.";
                return false;
            }
        }

        private static ToolOptions? ReadLocal()
        {
            try
            {
                return File.Exists(FilePath) ? ToolOptions.Parse(File.ReadAllText(FilePath)) : null;
            }
            catch (Exception ex)
            {
                PluginLog.ErrorOnce(nameof(ToolSettings), "readLocal", ex);
                return null;
            }
        }

        private static void WriteLocal(ToolOptions options)
        {
            try
            {
                Directory.CreateDirectory(PluginLog.Folder);
                File.WriteAllText(FilePath, options.ToText());
            }
            catch (Exception ex)
            {
                PluginLog.ErrorOnce(nameof(ToolSettings), "writeLocal", ex);
            }
        }
    }

    /// <summary>A line in the Smart Client's own message bar, for the few things the operator must be told.</summary>
    internal static class Notice
    {
        public static void Show(string text, bool warning)
        {
            try
            {
                var data = new SmartClientMessageData
                {
                    MessageId = "XpAlarmTools." + Guid.NewGuid().ToString("N"),
                    Message = text,
                    MessageType = warning ? SmartClientMessageDataType.Warning : SmartClientMessageDataType.None,
                    Priority = SmartClientMessageDataPriority.Normal,
                    IsClosable = true,
                };
                EnvironmentManager.Instance.SendMessage(new Message(MessageId.SmartClient.SmartClientMessageCommand, data));
            }
            catch (Exception ex)
            {
                PluginLog.Error(nameof(Notice), ex);
            }
        }
    }

    internal static class Times
    {
        /// <summary>XProtect's alarm times are UTC; a time that says otherwise is converted, an unmarked one is taken as UTC.</summary>
        public static DateTime AsUtc(DateTime time) =>
            time.Kind == DateTimeKind.Local ? time.ToUniversalTime()
            : time.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(time, DateTimeKind.Utc)
            : time;
    }
}
