using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using VideoOS.Platform;
using VideoOS.Platform.Data;
using VideoOS.Platform.Messaging;

namespace XpAlarmTools.Plugin
{
    /// <summary>
    /// Makes the Alarm Manager show a selected event the way it shows a selected alarm: its related cameras in the
    /// preview, and its source on the Smart Map.
    ///
    /// The preview draws the cameras of whatever the list announces as selected ("EventList.ObjectSelected.
    /// Information…", a list of events): the source when it is a camera, and the event's references, which only
    /// an AnalyticsEvent carries. Events from devices that are not cameras (an intrusion point, an input) carry
    /// none, so the preview stays empty. When such a selection is announced, this works out the cameras tied to
    /// each event's source (its Camera1 / Camera2 settings, the cameras on the same hardware; see CameraResolver)
    /// and announces the same selection again, each event wrapped as an AnalyticsEvent with those cameras as
    /// references. Nothing is posted when no camera is added.
    ///
    /// Map: for a selected alarm, XProtect's list itself tells the Alarm Manager's map where to go (the alarm
    /// definition's related map, or Smart Map at the alarm's source). For events it says nothing, so this sends the
    /// same Smart Map message ("AlarmList.ObjectSelected.SmartMap" + the list's id, SmartMapNavigateToDeviceData
    /// with the event's source). A Smart Map in that Alarm Manager goes to the source if it is placed on the map;
    /// anything else ignores it. Smart Client only; nothing changes on the servers.
    /// </summary>
    internal sealed class PreviewCameras
    {
        public static readonly PreviewCameras Instance = new PreviewCameras();

        private readonly ConcurrentDictionary<string, object> _latest = new ConcurrentDictionary<string, object>();
        private object? _receiver;

        /// <summary>The list this plugin announces, so it never reacts to its own announcement.</summary>
        private sealed class WithCameras : List<BaseEvent>
        {
            public WithCameras(IEnumerable<BaseEvent> events) : base(events)
            {
            }
        }

        public void Start()
        {
            _receiver = EnvironmentManager.Instance.RegisterReceiver(OnMessage, new AnyFilter());
        }

        public void Stop()
        {
            if (_receiver == null) return;
            try { EnvironmentManager.Instance.UnRegisterReceiver(_receiver); } catch { }
            _receiver = null;
        }

        private object? OnMessage(Message message, FQID destination, FQID sender)
        {
            string? id = message?.MessageId;
            if (id == null || !id.StartsWith(XProtectAlarms.EventSelectionPrefix, StringComparison.Ordinal)) return null;
            if (!(message!.Data is List<BaseEvent> events) || events is WithCameras || events.Count == 0) return null;

            _latest[id] = events;
            PluginLog.InfoOnce(nameof(PreviewCameras), "seen", "Saw the list announce a selected event; looking for its related cameras.");
            List<BaseEvent> selected = events.ToList();
            Task.Run(() => Enrich(id, events, selected));
            Task.Run(() => ShowOnMap(id, events, selected[selected.Count - 1]));
            return null;
        }

        /// <summary>Sends the Alarm Manager's Smart Map to the selected event's source, as XProtect does for alarms.</summary>
        private void ShowOnMap(string id, object original, BaseEvent selected)
        {
            try
            {
                // Like XProtect for alarms: the source as the event names it. Only a reference without its kind (events
                // read back from the Event Server) is looked up first.
                FQID? source = selected.EventHeader?.Source?.FQID;
                if (source == null || source.ObjectId == Guid.Empty) return;
                if (source.Kind == Guid.Empty) source = CameraResolver.SourceItem(source)?.FQID;
                if (source == null) return;
                if (!_latest.TryGetValue(id, out object? latest) || !ReferenceEquals(latest, original)) return;
                string mapId = XProtectAlarms.SmartMapSelectionPrefix + id.Substring(XProtectAlarms.EventSelectionPrefix.Length);
                if (!EnvironmentManager.Instance.MessageIdList.Contains(mapId)) EnvironmentManager.Instance.MessageIdList.Add(mapId);
                EnvironmentManager.Instance.PostMessage(new Message(mapId, new SmartMapNavigateToDeviceData { Source = source }));
                PluginLog.InfoOnce(nameof(PreviewCameras), "map", "Sent the Alarm Manager's Smart Map to a selected event's source.");
            }
            catch (Exception ex)
            {
                PluginLog.ErrorOnce(nameof(PreviewCameras), "map", ex);
            }
        }

        private void Enrich(string id, object original, List<BaseEvent> selected)
        {
            try
            {
                bool added = false;
                var result = new List<BaseEvent>();
                foreach (BaseEvent e in selected)
                {
                    List<Guid> cameras = CameraResolver.ForEvent(e);
                    Guid sourceCamera = e.EventHeader?.Source?.FQID?.Kind == Kind.Camera ? e.EventHeader.Source.FQID.ObjectId : Guid.Empty;
                    var related = cameras.Where(c => c != sourceCamera).ToList();
                    if (related.Count == 0 || e is AnalyticsEvent)
                    {
                        if (related.Count == 0 && sourceCamera == Guid.Empty)
                        {
                            Guid kind = e.EventHeader?.Source?.FQID?.Kind ?? Guid.Empty;
                            PluginLog.InfoOnce(nameof(PreviewCameras), "nocam|" + kind, "A selected event's device (kind " + kind + ") has no cameras linked that XProtect could find.");
                        }

                        result.Add(e);
                        continue;
                    }

                    var references = new ReferenceList();
                    foreach (Guid camera in related)
                    {
                        Item? item = Configuration.Instance.GetItem(camera, Kind.Camera);
                        if (item != null) references.Add(new Reference { FQID = item.FQID });
                    }

                    if (references.Count == 0)
                    {
                        result.Add(e);
                        continue;
                    }

                    result.Add(new AnalyticsEvent { EventHeader = e.EventHeader, ReferenceList = references });
                    added = true;
                }

                // Only when cameras were added, and only if this is still the latest selection for that list.
                if (!added || !_latest.TryGetValue(id, out object? latest) || !ReferenceEquals(latest, original)) return;
                EnvironmentManager.Instance.PostMessage(new Message(id, new WithCameras(result)));
                PluginLog.InfoOnce(nameof(PreviewCameras), "first", "Related cameras added to the preview for a selected event.");
            }
            catch (Exception ex)
            {
                PluginLog.ErrorOnce(nameof(PreviewCameras), "enrich", ex);
            }
        }
    }
}
