using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using XpAlarmTools.Core;

namespace XpAlarmTools.Plugin
{
    /// <summary>
    /// Smart Client: keeps what other plugins send about their event sources.
    ///   - Camera lists (<see cref="SourceCameras"/>), so the preview, the export list, evidence locks and incidents
    ///     get a source's cameras even where the Smart Client's configuration cannot say (Intrusion Central's points
    ///     are Access Control units).
    ///   - Extra columns for the alarm lists (<see cref="SourceColumns"/>), e.g. Intrusion Central's Panel and Area.
    /// Asks for both when it starts and again every five minutes until something arrives; publishers also send
    /// theirs when it changes.
    /// </summary>
    internal sealed class SourceCamerasRelay
    {
        public static readonly SourceCamerasRelay Instance = new SourceCamerasRelay();

        private readonly MessageBus _bus = new MessageBus(Ids.SourceCamerasMessage);
        private readonly MessageBus _columnsBus = new MessageBus(Ids.SourceColumnsMessage);
        private readonly ConcurrentDictionary<Guid, SourceColumns.Table> _tables = new ConcurrentDictionary<Guid, SourceColumns.Table>();
        private int _columnsVersion;
        private readonly ConcurrentDictionary<Guid, IReadOnlyDictionary<Guid, IReadOnlyList<Guid>>> _byPublisher =
            new ConcurrentDictionary<Guid, IReadOnlyDictionary<Guid, IReadOnlyList<Guid>>>();
        private Timer? _timer;
        private int _ticks;
        private long _askedAt;

        public void Start()
        {
            _bus.Received += OnReceived;
            _columnsBus.Received += OnColumnsReceived;
            try
            {
                _bus.Start();
                _columnsBus.Start();
            }
            catch (Exception ex)
            {
                PluginLog.ErrorOnce(nameof(SourceCamerasRelay), "start", ex);
            }

            // Every 10 s: follow XProtect's connection after signing in again. Ask at 10 s, then every 5 minutes
            // while nothing has arrived (a publisher may start after this Smart Client).
            _timer = new Timer(_ => Tick(), null, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10));
        }

        /// <summary>
        /// The Event Server: take in the cameras other plugins name, so rule actions can use a source's cameras too.
        /// The message bus is not started here (starting it while the Event Server starts kept other plugins'
        /// addressed answers from arriving); <see cref="AskSoon"/> starts it the first time a rule needs cameras.
        /// </summary>
        public void ListenInEventServer() => _bus.Received += OnReceived;

        /// <summary>A publisher has sent its list of sources' cameras since this process started.</summary>
        public bool HasCameraLists => !_byPublisher.IsEmpty;

        public void Stop()
        {
            _timer?.Dispose();
            _timer = null;
            _bus.Received -= OnReceived;
            _columnsBus.Received -= OnColumnsReceived;
            _bus.Dispose();
            _columnsBus.Dispose();
        }

        /// <summary>
        /// A source no publisher has named cameras for (e.g. an Access Control unit right after the Event Server
        /// restarted and its list went out before this Smart Client reconnected): ask now, at most every 30 s.
        /// </summary>
        public void AskSoon()
        {
            long now = DateTime.UtcNow.Ticks;
            long last = Interlocked.Read(ref _askedAt);
            if (now - last < TimeSpan.FromSeconds(30).Ticks || Interlocked.CompareExchange(ref _askedAt, now, last) != last) return;
            Ask();
        }

        /// <summary>Goes up each time a publisher's columns arrive, so a list can tell it must refresh.</summary>
        public int ColumnsVersion => Volatile.Read(ref _columnsVersion);

        /// <summary>The extra columns' titles, every publisher's, in the order they arrived; empty when none.</summary>
        public IReadOnlyList<string> ColumnTitles =>
            _tables.Values.SelectMany(t => t.Titles).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        /// <summary>The source's value in an extra column; empty when no publisher gave one.</summary>
        public string ColumnValue(Guid source, string title)
        {
            foreach (SourceColumns.Table table in _tables.Values)
            {
                string value = table.ValueOf(source, title);
                if (value.Length > 0) return value;
            }

            return string.Empty;
        }

        /// <summary>Every source the publishers gave column values for: title → value, the first publisher's value winning.</summary>
        public IReadOnlyList<IReadOnlyDictionary<string, string>> SourceValues()
        {
            var bySource = new Dictionary<Guid, Dictionary<string, string>>();
            foreach (SourceColumns.Table table in _tables.Values)
            {
                foreach (KeyValuePair<Guid, IReadOnlyList<string>> row in table.Rows)
                {
                    if (!bySource.TryGetValue(row.Key, out Dictionary<string, string>? values))
                    {
                        values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        bySource[row.Key] = values;
                    }

                    for (int i = 0; i < table.Titles.Count && i < row.Value.Count; i++)
                    {
                        if (row.Value[i].Length > 0 && !values.ContainsKey(table.Titles[i])) values[table.Titles[i]] = row.Value[i];
                    }
                }
            }

            return bySource.Values.ToList<IReadOnlyDictionary<string, string>>();
        }

        /// <summary>The cameras a publisher named for this source; empty when none did.</summary>
        public IReadOnlyList<Guid> CamerasFor(Guid source)
        {
            var cameras = new List<Guid>();
            foreach (var list in _byPublisher.Values)
            {
                if (!list.TryGetValue(source, out IReadOnlyList<Guid>? named)) continue;
                foreach (Guid camera in named) if (!cameras.Contains(camera)) cameras.Add(camera);
            }

            return cameras;
        }

        private void Tick()
        {
            _bus.Restore();
            _columnsBus.Restore();
            int tick = Interlocked.Increment(ref _ticks);
            if (tick == 1 || ((_byPublisher.IsEmpty || _tables.IsEmpty) && tick % 30 == 0)) Ask();
        }

        private void Ask()
        {
            Interlocked.Exchange(ref _askedAt, DateTime.UtcNow.Ticks);
            try
            {
                _bus.Send(Ids.SourceCamerasRequest, SourceCameras.Version);
                _columnsBus.Send(Ids.SourceColumnsRequest, SourceColumns.Version);
                PluginLog.InfoOnce(nameof(SourceCamerasRelay), "asked", "Asked other plugins for their event sources' cameras and columns.");
            }
            catch (Exception ex)
            {
                PluginLog.ErrorOnce(nameof(SourceCamerasRelay), "ask", ex);
            }
        }

        private void OnColumnsReceived(object? sender, string text)
        {
            if (!SourceColumns.TryRead(text, out Guid publisher, out SourceColumns.Table table)) return;
            bool first = !_tables.ContainsKey(publisher);
            _tables[publisher] = table;
            Interlocked.Increment(ref _columnsVersion);
            if (first)
            {
                PluginLog.Info(nameof(SourceCamerasRelay), "A plugin added " + table.Titles.Count + " column(s) to the alarm lists, with values for "
                    + table.Rows.Count + " event source(s).");
            }
        }

        private void OnReceived(object? sender, string text)
        {
            if (!SourceCameras.TryRead(text, out Guid publisher, out var sources)) return;
            bool first = !_byPublisher.ContainsKey(publisher);
            _byPublisher[publisher] = sources;
            if (first)
            {
                PluginLog.Info(nameof(SourceCamerasRelay), "A plugin named the cameras of " + sources.Count + " event source(s) ("
                    + sources.Values.Sum(c => c.Count) + " camera link(s)).");
            }
        }
    }
}
