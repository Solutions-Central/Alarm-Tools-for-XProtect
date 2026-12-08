using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using VideoOS.Platform;
using VideoOS.Platform.Data;
using VideoOS.Platform.Login;
using VideoOS.Platform.Proxy.EvidenceLockApi;
using XpAlarmTools.Core;

namespace XpAlarmTools.Plugin
{
    /// <summary>Which alarm a row is, and the Event Server it came from (null = this site's own).</summary>
    internal sealed class AlarmRef
    {
        public AlarmRef(Guid id, ServerId? server)
        {
            Id = id;
            Server = server;
        }

        public Guid Id { get; }

        public ServerId? Server { get; }
    }

    /// <summary>One selected alarm or event, reduced to what a lock or an export needs.</summary>
    internal sealed class SelectedRow
    {
        public SelectedRow(DateTime timeUtc, string name, string source, IReadOnlyList<Guid> cameras, AlarmRef? alarm = null)
        {
            TimeUtc = timeUtc;
            Name = name;
            Source = source;
            Cameras = cameras;
            Alarm = alarm;
        }

        /// <summary>The alarm this row is, for a note in its activity list; null for events.</summary>
        public AlarmRef? Alarm { get; }

        public DateTime TimeUtc { get; }

        public string Name { get; }

        public string Source { get; }

        public IReadOnlyList<Guid> Cameras { get; }

        /// <param name="where">The alarm's id and server as the list or window knows them; else the alarm's own id.</param>
        public static SelectedRow? From(Alarm alarm, AlarmRef? where)
        {
            if (alarm?.EventHeader == null) return null;
            AlarmRef? reference = where ?? (alarm.EventHeader.ID != Guid.Empty ? new AlarmRef(alarm.EventHeader.ID, null) : null);
            return new SelectedRow(Times.AsUtc(alarm.EventHeader.Timestamp), NameOf(alarm.EventHeader), alarm.EventHeader.Source?.Name ?? string.Empty, CameraResolver.ForAlarm(alarm), reference);
        }

        public static SelectedRow? From(BaseEvent baseEvent)
        {
            if (baseEvent?.EventHeader == null) return null;
            return new SelectedRow(Times.AsUtc(baseEvent.EventHeader.Timestamp), NameOf(baseEvent.EventHeader), baseEvent.EventHeader.Source?.Name ?? string.Empty, CameraResolver.ForEvent(baseEvent));
        }

        // The alarm list's Message column (e.g. "DefocusStart") is what operators recognise; the name is the fallback.
        private static string NameOf(EventHeader header) => !string.IsNullOrWhiteSpace(header.Message) ? header.Message : header.Name ?? string.Empty;
    }

    /// <summary>What the dialog asks XProtect to do.</summary>
    internal sealed class EvidenceLockRequest
    {
        public string Header { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public DateTime FromUtc { get; set; }
        public DateTime TagUtc { get; set; }
        public DateTime ToUtc { get; set; }
        public List<Guid> Cameras { get; set; } = new List<Guid>();
        public bool IncludeRelated { get; set; }
        public bool Restrict { get; set; }
        public RetentionChoice Keep { get; set; } = RetentionChoice.Default;
        public DateTime? UntilUtc { get; set; }
    }

    /// <summary>
    /// Creates evidence locks through XProtect's evidence lock API (the MIP SDK's EvidenceLockApiClient, which
    /// calls the documented REST endpoint evidenceLocks), and video restrictions through the MIP SDK's
    /// RestrictedMediaService.
    ///
    /// Two departures from the SDK's public calls, both because the public call cannot do the job:
    ///   - The client's Initialize refuses servers whose product version, compared as TEXT, sorts below "24.2".
    ///     When it refuses, the client's own base Initialize (internal to the SDK) is called instead and the
    ///     server is left to answer; a server without the API answers with an error, which is shown.
    ///   - The public create call names every device a camera, so a lock that also holds related microphones and
    ///     speakers is sent through the client's own request method (internal, reached by reflection). If
    ///     XProtect refuses the audio devices, the lock is made with the cameras alone and the operator is told.
    /// </summary>
    internal static class EvidenceLocker
    {
        public sealed class Result
        {
            public bool Created { get; set; }
            public string Message { get; set; } = string.Empty;
            public string Summary { get; set; } = string.Empty;
            public bool Warning { get; set; }
        }

        private const BindingFlags Internal = BindingFlags.Instance | BindingFlags.NonPublic;

        /// <summary>
        /// The way of writing the retention type that this server accepted last (see RetentionChoice.TypeJson).
        /// Starts with the number, which a 2026 R1 server accepts while refusing "Months" and "months".
        /// </summary>
        private static int _retentionStyle = 2;

        private static bool NamesRetentionType(string body) => (body ?? string.Empty).IndexOf("retentionType", StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>
        /// The "Keep For" choices the system's evidence lock profiles offer (e.g. 1 Day … 5 Years, Indefinitely,
        /// Until a Date). Several profiles are merged; the server still refuses a choice the operator's role does
        /// not have. Empty when the profiles cannot be read (the dialog then keeps its standard list).
        /// </summary>
        public static IReadOnlyList<RetentionChoice> ReadProfileChoices()
        {
            try
            {
                var options = new List<string>();
                var management = new VideoOS.Platform.ConfigurationItems.ManagementServer(EnvironmentManager.Instance.MasterSite.ServerId);
                foreach (var profile in management.EvidenceLockProfileFolder.EvidenceLockProfiles)
                {
                    PluginLog.InfoOnce(nameof(EvidenceLocker), "profile|" + profile.DisplayName + "|" + string.Join("|", profile.RetentionTimeOptions ?? new System.Collections.ObjectModel.ObservableCollection<string>()),
                        "Evidence lock profile '" + profile.DisplayName + "': " + string.Join(" | ", profile.RetentionTimeOptions ?? new System.Collections.ObjectModel.ObservableCollection<string>()));
                    if (profile.RetentionTimeOptions != null) options.AddRange(profile.RetentionTimeOptions);
                }

                return RetentionChoice.FromProfile(options);
            }
            catch (Exception ex)
            {
                PluginLog.InfoOnce(nameof(EvidenceLocker), "profiles", "Could not read the evidence lock profiles (" + ex.GetType().Name + ": " + ex.Message + ").");
                return Array.Empty<RetentionChoice>();
            }
        }

        public static Result Create(EvidenceLockRequest request)
        {
            var client = new EvidenceLockApiClient();
            try
            {
                ServerId server = EnvironmentManager.Instance.MasterSite.ServerId;
                LoginSettings settings = LoginSettingsCache.GetLoginSettings(server);
                if (!Start(client, settings, out string why)) return new Result { Message = why };

                string reference = string.Empty;
                try { reference = client.EvidenceLockGetNewReference() ?? string.Empty; }
                catch (Exception ex) { PluginLog.ErrorOnce(nameof(EvidenceLocker), "reference", ex); }

                DateTime expires = request.Keep.ExpiresUtc(DateTime.UtcNow, request.UntilUtc);
                var cameras = request.Cameras.Select(c => (Type: "cameras", Id: c)).ToList();
                var audio = request.IncludeRelated ? RelatedAudio(request.Cameras) : new List<(string Type, Guid Id)>();
                bool audioLeftOut;

                MethodInfo? post = typeof(EvidenceLockApiClient).BaseType?.GetMethod("PostRequestWithRetry", Internal, null, new[] { typeof(string), typeof(string) }, null);
                if (post != null)
                {
                    var devices = cameras.Concat(audio).ToList();
                    int style = _retentionStyle;
                    (bool ok, int status, string body) = Send(client, post, request, reference, expires, devices, style);

                    // The retention type is written the way this server accepts; an "unknown value" creates nothing.
                    for (int tries = 1; !ok && status == 400 && NamesRetentionType(body) && tries < RetentionChoice.TypeStyles; tries++)
                    {
                        style = (style + 1) % RetentionChoice.TypeStyles;
                        PluginLog.Info(nameof(EvidenceLocker), "Retention type refused; trying it as " + request.Keep.TypeJson(style) + ".");
                        (ok, status, body) = Send(client, post, request, reference, expires, devices, style);
                    }

                    audioLeftOut = false;
                    if (!ok && audio.Count > 0 && status == 400 && !NamesRetentionType(body))
                    {
                        PluginLog.Info(nameof(EvidenceLocker), "XProtect refused the lock with microphones/speakers (400); trying cameras only.");
                        (ok, status, body) = Send(client, post, request, reference, expires, cameras, style);
                        audioLeftOut = ok;
                    }

                    if (!ok) return new Result { Message = ServerMessage(status, body) };
                    if (style != _retentionStyle) PluginLog.Info(nameof(EvidenceLocker), "This server takes the retention type as " + request.Keep.TypeJson(style) + "; using that from now on.");
                    _retentionStyle = style;
                }
                else
                {
                    PluginLog.InfoOnce(nameof(EvidenceLocker), "public", "Using the SDK's public create call (cameras only).");
                    client.EvidenceLockCreate(Guid.NewGuid(), request.Cameras.ToArray(), request.FromUtc, request.TagUtc, request.ToUtc, reference,
                        request.Header, request.Description, expires, request.Keep.Units, request.Keep.Type);
                    audioLeftOut = audio.Count > 0;
                }

                PluginLog.Info(nameof(EvidenceLocker), "Evidence lock created: " + request.Cameras.Count + " camera(s), " + audio.Count + " audio device(s)"
                    + (audioLeftOut ? " left out" : string.Empty) + ", " + Iso(request.FromUtc) + " - " + Iso(request.ToUtc) + ", keep " + request.Keep.Label + ".");

                var summary = new StringBuilder("Evidence lock created: " + request.Header + (reference.Length > 0 ? " (" + reference + ")" : string.Empty) + ".");
                bool warning = false;
                if (audioLeftOut)
                {
                    summary.Append(" XProtect would not include the microphones and speakers, so only the cameras are locked.");
                    warning = true;
                }

                if (request.Restrict)
                {
                    string restriction = Restrict(server, request, request.IncludeRelated ? audio.Select(a => a.Id) : Enumerable.Empty<Guid>(), out bool restrictionOk);
                    summary.Append(' ').Append(restriction);
                    warning |= !restrictionOk;
                }

                return new Result { Created = true, Summary = summary.ToString(), Warning = warning };
            }
            catch (Exception ex)
            {
                PluginLog.Error(nameof(EvidenceLocker), ex);
                return new Result { Message = "XProtect did not create the evidence lock: " + ex.Message };
            }
            finally
            {
                try { client.Close(); } catch { }
            }
        }

        /// <summary>Starts the client; when its version check refuses, starts it the way that check would have.</summary>
        private static bool Start(EvidenceLockApiClient client, LoginSettings settings, out string why)
        {
            why = string.Empty;
            try
            {
                client.Initialize(settings, false);
                return true;
            }
            catch (Exception ex) when (ex.Message.IndexOf("does not support", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                string version = settings?.ServerProductInfo?.ProductVersion ?? "(none)";
                PluginLog.Info(nameof(EvidenceLocker), "The SDK's version check refused the evidence lock API (server product version text: '" + version + "'); asking the server directly.");
                MethodInfo? init = typeof(EvidenceLockApiClient).BaseType?.GetMethod("Initialize", Internal, null, new[] { typeof(LoginSettings), typeof(bool) }, null);
                if (init == null)
                {
                    why = "This XProtect server's evidence lock API could not be reached from the Smart Client (version '" + version + "').";
                    return false;
                }

                init.Invoke(client, new object[] { settings!, false });
                return true;
            }
        }

        /// <summary>A video restriction over the same devices and time, with the same header and description.</summary>
        private static string Restrict(ServerId server, EvidenceLockRequest request, IEnumerable<Guid> audio, out bool ok)
        {
            ok = false;
            try
            {
                var devices = new List<FQID>();
                foreach (Guid id in request.Cameras)
                {
                    Item? camera = Configuration.Instance.GetItem(id, Kind.Camera);
                    if (camera != null) devices.Add(camera.FQID);
                }

                foreach (Guid id in audio)
                {
                    Item? device = Configuration.Instance.GetItem(id, Kind.Microphone) ?? Configuration.Instance.GetItem(id, Kind.Speaker);
                    if (device != null) devices.Add(device.FQID);
                }

                RestrictedMediaResult result = RestrictedMediaService.Instance.RestrictedMediaCreate(server, devices, request.Header, request.Description, request.FromUtc, request.ToUtc);
                PluginLog.Info(nameof(EvidenceLocker), "Video restriction: " + result.Status + ", " + devices.Count + " device(s), "
                    + (result.FaultDevices?.Length ?? 0) + " refused, " + (result.WarningDevices?.Length ?? 0) + " warned.");
                switch (result.Status)
                {
                    case RestrictedMediaResultStatus.Success:
                        ok = true;
                        return "The video is restricted.";
                    case RestrictedMediaResultStatus.PartlySuccess:
                        return "The video is restricted on some devices only" + FaultText(result.FaultDevices) + ".";
                    case RestrictedMediaResultStatus.FeatureNotLicensed:
                        return "The video was not restricted: this XProtect licence does not include video restrictions.";
                    case RestrictedMediaResultStatus.Unauthorized:
                        return "The video was not restricted: your role may not restrict video.";
                    default:
                        return "The video was not restricted (" + result.Status + FaultText(result.FaultDevices) + ").";
                }
            }
            catch (Exception ex)
            {
                PluginLog.Error(nameof(EvidenceLocker), ex);
                return "The video was not restricted: " + ex.Message;
            }
        }

        private static string FaultText(FaultDevice[]? faults)
        {
            string first = faults?.Select(f => f?.Message).FirstOrDefault(m => !string.IsNullOrWhiteSpace(m)) ?? string.Empty;
            return first.Length > 0 ? ": " + first : string.Empty;
        }

        private static (bool Ok, int Status, string Body) Send(EvidenceLockApiClient client, MethodInfo post, EvidenceLockRequest request, string reference, DateTime expires, List<(string Type, Guid Id)> devices, int retentionStyle)
        {
            var json = new StringBuilder("{");
            json.Append("\"devicePaths\":[");
            json.Append(string.Join(",", devices.Select(d => "{\"type\":" + Quote(d.Type) + ",\"id\":" + Quote(d.Id.ToString()) + "}")));
            json.Append("],");
            json.Append("\"id\":").Append(Quote(Guid.NewGuid().ToString())).Append(',');
            json.Append("\"startTime\":").Append(Quote(Iso(request.FromUtc))).Append(',');
            json.Append("\"tagTime\":").Append(Quote(Iso(request.TagUtc))).Append(',');
            json.Append("\"endTime\":").Append(Quote(Iso(request.ToUtc))).Append(',');
            json.Append("\"reference\":").Append(Quote(reference)).Append(',');
            json.Append("\"header\":").Append(Quote(request.Header)).Append(',');
            json.Append("\"description\":").Append(Quote(request.Description)).Append(',');
            json.Append("\"retentionOption\":{\"retentionType\":").Append(request.Keep.TypeJson(retentionStyle))
                .Append(",\"retentionUnits\":").Append(request.Keep.Units.ToString(CultureInfo.InvariantCulture)).Append("},");
            json.Append("\"retentionExpire\":").Append(Quote(Iso(expires)));
            json.Append('}');

            object? result = post.Invoke(client, new object[] { "evidenceLocks", json.ToString() });
            if (!(result is ValueTuple<string, int> reply)) return (false, 0, string.Empty);
            bool ok = reply.Item2 == 200 || reply.Item2 == 201;
            if (!ok) PluginLog.Info(nameof(EvidenceLocker), "XProtect answered " + reply.Item2 + ": " + Shorten(reply.Item1 ?? string.Empty));
            return (ok, reply.Item2, reply.Item1 ?? string.Empty);
        }

        /// <summary>The microphones and speakers set as related to the cameras in XProtect.</summary>
        private static List<(string Type, Guid Id)> RelatedAudio(IEnumerable<Guid> cameras)
        {
            var found = new List<(string Type, Guid Id)>();
            foreach (Guid id in cameras)
            {
                try
                {
                    Item? camera = Configuration.Instance.GetItem(id, Kind.Camera);
                    foreach (Item related in camera?.GetRelated() ?? new List<Item>())
                    {
                        Guid kind = related.FQID.Kind;
                        string? type = kind == Kind.Microphone ? "microphones" : kind == Kind.Speaker ? "speakers" : null;
                        if (type != null && !found.Any(f => f.Id == related.FQID.ObjectId)) found.Add((type, related.FQID.ObjectId));
                    }
                }
                catch (Exception ex)
                {
                    PluginLog.ErrorOnce(nameof(EvidenceLocker), "related", ex);
                }
            }

            return found;
        }

        /// <summary>The server's own words when it refuses, so the operator can see why (e.g. a retention their role does not allow).</summary>
        private static string ServerMessage(int status, string body)
        {
            Match text = Regex.Match(body ?? string.Empty, "\"(errorText|message|detail|title)\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
            string reason = text.Success ? Regex.Unescape(text.Groups[2].Value)
                : status == 403 ? "Your role may not create evidence locks."
                : status == 404 ? "This XProtect server does not offer the evidence lock API."
                : Shorten(body ?? string.Empty);
            return "XProtect did not create the evidence lock" + (status > 0 ? " (" + status + ")" : string.Empty) + (reason.Length > 0 ? ": " + reason : ".");
        }

        private static string Iso(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToString("o", CultureInfo.InvariantCulture);

        private static string Shorten(string text) => text.Length <= 300 ? text : text.Substring(0, 300) + "…";

        private static string Quote(string text)
        {
            var sb = new StringBuilder("\"");
            foreach (char c in text ?? string.Empty)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }

            return sb.Append('"').ToString();
        }
    }
}
