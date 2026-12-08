using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using VideoOS.Platform.Proxy.Alarm;
using Condition = VideoOS.Platform.Proxy.Alarm.Condition;
using VideoOS.Platform.UI.Controls;
using XpAlarmTools.Core;

namespace XpAlarmTools.Plugin
{
    /// <summary>
    /// The filter controls in the bar above an alarm list: State and Priority (alarms only), Hidden (messages hidden
    /// for everyone, right-click › Hide) and Clear.
    ///
    /// They act on XProtect's own server query, so they hold across every page of the list and for rows that
    /// arrive later. XProtect's filter manager keeps one value per field and cannot express them, and the events
    /// cache ignores any filter it is handed (EventCacheController.GetFetchSession always builds the query from the
    /// filter manager's stored AlarmFilter). So to start a query with them, the bar adds its conditions to that
    /// stored filter, restarts the list exactly as XProtect does (StartNewFetchSession, which copies the filter into
    /// the new query), and at once puts the stored filter back as it was. The conditions must never stay there:
    /// XProtect saves that filter with the view when the page closes and reads "is not" back as "is" (the list then
    /// came up empty until a filter was clicked; <see cref="SavedFilters"/> cleans up what earlier builds left).
    ///
    /// Each query XProtect starts by itself (a page opening, its filter, Clear Filter) is checked once; if it lacks
    /// the bar's conditions, the list is restarted with them, after the page has connected to its servers. Until
    /// then, and for anything the server does not filter, rows the conditions rule out are hidden on screen.
    /// With nothing set the bar leaves the list alone.
    ///
    /// NOT A SUPPORTED XPROTECT API: see <see cref="AlarmListAccess"/>. UI thread only.
    /// </summary>
    internal sealed class FilterBar
    {
        private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        /// <summary>Each list's filter, kept with the list so it survives switching between alarms and events.</summary>
        private static readonly ConditionalWeakTable<System.Windows.Forms.Control, ListFilter> Filters = new ConditionalWeakTable<System.Windows.Forms.Control, ListFilter>();

        private readonly object _page;
        private readonly bool _isEvents;
        private readonly ListFilter _filter;
        private readonly object? _cache;
        private readonly object? _filterManager;
        private readonly Button? _state;
        private readonly Button? _priority;
        private readonly Button _hidden;
        private readonly Button? _clear;
        private readonly Queue<DateTime> _autoRestarts = new Queue<DateTime>();
        private bool _working = true;

        /// <summary>The query the bar last started, and the last query XProtect started that the bar has checked.</summary>
        private object? _ourSession;
        private object? _checkedSession;

        /// <summary>The list's rows, so rows a query without the conditions still holds can be hidden on screen.</summary>
        private readonly ListView _rows;
        private Predicate<object>? _rowFilter;
        private IReadOnlyList<FilterTerm> _onScreen = Array.Empty<FilterTerm>();

        public FilterBar(System.Windows.Forms.Control list, object page, bool isEvents, ListView rows)
        {
            _page = page;
            _isEvents = isEvents;
            _rows = rows;
            _filter = Filters.GetValue(list, _ => new ListFilter());
            _cache = AlarmListAccess.Field(page, XProtectAlarms.AlarmListCacheField);
            _filterManager = AlarmListAccess.Field(page, XProtectAlarms.FilterManagerField);

            if (!isEvents)
            {
                _state = MenuButton(() => "State: " + ListFilter.Summary(FilterChoice.States, _filter.States), () => ChoiceMenu(FilterChoice.States, _filter.States));
                _state.Margin = new Thickness(18, 0, 0, 0);
                _priority = MenuButton(() => "Priority: " + ListFilter.Summary(FilterChoice.Priorities, _filter.Priorities), () => ChoiceMenu(FilterChoice.Priorities, _filter.Priorities));
                _clear = new VideoOSButtonTextSmall { Content = "Clear", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0), ToolTip = "Show Every State and Priority Again" };
                _clear.Click += (s, e) =>
                {
                    _filter.Clear();
                    Changed();
                };
            }

            _hidden = MenuButton(() => "Hidden (" + ToolSettings.Options.Hidden.Count + ")", HiddenMenu);

            if (_cache == null || _filterManager == null)
            {
                _working = false;
                PluginLog.InfoOnce(nameof(FilterBar), "parts", "The alarm list has no cache or filter manager where expected; the filter bar is off.");
            }

            ShowState();
        }

        /// <summary>State, Priority and Clear (alarms only), in order, for beside XProtect's Clear Filter.</summary>
        public IEnumerable<FrameworkElement> FilterControls
        {
            get
            {
                if (!_working) yield break;
                if (_state != null) yield return _state;
                if (_priority != null) yield return _priority;
                if (_clear != null) yield return _clear;
            }
        }

        /// <summary>The Hidden (N) menu, for the right side of the bar; null when the filter bar cannot work.</summary>
        public FrameworkElement? HiddenMenuButton => _working ? _hidden : null;

        /// <summary>Settings changed (a message hidden or shown again, here or on another Smart Client): update the count and the query.</summary>
        public void SettingsChanged()
        {
            ShowState();
            Sync(operatorChange: true);
        }

        /// <summary>
        /// A page XProtect has just built: first take out what earlier builds left in its saved filters, then hide
        /// on screen what the conditions rule out. Its query is restarted with them by <see cref="Tick"/> once it
        /// has connected to its servers.
        /// </summary>
        public void Attach(System.Windows.Forms.Control list)
        {
            if (!_working || _filterManager == null) return;
            SavedFilters.Repair(list, _filterManager, _isEvents, ToolSettings.Options.Hidden);
            Sync(operatorChange: false);
        }

        /// <summary>Called twice a second: keeps the on-screen hiding in place, and gives a new query of XProtect's the conditions.</summary>
        public void Tick()
        {
            if (_rowFilter != null && !ReferenceEquals(_rows.Items.Filter, _rowFilter))
            {
                try { _rows.Items.Filter = _rowFilter; }
                catch (Exception ex) { PluginLog.ErrorOnce(nameof(FilterBar), "keep", ex); }
            }

            Sync(operatorChange: false);
        }

        /// <summary>
        /// Brings the running query in line with the bar. An operator's change is always applied. Otherwise only a
        /// query XProtect started by itself is looked at, once; restarting it is braked (at most 3 in 5 seconds) so
        /// the bar and the list can never restart each other in a loop.
        /// </summary>
        private void Sync(bool operatorChange)
        {
            if (!_working) return;
            try
            {
                IReadOnlyList<FilterTerm> terms = _filter.Terms(_isEvents, ToolSettings.Options.Hidden);
                if (!_onScreen.SequenceEqual(terms)) OnScreen(terms);

                object? session = AlarmListAccess.Field(_cache, "_currentSession");
                AlarmFilter? stored = StoredFilter();
                if (session == null || stored == null) return;    // XProtect has not started this list's query yet.
                if (!operatorChange && (ReferenceEquals(session, _ourSession) || ReferenceEquals(session, _checkedSession))) return;

                // The query should be XProtect's own conditions plus the bar's, and nothing else.
                List<Condition> running = Conditions(SessionFilter(session));
                List<Condition> own = Conditions(stored);
                bool right = terms.All(t => Has(running, t)) && running.All(c => own.Any(o => Same(o, c)) || terms.Any(t => Matches(c, t)));
                if (right)
                {
                    _checkedSession = session;
                    return;
                }

                if (operatorChange)
                {
                    _autoRestarts.Clear();
                }
                else
                {
                    DateTime now = DateTime.UtcNow;
                    while (_autoRestarts.Count > 0 && now - _autoRestarts.Peek() > TimeSpan.FromSeconds(5)) _autoRestarts.Dequeue();
                    if (_autoRestarts.Count >= 3)
                    {
                        _checkedSession = session;
                        PluginLog.InfoOnce(nameof(FilterBar), "brake", "The list kept restarting; the filter bar left a query alone (rows it rules out stay hidden on screen).");
                        return;
                    }
                }

                if (Restart(stored, terms, terms.Count == 0 ? "cleared" : terms.Count + " condition(s)") && !operatorChange) _autoRestarts.Enqueue(DateTime.UtcNow);
            }
            catch (Exception ex)
            {
                PluginLog.ErrorOnce(nameof(FilterBar), "apply", ex);
            }
        }

        /// <summary>Hides on screen the rows the conditions rule out (the query itself does the same once it is restarted).</summary>
        private void OnScreen(IReadOnlyList<FilterTerm> terms)
        {
            _onScreen = terms;
            try
            {
                if (terms.Count == 0)
                {
                    if (_rowFilter != null && ReferenceEquals(_rows.Items.Filter, _rowFilter)) _rows.Items.Filter = null;
                    _rowFilter = null;
                    return;
                }

                List<FilterTerm> copy = terms.ToList();
                _rowFilter = row => row == null || copy.All(t => t.Allows(target => RowValue(row, target)));
                _rows.Items.Filter = _rowFilter;
            }
            catch (Exception ex)
            {
                PluginLog.ErrorOnce(nameof(FilterBar), "screen", ex);
            }
        }

        /// <summary>A row's value for a condition target: its message, source, or state / priority level.</summary>
        private static object? RowValue(object row, string target)
        {
            switch (target)
            {
                case "Message": return RowFields.Message(row);
                case "SourceName": return RowFields.Source(row);
                case "State":
                case "Priority": return row.GetType().GetProperty(target, BindingFlags.Instance | BindingFlags.Public)?.GetValue(row);
                default: return null;
            }
        }

        private void Changed()
        {
            ShowState();
            Sync(operatorChange: true);
        }

        /// <summary>
        /// Restarts the list exactly as XProtect does when its own filter changes: the cache's StartNewFetchSession
        /// stops the old session, starts a new one from a copy of the filter, empties the rows on screen and fetches
        /// again. The bar's conditions are in the stored filter only during that call. Waits (returns false) until
        /// the page has connected to its servers: XProtect stops every server not in the list it is given.
        /// </summary>
        private bool Restart(AlarmFilter stored, IReadOnlyList<FilterTerm> terms, string why)
        {
            if (_cache == null) return false;
            MethodInfo? startNew = _cache.GetType().GetMethod("StartNewFetchSession", AnyInstance, null, new[] { typeof(AlarmFilter), typeof(List<VideoOS.Platform.ServerId>) }, null);
            if (startNew == null)
            {
                _working = false;
                PluginLog.InfoOnce(nameof(FilterBar), "start", "The alarm list cannot be restarted with a filter; the filter bar is off.");
                return false;
            }

            List<VideoOS.Platform.ServerId> connected = (AlarmListAccess.Field(_cache, "_serverControllers") as IDictionary)?.Keys.OfType<VideoOS.Platform.ServerId>().ToList()
                ?? new List<VideoOS.Platform.ServerId>();
            if (connected.Count == 0) return false;

            // The servers XProtect's own filter fetches from, as XProtect passes them; else every connected server.
            string from = "filter";
            List<VideoOS.Platform.ServerId>? servers = (_filterManager?.GetType().GetProperty("ServersInFilter", AnyInstance)?.GetValue(_filterManager)
                as IEnumerable<VideoOS.Platform.ServerId>)?.Where(s => s != null).ToList();
            if (servers == null || servers.Count == 0)
            {
                from = "page";
                servers = connected;
            }

            lock (stored)
            {
                Condition[]? own = stored.Conditions;
                try
                {
                    stored.Conditions = (own ?? new Condition[0]).Concat(terms.Select(ToCondition)).ToArray();
                    startNew.Invoke(_cache, new object[] { stored, servers });
                }
                finally
                {
                    stored.Conditions = own;
                }
            }

            _ourSession = AlarmListAccess.Field(_cache, "_currentSession");
            PluginLog.Info(nameof(FilterBar), "List query updated (" + (_isEvents ? "events" : "alarms") + ", " + why + ", " + servers.Count + " server(s) from the " + from + ").");
            return true;
        }

        /// <summary>
        /// The filter object XProtect's filter manager keeps for this list (CustomAlarmFilter.Filter): XProtect's
        /// own conditions, which both caches build their query from and which is saved with the view.
        /// </summary>
        private AlarmFilter? StoredFilter() => _filterManager?.GetType().GetProperty("AlarmFilter", AnyInstance)?.GetValue(_filterManager) as AlarmFilter;

        /// <summary>A query's filter (an AlarmFilter, or an EventFilter while the list shows events).</summary>
        private static object? SessionFilter(object session) => session.GetType().GetProperty("Filter", AnyInstance)?.GetValue(session);

        private static bool Same(Condition a, Condition b) => a.Target == b.Target && a.Operator == b.Operator && Equals(a.Value, b.Value);

        private static List<Condition> Conditions(object? filter)
        {
            var list = new List<Condition>();
            if (filter?.GetType().GetProperty("Conditions")?.GetValue(filter) is IEnumerable conditions)
            {
                foreach (object item in conditions)
                {
                    if (item is Condition condition) list.Add(condition);
                }
            }

            return list;
        }

        private static bool Has(List<Condition> conditions, FilterTerm term) => conditions.Any(c => Matches(c, term));

        private static bool Matches(Condition condition, FilterTerm term) =>
            condition.Target.ToString() == term.Target && condition.Operator.ToString() == term.Operator && Equals(condition.Value, term.Value);

        private static Condition ToCondition(FilterTerm term) => new Condition
        {
            Target = (Target)Enum.Parse(typeof(Target), term.Target),
            Operator = (Operator)Enum.Parse(typeof(Operator), term.Operator),
            Value = term.Value,
        };

        private void ShowState()
        {
            foreach (Button? button in new[] { _state, _priority, _hidden })
            {
                if (button?.Tag is Func<string> title) button.Content = title();
            }

            _hidden.IsEnabled = ToolSettings.Options.Hidden.Count > 0;
            if (_clear != null) _clear.IsEnabled = !_filter.IsEmpty;
        }

        private Button MenuButton(Func<string> title, Func<ContextMenu> menu)
        {
            var button = new VideoOSButtonSecondarySmall { Tag = title, Content = title(), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            button.Click += (s, e) =>
            {
                ContextMenu opened = menu();
                opened.PlacementTarget = button;
                opened.Placement = PlacementMode.Bottom;
                opened.IsOpen = true;
            };
            return button;
        }

        /// <summary>A menu of ticks (stays open while ticking), e.g. New / In Progress / On Hold / Closed.</summary>
        private ContextMenu ChoiceMenu(IReadOnlyList<FilterChoice> choices, HashSet<int> chosen)
        {
            var menu = new ContextMenu();
            foreach (FilterChoice choice in choices)
            {
                var item = new MenuItem { Header = choice.Label, IsCheckable = true, IsChecked = chosen.Contains(choice.Level), StaysOpenOnClick = true };
                item.Click += (s, e) =>
                {
                    if (item.IsChecked) chosen.Add(choice.Level);
                    else chosen.Remove(choice.Level);
                    Changed();
                };
                menu.Items.Add(item);
            }

            return menu;
        }

        /// <summary>The hidden messages, each with Show Again.</summary>
        private ContextMenu HiddenMenu()
        {
            var menu = new ContextMenu();
            foreach (string message in ToolSettings.Options.Hidden)
            {
                var item = new MenuItem { Header = "Show \"" + message + "\" Again" };
                item.Click += (s, e) =>
                {
                    try { ToolSettings.Unhide(message); }
                    catch (Exception ex) { Notice.Show(ex.Message, true); }
                };
                menu.Items.Add(item);
            }

            if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = "Nothing Hidden", IsEnabled = false });
            return menu;
        }
    }
}
