using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Windows.Threading;
using VideoOS.Platform;
using VideoOS.Platform.Data;
using VideoOS.Platform.Messaging;
using VideoOS.Platform.RuleAction;
using XpAlarmTools.Core;

namespace XpAlarmTools.Plugin
{
    /// <summary>
    /// Alarm Tools' actions in XProtect's rules (Management Client › Rules), run by the Event Server for the event
    /// that triggered the rule, with that event's cameras (its source when a camera, the cameras linked to its
    /// source, the cameras on the same hardware, an analytics event's references) and the video times in
    /// Alarm Tools' settings (Settings › Alarm Manager):
    ///   - Add the Event's Video to the Export List: sent to every Smart Client running Alarm Tools, which puts the
    ///     clips on its own export list (an export list belongs to a Smart Client user, so it cannot be filled on
    ///     the server).
    ///   - Lock the Event's Video as Evidence: an evidence lock kept as long as Settings says.
    ///   - Create an Incident With the Event's Video: an Incident Manager incident of the type Settings names.
    ///   - Add the Event's Video to the Newest Incident From Its Source: while the incident a rule last started for
    ///     the event's source is younger than Settings' grouping time, the event goes into it (only the video it
    ///     does not have yet, plus a comment naming the event); otherwise a new incident is started. The Event
    ///     Server remembers these incidents only while it runs (<see cref="IncidentGroups{T}"/>).
    /// The Event Server hands each action over at once and they run one after another on a worker of their own;
    /// each runs at most 20 times a minute (a flapping point is not allowed to flood the system).
    /// Like Milestone's own Webhooks plugin, the definitions load in the Management Client (to show in Rules) and
    /// in the Event Server (to run); the Event Server only offers them while <see cref="EventServerPart"/> keeps
    /// Alarm Tools in its plugin list.
    /// </summary>
    internal sealed class RuleActions : ActionManager
    {
        public static readonly RuleActions Instance = new RuleActions();

        private readonly RuleThrottle _throttle = new RuleThrottle(20, TimeSpan.FromMinutes(1));
        private readonly BlockingCollection<(Guid Action, BaseEvent Event, IReadOnlyList<Guid> Chosen)> _work = new BlockingCollection<(Guid, BaseEvent, IReadOnlyList<Guid>)>(200);
        private readonly MessageBus _bus = new MessageBus();
        private readonly IncidentGroups<object> _groups = new IncidentGroups<object>();
        private Thread? _worker;

        private RuleActions()
        {
        }

        public override Collection<ActionDefinition> GetActionDefinitions()
        {
            if (EnvironmentManager.Instance.EnvironmentType == EnvironmentType.Service)
            {
                PluginLog.InfoOnce(nameof(RuleActions), "read", "The Event Server's rule system read the rule actions; they are offered in Rules.");
            }

            return new Collection<ActionDefinition>
            {
                Define(Ids.ExportListAction, "Alarm Tools: Add the Event's Video to the Export List", "Alarm Tools: Add the Event's Video (and {0}) to the Export List"),
                Define(Ids.EvidenceLockAction, "Alarm Tools: Lock the Event's Video as Evidence", "Alarm Tools: Lock the Event's Video (and {0}) as Evidence"),
                Define(Ids.NewIncidentAction, "Alarm Tools: Create an Incident With the Event's Video", "Alarm Tools: Create an Incident With the Event's Video (and {0})"),
                Define(Ids.NewestIncidentAction, "Alarm Tools: Add the Event's Video to the Newest Incident From Its Source", "Alarm Tools: Add the Event's Video (and {0}) to the Newest Incident From Its Source"),
            };
        }

        /// <summary>
        /// Each action offers a camera picker, for cameras to take video from as well as the event's own. The picker
        /// is not optional for XProtect: its configuration API cannot put an action that offers no items into a
        /// rule (AddRule fails with "Value cannot be null. Parameter name: source", checked on a 2026 R1 management
        /// server), so Rules could not use them. Leaving the picker empty uses only the event's cameras.
        /// </summary>
        private static ActionDefinition Define(Guid id, string name, string withCameras) => new ActionDefinition
        {
            Id = id,
            Name = name,
            SelectionText = string.Format(System.Globalization.CultureInfo.InvariantCulture, withCameras, "<Cameras>"),
            DescriptionText = withCameras,
            ActionItemKind = new ActionElement { DefaultText = "Cameras", ItemKinds = new Collection<Guid> { Kind.Camera } },
        };

        /// <summary>Event Server only: starts the worker and the message bus.</summary>
        public void Start()
        {
            // The message bus is not touched while the Event Server starts: it is connected on the first send (Send starts
            // it). With 1.2.0 starting it here, XProtect stopped delivering other plugins' answers by address on that
            // Event Server, while their messages to everyone still arrived.
            _worker = new Thread(Work) { IsBackground = true, Name = "Alarm Tools rule actions" };
            _worker.Start();
            PluginLog.Info(nameof(RuleActions), "Rule actions ready: Export List, Evidence Lock, New Incident, Newest Incident.");
        }

        public void Stop()
        {
            _work.CompleteAdding();
            _bus.Dispose();
        }

        public override void ExecuteAction(Guid actionId, Collection<FQID> actionItems, BaseEvent sourceEvent)
        {
            if (actionId != Ids.ExportListAction && actionId != Ids.EvidenceLockAction && actionId != Ids.NewIncidentAction && actionId != Ids.NewestIncidentAction) return;
            if (sourceEvent?.EventHeader == null)
            {
                PluginLog.Info(nameof(RuleActions), "A rule ran an Alarm Tools action without an event; nothing to do.");
                return;
            }

            IReadOnlyList<Guid> chosen = (actionItems ?? new Collection<FQID>()).Where(i => i?.Kind == Kind.Camera && i.ObjectId != Guid.Empty).Select(i => i.ObjectId).Distinct().ToList();
            if (_worker == null || !_work.TryAdd((actionId, sourceEvent, chosen)))
            {
                PluginLog.Info(nameof(RuleActions), "Too many rule actions waiting; one was skipped (" + Title(actionId) + ").");
            }
        }

        private void Work()
        {
            foreach (var (action, sourceEvent, chosen) in _work.GetConsumingEnumerable())
            {
                try
                {
                    Run(action, sourceEvent, chosen);
                }
                catch (Exception ex)
                {
                    PluginLog.Error(nameof(RuleActions) + "." + Title(action), ex);
                }
            }
        }

        private void Run(Guid action, BaseEvent sourceEvent, IReadOnlyList<Guid> chosen)
        {
            string what = Title(action);
            if (!_throttle.Allow(what, DateTime.UtcNow))
            {
                PluginLog.InfoOnce(nameof(RuleActions), "throttle|" + what + "|" + DateTime.UtcNow.ToString("yyyyMMddHHmm"), what + " ran 20 times in the last minute; further ones this minute are skipped.");
                return;
            }

            SelectedRow? row = SelectedRow.From(sourceEvent);
            if (row == null) return;
            ToolOptions options = ToolSettings.Options;
            IReadOnlyList<Guid> cameras = row.Cameras.Concat(chosen).Distinct().ToList();
            IReadOnlyList<Clip> clips = IncidentPlan.Clips(new[] { new ClipSource(row.TimeUtc, cameras) }, options.Window, Array.Empty<Guid>(), Array.Empty<Guid>());
            string title = RuleText.Header(row.Name, row.Source);
            string line = EvidenceLockPlan.DescriptionLine(row.TimeUtc.ToLocalTime(), row.Name, row.Source);
            if (clips.Count == 0 && action != Ids.NewIncidentAction && action != Ids.NewestIncidentAction)
            {
                PluginLog.Info(nameof(RuleActions), what + ": \"" + title + "\" has no cameras; nothing was done.");
                return;
            }

            if (action == Ids.ExportListAction)
            {
                _bus.Send(Ids.ExportListMessage, ClipMessage.Write(title, clips));
                PluginLog.Info(nameof(RuleActions), what + ": sent " + clips.Count + " clip(s) of \"" + title + "\" to the Smart Clients.");
            }
            else if (action == Ids.EvidenceLockAction)
            {
                var (fromUtc, toUtc) = IncidentPlan.Span(clips, new[] { row.TimeUtc }, options.Window);
                RetentionChoice keep = RuleText.Keep(options.RuleLockKeep);
                EvidenceLocker.Result result = EvidenceLocker.Create(new EvidenceLockRequest
                {
                    Header = title,
                    Description = line + Environment.NewLine + "Locked by an XProtect rule (Alarm Tools).",
                    FromUtc = fromUtc,
                    ToUtc = toUtc,
                    TagUtc = row.TimeUtc,
                    Cameras = clips.Select(c => c.Camera).Distinct().ToList(),
                    IncludeRelated = true,
                    Restrict = false,
                    Keep = keep,
                });
                PluginLog.Info(nameof(RuleActions), what + ": \"" + title + "\", " + clips.Count + " camera(s), kept " + keep.Label + ": "
                    + (result.Created ? result.Summary : "NOT created: " + result.Message));
            }
            else
            {
                string source = SourceKey(sourceEvent);
                GroupChoice group = GroupChoice.ByMinutes(options.RuleGroupMinutes);
                object? current = action == Ids.NewestIncidentAction ? _groups.Current(source, DateTime.UtcNow, TimeSpan.FromMinutes(group.Minutes)) : null;
                if (current != null && AddToIncident(what, current, source, clips, line, title)) return;

                var (fromUtc, toUtc) = IncidentPlan.Span(clips, new[] { row.TimeUtc }, options.Window);
                long? type = TypeId(options.RuleIncidentType);
                string description = line + Environment.NewLine + "Created by an XProtect rule (Alarm Tools)."
                    + (action == Ids.NewestIncidentAction && source.Length > 0 ? " Later events from this source within " + group.Label.ToLowerInvariant() + " are added to it." : string.Empty);
                object incident = IncidentManagerAccess.Create(type, description, fromUtc, toUtc);

                // Either incident action makes this the source's newest incident.
                _groups.Start(source, incident, DateTime.UtcNow);
                var (added, refused) = AddClips(incident, source, clips);
                PluginLog.Info(nameof(RuleActions), what + ": incident " + IncidentManagerAccess.IdOf(incident) + " for \"" + title + "\" with " + added + " of " + clips.Count + " clip(s)"
                    + (type == null ? string.Empty : ", type " + options.RuleIncidentType) + (refused == null ? "." : "; refused: " + refused));
            }
        }

        /// <summary>
        /// Adds an event to its source's incident: the video the incident does not have yet, and a comment naming the
        /// event. False when Incident Manager takes neither (the incident was deleted, say); a new one is started then.
        /// </summary>
        private bool AddToIncident(string what, object incident, string source, IReadOnlyList<Clip> clips, string line, string title)
        {
            long id = IncidentManagerAccess.IdOf(incident);
            IReadOnlyList<Clip> missing = _groups.Missing(source, clips);
            var (added, refused) = AddClips(incident, source, missing);
            bool commented = false;
            try
            {
                IncidentManagerAccess.AddComment(incident, line);
                commented = true;
            }
            catch (Exception ex)
            {
                refused ??= ex.Message;
                PluginLog.ErrorOnce(nameof(RuleActions), "comment|" + ex.Message, ex);
            }

            if (added == 0 && !commented)
            {
                PluginLog.Info(nameof(RuleActions), what + ": incident " + id + " took nothing for \"" + title + "\" (" + refused + "); starting a new incident.");
                _groups.Forget(source);
                return false;
            }

            PluginLog.Info(nameof(RuleActions), what + ": \"" + title + "\" added to incident " + id + " with " + added + " new clip(s)"
                + (missing.Count == 0 && clips.Count > 0 ? " (its video was already in the incident)" : string.Empty) + (commented ? " and a comment" : string.Empty)
                + (refused == null ? "." : "; refused: " + refused));
            return true;
        }

        /// <summary>Adds each clip, remembering what went in as the source's video; how many went in and the first refusal.</summary>
        private (int Added, string? Refused) AddClips(object incident, string source, IReadOnlyList<Clip> clips)
        {
            int added = 0;
            string? refused = null;
            foreach (Clip clip in clips)
            {
                try
                {
                    IncidentManagerAccess.AddClip(incident, clip.Camera, ClipEditor.CameraName(clip.Camera), clip.From, clip.To);
                    _groups.Added(source, new[] { clip });
                    added++;
                }
                catch (Exception ex)
                {
                    refused ??= ex.Message;
                    PluginLog.ErrorOnce(nameof(RuleActions), "clip|" + ex.Message, ex);
                }
            }

            return (added, refused);
        }

        /// <summary>What makes two events "from the same source": the source's id, else its name; empty when it has neither.</summary>
        private static string SourceKey(BaseEvent sourceEvent)
        {
            Guid id = sourceEvent.EventHeader?.Source?.FQID?.ObjectId ?? Guid.Empty;
            if (id != Guid.Empty) return id.ToString("D");
            string name = (sourceEvent.EventHeader?.Source?.Name ?? string.Empty).Trim();
            return name.Length > 0 ? "name:" + name : string.Empty;
        }

        /// <summary>The Incident Manager type Settings names, by title; none when not set or not found (logged once).</summary>
        private static long? TypeId(string title)
        {
            if (string.IsNullOrWhiteSpace(title)) return null;
            try
            {
                IncidentManagerAccess.IncidentType? type = IncidentManagerAccess.Types().FirstOrDefault(t => string.Equals(t.Title, title.Trim(), StringComparison.OrdinalIgnoreCase));
                if (type?.Id == null) PluginLog.InfoOnce(nameof(RuleActions), "type|" + title, "Incident Manager has no type \"" + title + "\"; rule incidents are created without a type.");
                return type?.Id;
            }
            catch (Exception ex)
            {
                PluginLog.ErrorOnce(nameof(RuleActions), "types", ex);
                return null;
            }
        }

        private static string Title(Guid action) =>
            action == Ids.ExportListAction ? "Export List" : action == Ids.EvidenceLockAction ? "Evidence Lock" : action == Ids.NewIncidentAction ? "New Incident"
            : action == Ids.NewestIncidentAction ? "Newest Incident" : action.ToString();
    }

    /// <summary>
    /// Smart Client: puts on this Smart Client's export list the clips an XProtect rule sent (see <see cref="RuleActions"/>).
    /// XProtect shows its own notice of what was added, and refuses what this user may not export.
    /// </summary>
    internal sealed class ExportRelay
    {
        public static readonly ExportRelay Instance = new ExportRelay();

        private readonly MessageBus _bus = new MessageBus(Ids.ExportListMessage);
        private Dispatcher? _dispatcher;
        private Timer? _restore;

        public void Start()
        {
            _dispatcher = Dispatcher.CurrentDispatcher;
            _bus.Received += OnReceived;
            try { _bus.Start(); }
            catch (Exception ex) { PluginLog.ErrorOnce(nameof(ExportRelay), "start", ex); }

            // XProtect replaces its message connection after signing in again; follow it.
            _restore = new Timer(_ => _bus.Restore(), null, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10));
        }

        public void Stop()
        {
            _restore?.Dispose();
            _restore = null;
            _bus.Received -= OnReceived;
            _bus.Dispose();
        }

        private void OnReceived(object? sender, string text)
        {
            if (!ClipMessage.TryRead(text, out string title, out IReadOnlyList<Clip> clips) || clips.Count == 0) return;
            _dispatcher?.BeginInvoke(new Action(() => ExportSender.AddClips(clips, "a rule", title)));
        }
    }

    /// <summary>
    /// XProtect's message bus between the Event Server and the clients, carrying plain text. Each side says which
    /// messages it listens for. XProtect closes its connection when a client signs out; <see cref="Restore"/>
    /// attaches to the new one. Everything Alarm Tools listens for comes from the Event Server's plugins, so a
    /// message any other program sent is ignored (<see cref="MessageOrigin"/>).
    /// </summary>
    internal sealed class MessageBus : IDisposable
    {
        private readonly string[] _listenFor;
        private readonly List<object> _filters = new List<object>();
        private readonly object _gate = new object();
        private MessageCommunication? _messages;
        private bool _wanted;

        public MessageBus(params string[] listenFor)
        {
            _listenFor = listenFor;
        }

        public event EventHandler<string>? Received;

        public void Start()
        {
            lock (_gate)
            {
                _wanted = true;
                if (_messages != null) return;
                ServerId serverId = EnvironmentManager.Instance.MasterSite.ServerId;
                MessageCommunicationManager.Start(serverId);
                Attach(MessageCommunicationManager.Get(serverId) ?? throw new InvalidOperationException("XProtect's message bus is not available."));
            }
        }

        public void Restore()
        {
            try
            {
                lock (_gate)
                {
                    if (!_wanted) return;
                    ServerId serverId = EnvironmentManager.Instance.MasterSite.ServerId;
                    MessageCommunication? current = MessageCommunicationManager.Get(serverId);
                    if (current != null && ReferenceEquals(current, _messages)) return;
                    if (current == null)
                    {
                        if (!EnvironmentManager.Instance.ApplicationLoggedOn) return;
                        MessageCommunicationManager.Start(serverId);
                        current = MessageCommunicationManager.Get(serverId);
                        if (current == null) return;
                    }

                    Detach();
                    Attach(current);
                    PluginLog.Info(nameof(MessageBus), "Listening on XProtect's message bus again.");
                }
            }
            catch (Exception ex)
            {
                PluginLog.ErrorOnce(nameof(MessageBus), "restore", ex);
            }
        }

        /// <summary>To every client listening for the message.</summary>
        public void Send(string id, string text)
        {
            MessageCommunication messages;
            lock (_gate)
            {
                if (_messages == null) Start();
                messages = _messages ?? throw new InvalidOperationException("XProtect's message bus is not available.");
            }

            messages.TransmitMessage(new Message(id, text), null, null, null);
        }

        public void Dispose()
        {
            lock (_gate)
            {
                _wanted = false;
                Detach();
            }
        }

        private void Attach(MessageCommunication messages)
        {
            foreach (string id in _listenFor) _filters.Add(messages.RegisterCommunicationFilter(OnMessage, new CommunicationIdFilter(id)));
            _messages = messages;
        }

        private void Detach()
        {
            MessageCommunication? messages = _messages;
            _messages = null;
            if (messages != null)
            {
                foreach (object filter in _filters)
                {
                    try { messages.UnRegisterCommunicationFilter(filter); }
                    catch { /* XProtect may already have closed that connection. */ }
                }
            }

            _filters.Clear();
        }

        private object? OnMessage(Message message, FQID destination, FQID sender)
        {
            try
            {
                Guid stamped = message.ExternalMessageSourceEndPoint?.ObjectId ?? Guid.Empty;
                Guid server = _messages?.ServerEndPointFQID?.ObjectId ?? Guid.Empty;
                if (!MessageOrigin.IsEventServer(stamped, server))
                {
                    PluginLog.InfoOnce(nameof(MessageBus), "foreign|" + message.MessageId + "|" + stamped, "Ignored " + message.MessageId
                        + " from endpoint " + stamped + ": only the Event Server's plugins may send it (the message server is " + server + ").");
                    return null;
                }

                PluginLog.InfoOnce(nameof(MessageBus), "got|" + message.MessageId, "Received " + message.MessageId + " on XProtect's message bus ("
                    + (message.Data?.GetType().Name ?? "no data") + ", from the Event Server).");
                if (message.Data is string text) Received?.Invoke(this, text);
            }
            catch (Exception ex)
            {
                PluginLog.Error(nameof(MessageBus) + "." + message.MessageId, ex);
            }

            return null;
        }
    }
}
