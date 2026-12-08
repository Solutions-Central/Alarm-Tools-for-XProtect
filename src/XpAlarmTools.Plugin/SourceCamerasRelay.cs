using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using XpAlarmTools.Core;

namespace XpAlarmTools.Plugin
{
    /// <summary>
    /// Smart Client: keeps the camera lists other plugins send for their event sources (<see cref="SourceCameras"/>),
    /// so the preview, the export list, evidence locks and incidents get a source's cameras even where the Smart
    /// Client's configuration cannot say (Intrusion Central's points are Access Control units). Asks for the lists
    /// when it starts and again every five minutes until one arrives; publishers also send theirs when it changes.
    /// </summary>
    internal sealed class SourceCamerasRelay
    {
        public static readonly SourceCamerasRelay Instance = new SourceCamerasRelay();

        private readonly MessageBus _bus = new MessageBus(Ids.SourceCamerasMessage);
        private readonly ConcurrentDictionary<Guid, IReadOnlyDictionary<Guid, IReadOnlyList<Guid>>> _byPublisher =
            new ConcurrentDictionary<Guid, IReadOnlyDictionary<Guid, IReadOnlyList<Guid>>>();
        private Timer? _timer;
        private int _ticks;
        private long _askedAt;

        public void Start()
        {
            _bus.Received += OnReceived;
            try { _bus.Start(); }
            catch (Exception ex) { PluginLog.ErrorOnce(nameof(SourceCamerasRelay), "start", ex); }

            // Every 10 s: follow XProtect's connection after signing in again. Ask at 10 s, then every 5 minutes
            // while nothing has arrived (a publisher may start after this Smart Client).
            _timer = new Timer(_ => Tick(), null, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10));
        }

        public void Stop()
        {
            _timer?.Dispose();
            _timer = null;
            _bus.Received -= OnReceived;
            _bus.Dispose();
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
            int tick = Interlocked.Increment(ref _ticks);
            if (tick == 1 || (_byPublisher.IsEmpty && tick % 30 == 0)) Ask();
        }

        private void Ask()
        {
            Interlocked.Exchange(ref _askedAt, DateTime.UtcNow.Ticks);
            try
            {
                _bus.Send(Ids.SourceCamerasRequest, SourceCameras.Version);
                PluginLog.InfoOnce(nameof(SourceCamerasRelay), "asked", "Asked other plugins for their event sources' cameras.");
            }
            catch (Exception ex)
            {
                PluginLog.ErrorOnce(nameof(SourceCamerasRelay), "ask", ex);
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
