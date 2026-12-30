using System;
using System.Collections.Generic;
using System.Linq;
using VideoOS.Platform;
using VideoOS.Platform.Data;
using VideoOS.Platform.Messaging;
using XpAlarmTools.Core;

namespace XpAlarmTools.Plugin
{
    /// <summary>Which cameras show an alarm or an event.</summary>
    internal static class CameraResolver
    {
        /// <summary>The source, when it is a camera or has cameras of its own, plus the alarm's related cameras.</summary>
        public static List<Guid> ForAlarm(Alarm alarm)
        {
            var cameras = new List<Guid>();
            if (alarm == null) return cameras;
            AddSource(alarm.EventHeader?.Source?.FQID, cameras);
            ReferenceList? references = alarm.ReferenceList;
            if (references != null)
            {
                for (int i = 0; i < references.Count; i++)
                {
                    FQID? fqid = references[i]?.FQID;
                    if (fqid != null && fqid.Kind == Kind.Camera) Add(fqid.ObjectId, cameras);
                }
            }

            return cameras;
        }

        public static List<Guid> ForEvent(BaseEvent baseEvent)
        {
            var cameras = new List<Guid>();
            if (baseEvent == null) return cameras;
            AddSource(baseEvent.EventHeader?.Source?.FQID, cameras);

            // An analytics event names its cameras itself.
            ReferenceList? references = (baseEvent as AnalyticsEvent)?.ReferenceList;
            if (references != null)
            {
                for (int i = 0; i < references.Count; i++)
                {
                    FQID? fqid = references[i]?.FQID;
                    if (fqid != null && fqid.Kind == Kind.Camera) Add(fqid.ObjectId, cameras);
                }
            }

            return cameras;
        }

        /// <summary>
        /// A camera source is itself. Any other source (an input, a door, an intrusion point) brings the cameras it
        /// is tied to: the cameras XProtect relates to it (an Access Control unit's associated cameras, which is how
        /// the Intrusion integration's points come), the cameras named in its Camera1 / Camera2 settings (plugin
        /// items), and the cameras on the same hardware (an input on a camera).
        /// </summary>
        private static void AddSource(FQID? source, List<Guid> cameras)
        {
            if (source == null) return;
            if (source.Kind == Kind.Camera)
            {
                Add(source.ObjectId, cameras);
                return;
            }

            // Cameras another plugin named for this source (Intrusion Central's points: Access Control units).
            IReadOnlyList<Guid> named = SourceCamerasRelay.Instance.CamerasFor(source.ObjectId);
            if (named.Count == 0 && source.Kind == Kind.AccessControlUnit)
            {
                SourceCamerasRelay.Instance.AskSoon();

                // A rule action in the Event Server (its own worker thread): until a publisher's list has arrived,
                // wait a moment for the answer rather than act without the source's cameras.
                if (InEventServer() && !SourceCamerasRelay.Instance.HasCameraLists)
                {
                    DateTime until = DateTime.UtcNow.AddSeconds(3);
                    while (!SourceCamerasRelay.Instance.HasCameraLists && DateTime.UtcNow < until) System.Threading.Thread.Sleep(200);
                    named = SourceCamerasRelay.Instance.CamerasFor(source.ObjectId);
                }
            }

            foreach (Guid camera in named) Add(camera, cameras);

            try
            {
                Item? item;
                if (source.Kind == Guid.Empty)
                {
                    item = FindById(source);
                    if (item == null) return;
                    if (item.FQID.Kind == Kind.Camera)
                    {
                        Add(item.FQID.ObjectId, cameras);
                        return;
                    }
                }
                else if (source.Kind == Kind.AccessControlUnit)
                {
                    item = AccessUnit(source);
                }
                else
                {
                    item = Configuration.Instance.GetItem(source);
                    if (item == null || !HasCameraSettings(item)) item = PluginItem(source) ?? item;
                }

                if (item == null) return;
                AddRelated(item, cameras);
                foreach (string key in new[] { "Camera1", "Camera2" })
                {
                    if (item.Properties != null && item.Properties.TryGetValue(key, out string? text) && Guid.TryParse(text, out Guid camera)) Add(camera, cameras);
                }

                Item? parent = item.GetParent();
                if (parent != null && parent.FQID.Kind == Kind.Hardware)
                {
                    foreach (Item child in parent.GetChildren() ?? new List<Item>())
                    {
                        if (child?.FQID?.Kind == Kind.Camera) Add(child.FQID.ObjectId, cameras);
                    }
                }
            }
            catch (Exception ex)
            {
                PluginLog.ErrorOnce(nameof(CameraResolver), source.Kind.ToString(), ex);
            }
        }

        /// <summary>
        /// The configuration item an event's source names, with its full identity (events read back from the Event
        /// Server name their source by id only, without its kind). Null when XProtect has no such item.
        /// </summary>
        internal static Item? SourceItem(FQID? source)
        {
            if (source == null || source.ObjectId == Guid.Empty) return null;
            try
            {
                if (source.Kind == Guid.Empty) return FindById(source);
                return source.Kind == Kind.AccessControlUnit ? AccessUnit(source) : Configuration.Instance.GetItem(source);
            }
            catch (Exception ex)
            {
                PluginLog.ErrorOnce(nameof(CameraResolver), "source", ex);
                return null;
            }
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, (Item? Item, DateTime At)> Units = new System.Collections.Concurrent.ConcurrentDictionary<Guid, (Item?, DateTime)>();

        /// <summary>
        /// An Access Control unit (a door, an intrusion point…) as the Smart Client's configuration knows it, tried
        /// three ways: by the event's own reference, on the main site by its kind, and among the Access Control
        /// systems' items. Which way worked (or that none did) is logged once. Cached per unit; a miss is tried again
        /// after a minute.
        /// </summary>
        private static Item? AccessUnit(FQID source)
        {
            if (Units.TryGetValue(source.ObjectId, out var known) && (known.Item != null || DateTime.UtcNow - known.At < TimeSpan.FromMinutes(1))) return known.Item;
            Item? found = null;
            string how = "not found";
            try
            {
                found = Configuration.Instance.GetItem(source);
                if (found != null) how = "by the event's reference";
                if (found == null)
                {
                    found = Configuration.Instance.GetItem(EnvironmentManager.Instance.MasterSite.ServerId, source.ObjectId, Kind.AccessControlUnit);
                    if (found != null) how = "on the main site by kind";
                }

                if (found == null)
                {
                    foreach (Item system in Configuration.Instance.GetItemsByKind(Kind.AccessControlSystem) ?? new List<Item>())
                    {
                        found = FindBelow(system, source.ObjectId, 0);
                        if (found != null)
                        {
                            how = "among the Access Control systems";
                            break;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                PluginLog.ErrorOnce(nameof(CameraResolver), "unit", ex);
            }

            List<Item> related = new List<Item>();
            try { if (found != null && found.HasRelated != HasRelated.No) related = found.GetRelated() ?? related; } catch { }
            PluginLog.InfoOnce(nameof(CameraResolver), "unit|" + how, "Access Control unit " + how
                + (found == null ? string.Empty : ": " + related.Count + " related item(s), " + related.Count(r => r?.FQID?.Kind == Kind.Camera) + " camera(s)."));
            Units[source.ObjectId] = (found, DateTime.UtcNow);
            return found;
        }

        private static Item? FindBelow(Item parent, Guid id, int depth)
        {
            if (depth > 6) return null;
            foreach (Item child in parent.GetChildren() ?? new List<Item>())
            {
                if (child?.FQID == null) continue;
                if (child.FQID.ObjectId == id) return child;
                Item? below = FindBelow(child, id, depth + 1);
                if (below != null) return below;
            }

            return null;
        }

        /// <summary>The cameras XProtect lists as related to the item (e.g. an Access Control unit's associated cameras).</summary>
        private static void AddRelated(Item item, List<Guid> cameras)
        {
            try
            {
                if (item.HasRelated == HasRelated.No) return;
                int before = cameras.Count;
                foreach (Item related in item.GetRelated() ?? new List<Item>())
                {
                    if (related?.FQID?.Kind == Kind.Camera) Add(related.FQID.ObjectId, cameras);
                }

                if (item.FQID.Kind == Kind.AccessControlUnit)
                {
                    PluginLog.InfoOnce(nameof(CameraResolver), "acm|" + (cameras.Count > before),
                        cameras.Count > before
                            ? "Access Control units bring their associated cameras."
                            : "An Access Control unit has no associated cameras in XProtect (Management Client › Access Control › the unit's cameras).");
                }
            }
            catch (Exception ex)
            {
                PluginLog.ErrorOnce(nameof(CameraResolver), "related", ex);
            }
        }

        private static bool InEventServer()
        {
            try { return EnvironmentManager.Instance.EnvironmentType == EnvironmentType.Service; }
            catch { return false; }
        }

        private static void Add(Guid camera, List<Guid> cameras)
        {
            if (camera != Guid.Empty && !cameras.Contains(camera)) cameras.Add(camera);
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, Guid> PluginOfKind = new System.Collections.Concurrent.ConcurrentDictionary<Guid, Guid>();

        private static bool HasCameraSettings(Item item) =>
            item.Properties != null && (item.Properties.ContainsKey("Camera1") || item.Properties.ContainsKey("Camera2"));

        /// <summary>
        /// A plugin's own item (an intrusion point, a door…), read the way plugins read them: through the plugin
        /// that defines the item's kind. The plugin is found once per kind from the installed plugins' item nodes.
        /// </summary>
        private static Item? PluginItem(FQID source)
        {
            if (PluginOfKind.TryGetValue(source.Kind, out Guid known))
            {
                return known == Guid.Empty ? null : Configuration.Instance.GetItemConfiguration(known, source.Kind, source.ObjectId);
            }

            // The plugin whose item nodes name this kind (filled in where the plugin builds them)…
            Guid plugin = FindPlugin(source.Kind);
            if (plugin != Guid.Empty)
            {
                Item? item = Configuration.Instance.GetItemConfiguration(plugin, source.Kind, source.ObjectId);
                if (item != null)
                {
                    PluginOfKind[source.Kind] = plugin;
                    return item;
                }
            }

            // …else ask each installed plugin for the item (plugins often build item nodes only for the Management Client).
            foreach (PluginDefinition definition in EnvironmentManager.Instance.AllPluginDefinitions ?? new List<PluginDefinition>())
            {
                try
                {
                    Item? item = Configuration.Instance.GetItemConfiguration(definition.Id, source.Kind, source.ObjectId);
                    if (item == null) continue;
                    PluginOfKind[source.Kind] = definition.Id;
                    PluginLog.InfoOnce(nameof(CameraResolver), "plugin|" + source.Kind, "Items of kind " + source.Kind + " belong to the plugin '" + definition.Name + "'.");
                    return item;
                }
                catch
                {
                    // Not this plugin's.
                }
            }

            PluginOfKind[source.Kind] = Guid.Empty;
            PluginLog.InfoOnce(nameof(CameraResolver), "none|" + source.Kind, "No plugin knows items of kind " + source.Kind + "; their cameras cannot be found.");
            return null;
        }

        /// <summary>What each source id turned out to be (null = nothing; looked for again after a minute).</summary>
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, (Item? Item, DateTime At)> ById = new System.Collections.Concurrent.ConcurrentDictionary<Guid, (Item?, DateTime)>();

        private static readonly Guid[] DeviceKinds = { Kind.Camera, Kind.InputEvent, Kind.Output, Kind.Hardware, Kind.Microphone, Kind.Speaker, Kind.Metadata, Kind.AccessControlUnit };

        /// <summary>
        /// An event the Alarm Manager reads back from the Event Server names its source by id, without a kind (seen
        /// with the Intrusion plugin's points). So the id is looked up among XProtect's own devices first, then among
        /// the item kinds every installed plugin declares. The answer is kept per id.
        /// </summary>
        private static Item? FindById(FQID source)
        {
            Guid id = source.ObjectId;
            if (id == Guid.Empty)
            {
                PluginLog.InfoOnce(nameof(CameraResolver), "noid", "An event's source has neither a kind nor an id; its cameras cannot be found.");
                return null;
            }

            if (ById.TryGetValue(id, out var known) && (known.Item != null || DateTime.UtcNow - known.At < TimeSpan.FromMinutes(1))) return known.Item;

            Item? found = null;
            var servers = new List<ServerId>();
            if (source.ServerId != null) servers.Add(source.ServerId);
            if (EnvironmentManager.Instance.MasterSite?.ServerId is ServerId master && !servers.Contains(master)) servers.Add(master);
            foreach (Guid kind in DeviceKinds)
            {
                foreach (ServerId server in servers)
                {
                    try { found = Configuration.Instance.GetItem(server, id, kind); }
                    catch { found = null; }
                    if (found != null) break;
                }

                if (found != null) break;
            }

            if (found == null)
            {
                foreach (PluginDefinition definition in EnvironmentManager.Instance.AllPluginDefinitions ?? new List<PluginDefinition>())
                {
                    foreach (Guid kind in KindsOf(definition))
                    {
                        try { found = Configuration.Instance.GetItemConfiguration(definition.Id, kind, id); }
                        catch { found = null; }
                        if (found == null) continue;
                        // XProtect may answer by id whichever plugin and kind are asked, so report the item's own kind.
                        Guid actual = found.FQID?.Kind ?? kind;
                        PluginLog.InfoOnce(nameof(CameraResolver), "byid|" + actual, "Event sources without a kind found as items of kind " + actual
                            + (actual == kind ? " of the plugin '" + definition.Name + "'." : " (asked through the plugin '" + definition.Name + "')."));
                        break;
                    }

                    if (found != null) break;
                }
            }

            if (found == null) PluginLog.InfoOnce(nameof(CameraResolver), "unknown|" + id, "An event's source (id " + id + ") is not a device or plugin item this Smart Client knows.");
            ById[id] = (found, DateTime.UtcNow);
            return found;
        }

        private static List<Guid> KindsOf(PluginDefinition definition)
        {
            var kinds = new List<Guid>();
            try { Collect(definition.ItemNodes, kinds); }
            catch { /* A plugin whose item nodes cannot be read has no kinds to offer. */ }
            return kinds;
        }

        private static void Collect(IEnumerable<VideoOS.Platform.Admin.ItemNode>? nodes, List<Guid> kinds)
        {
            foreach (VideoOS.Platform.Admin.ItemNode node in nodes ?? Enumerable.Empty<VideoOS.Platform.Admin.ItemNode>())
            {
                if (node == null) continue;
                if (node.ItemKind != Guid.Empty && !kinds.Contains(node.ItemKind)) kinds.Add(node.ItemKind);
                Collect(node.ItemNodes, kinds);
            }
        }

        private static Guid FindPlugin(Guid kind)
        {
            foreach (PluginDefinition definition in EnvironmentManager.Instance.AllPluginDefinitions ?? new List<PluginDefinition>())
            {
                try
                {
                    if (Defines(definition.ItemNodes, kind)) return definition.Id;
                }
                catch
                {
                    // A plugin whose item nodes cannot be read defines nothing we need.
                }
            }

            return Guid.Empty;
        }

        private static bool Defines(IEnumerable<VideoOS.Platform.Admin.ItemNode>? nodes, Guid kind)
        {
            foreach (VideoOS.Platform.Admin.ItemNode node in nodes ?? Enumerable.Empty<VideoOS.Platform.Admin.ItemNode>())
            {
                if (node == null) continue;
                if (node.ItemKind == kind || Defines(node.ItemNodes, kind)) return true;
            }

            return false;
        }
    }

    /// <summary>Puts alarms or events on the Smart Client's own export list, with the operator's before / after times.</summary>
    internal static class ExportSender
    {
        public static void AddAlarms(IReadOnlyList<Alarm> alarms, string from)
        {
            var sources = alarms.Where(a => a?.EventHeader != null)
                .Select(a => new ClipSource(Times.AsUtc(a.EventHeader.Timestamp), CameraResolver.ForAlarm(a)))
                .ToList();
            Send(sources, alarms.Count, alarms.Count == 1 ? "alarm" : "alarms", from);
        }

        public static void AddEvents(IReadOnlyList<BaseEvent> events, string from)
        {
            var sources = events.Where(e => e?.EventHeader != null)
                .Select(e => new ClipSource(Times.AsUtc(e.EventHeader.Timestamp), CameraResolver.ForEvent(e)))
                .ToList();
            Send(sources, events.Count, events.Count == 1 ? "event" : "events", from);
        }

        /// <summary>Clips already planned (an XProtect rule sent them): straight onto the export list.</summary>
        public static void AddClips(IReadOnlyList<Clip> clips, string from, string what)
        {
            try
            {
                var items = new List<(FQID device, VideoOS.Platform.Util.TimeInterval interval)>();
                foreach (Clip clip in clips)
                {
                    Item? camera = Configuration.Instance.GetItem(clip.Camera, Kind.Camera);
                    if (camera != null) items.Add((camera.FQID, new VideoOS.Platform.Util.TimeInterval(clip.From, clip.To)));
                }

                // XProtect gives a Smart Client only the cameras its user's roles include, so a clip of any other
                // camera (or of one removed since) is left out: that user may not export it.
                string unseen = items.Count < clips.Count
                    ? " " + (clips.Count - items.Count) + " of its " + clips.Count + " clip(s) are of cameras the signed-in user cannot see (their roles do not include them, or they were removed), so they were left out."
                    : string.Empty;
                if (items.Count == 0)
                {
                    PluginLog.Info(nameof(ExportSender), from + ": \"" + what + "\" added nothing." + unseen);
                    return;
                }

                EnvironmentManager.Instance.SendMessage(new Message(MessageId.SmartClient.AddToExportCommand,
                    new AddToExportCommandData { ItemsToExport = items, ShowConfirmationToasts = true }));
                PluginLog.Info(nameof(ExportSender), from + ": \"" + what + "\" -> " + items.Count + " clip(s)." + unseen);
            }
            catch (Exception ex)
            {
                PluginLog.Error(nameof(ExportSender), ex);
            }
        }

        private static void Send(List<ClipSource> sources, int count, string noun, string from)
        {
            try
            {
                if (count == 0)
                {
                    Notice.Show("Select one or more " + (noun.StartsWith("event", StringComparison.Ordinal) ? "events" : "alarms") + " first.", false);
                    return;
                }

                ExportWindow window = ToolSettings.Load();
                IReadOnlyList<Clip> clips = ClipPlanner.Plan(sources, window);
                var items = new List<(FQID device, VideoOS.Platform.Util.TimeInterval interval)>();
                foreach (Clip clip in clips)
                {
                    Item? camera = Configuration.Instance.GetItem(clip.Camera, Kind.Camera);
                    if (camera != null) items.Add((camera.FQID, new VideoOS.Platform.Util.TimeInterval(clip.From, clip.To)));
                }

                if (items.Count == 0)
                {
                    Notice.Show(count == 1 ? "This " + noun + " has no camera to export." : "None of these " + noun + " has a camera to export.", true);
                    PluginLog.Info(nameof(ExportSender), from + ": " + count + " " + noun + ", no cameras.");
                    return;
                }

                // XProtect shows its own notice of what was added, and refuses what this user may not export.
                EnvironmentManager.Instance.SendMessage(new Message(MessageId.SmartClient.AddToExportCommand,
                    new AddToExportCommandData { ItemsToExport = items, ShowConfirmationToasts = true }));
                PluginLog.Info(nameof(ExportSender), from + ": " + count + " " + noun + " -> " + items.Count + " clip(s), " + window.Describe() + ".");
            }
            catch (Exception ex)
            {
                PluginLog.Error(nameof(ExportSender), ex);
                Notice.Show("Could not add to the export list: " + ex.Message, true);
            }
        }
    }
}
