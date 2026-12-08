using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using VideoOS.Platform;
using VideoOS.Platform.Data;
using VideoOS.Platform.Messaging;
using VideoOS.Platform.Proxy.AlarmClient;
using XpAlarmTools.Core;

namespace XpAlarmTools.Plugin
{
    /// <summary>
    /// Adds Alarm Tools' controls to every XProtect alarm list on screen:
    ///   - in the bar above the list: State / Priority filters right after Clear Filter, and the Alarms / Events
    ///     switch with the Hidden menu on the right, just left of XProtect's own buttons;
    ///   - at the top of the list's right-click menu: Send To (<see cref="SendToMenu"/>) and Hide "…".
    /// Send To works on the rows selected in that list (one or many), alarms or events.
    ///
    /// NOT A SUPPORTED XPROTECT API: see <see cref="AlarmListAccess"/>. Switching between alarms and events makes
    /// XProtect build a new page for the list, so pages are checked twice a second and each new page gets the
    /// controls again. UI thread only.
    /// </summary>
    internal sealed class AlarmListDecorator
    {
        public static readonly AlarmListDecorator Instance = new AlarmListDecorator();

        /// <summary>More rows than this are refused, so one click cannot stall the Smart Client on a huge selection.</summary>
        public const int MaxRows = 200;

        private readonly List<WeakReference<System.Windows.Forms.Control>> _lists = new List<WeakReference<System.Windows.Forms.Control>>();
        private readonly ConditionalWeakTable<object, PageParts> _pages = new ConditionalWeakTable<object, PageParts>();
        private readonly DispatcherTimer _pagesTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        private readonly DispatcherTimer _scanTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        private readonly List<WeakReference<PageParts>> _decorated = new List<WeakReference<PageParts>>();
        private Dispatcher? _dispatcher;
        private object? _workspaceReceiver;
        private object? _alarmReceiver;

        private AlarmListDecorator()
        {
            _pagesTimer.Tick += (s, e) => CheckPages();
            _scanTimer.Tick += (s, e) => Scan();
        }

        public void Start()
        {
            _dispatcher = Dispatcher.CurrentDispatcher;
            _scanTimer.Start();
            _pagesTimer.Start();
            _workspaceReceiver = EnvironmentManager.Instance.RegisterReceiver(OnWorkspaceShown, new MessageIdFilter(MessageId.SmartClient.ShownWorkSpaceChangedIndication));

            // XProtect's alarm plugin posts every new alarm inside the Smart Client under this id.
            _alarmReceiver = EnvironmentManager.Instance.RegisterReceiver(OnNewAlarm, new MessageIdFilter(MessageId.Server.NewAlarmIndication));
            ToolSettings.Changed += OnSettingsChanged;
        }

        public void Stop()
        {
            _scanTimer.Stop();
            _pagesTimer.Stop();
            ToolSettings.Changed -= OnSettingsChanged;
            foreach (object? receiver in new[] { _workspaceReceiver, _alarmReceiver })
            {
                if (receiver == null) continue;
                try { EnvironmentManager.Instance.UnRegisterReceiver(receiver); } catch { }
            }

            _workspaceReceiver = null;
            _alarmReceiver = null;
            _lists.Clear();
            _decorated.Clear();
        }

        /// <summary>A tab was opened: look for its alarm list at once rather than at the next scan.</summary>
        private object? OnWorkspaceShown(Message message, FQID destination, FQID sender)
        {
            _dispatcher?.BeginInvoke(new Action(Scan), DispatcherPriority.Background);
            return null;
        }

        /// <summary>An alarm came in: every list showing events goes back to alarms (unless turned off in Settings).</summary>
        private object? OnNewAlarm(Message message, FQID destination, FQID sender)
        {
            _dispatcher?.BeginInvoke(new Action(() =>
            {
                try
                {
                    if (!ToolSettings.Options.SwitchToAlarms) return;
                    int switched = 0;
                    foreach (var weak in _lists)
                    {
                        if (!weak.TryGetTarget(out var control) || control.IsDisposed) continue;
                        object? page = AlarmListAccess.Field(control, XProtectAlarms.AlarmListViewField);
                        if (page?.GetType().Name != XProtectAlarms.EventViewTypeName) continue;
                        if (AlarmListAccess.SetEventMode(control, false)) switched++;
                    }

                    if (switched > 0)
                    {
                        PluginLog.Info(nameof(AlarmListDecorator), "An alarm came in: " + switched + " list(s) switched from events to alarms.");
                        CheckSoon();
                    }
                }
                catch (Exception ex)
                {
                    PluginLog.ErrorOnce(nameof(AlarmListDecorator), "newalarm", ex);
                }
            }));
            return null;
        }

        /// <summary>Colour rules changed: recolour every list on screen.</summary>
        private void OnSettingsChanged(object? sender, EventArgs e)
        {
            _dispatcher?.BeginInvoke(new Action(() =>
            {
                for (int i = _decorated.Count - 1; i >= 0; i--)
                {
                    if (_decorated[i].TryGetTarget(out PageParts? parts)) parts.SettingsChanged();
                    else _decorated.RemoveAt(i);
                }
            }));
        }

        private void Scan()
        {
            try
            {
                foreach (System.Windows.Forms.Control control in AlarmListAccess.FindListControls(visibleOnly: false))
                {
                    if (!_lists.Any(w => w.TryGetTarget(out var known) && ReferenceEquals(known, control)))
                    {
                        _lists.Add(new WeakReference<System.Windows.Forms.Control>(control));
                    }
                }

                CheckPages();
            }
            catch (Exception ex)
            {
                PluginLog.ErrorOnce(nameof(AlarmListDecorator), "scan", ex);
            }
        }

        private void CheckPages()
        {
            for (int i = _lists.Count - 1; i >= 0; i--)
            {
                if (!_lists[i].TryGetTarget(out var control) || control.IsDisposed)
                {
                    _lists.RemoveAt(i);
                    continue;
                }

                try
                {
                    object? page = AlarmListAccess.Field(control, XProtectAlarms.AlarmListViewField);
                    if (page == null) continue;
                    if (_pages.TryGetValue(page, out PageParts? parts))
                    {
                        parts.AddMenuItemsIfMissing();
                        parts.Tick();
                        continue;
                    }

                    PageParts? added = PageParts.TryAdd(control, page, this);
                    if (added != null)
                    {
                        _pages.Add(page, added);
                        _decorated.Add(new WeakReference<PageParts>(added));
                    }
                }
                catch (Exception ex)
                {
                    PluginLog.ErrorOnce(nameof(AlarmListDecorator), "page", ex);
                }
            }
        }

        /// <summary>After a switch XProtect builds the new page shortly; decorate it as soon as it is there.</summary>
        internal void CheckSoon()
        {
            Dispatcher dispatcher = _dispatcher ?? Dispatcher.CurrentDispatcher;
            dispatcher.BeginInvoke(new Action(CheckPages), DispatcherPriority.Background);
            dispatcher.BeginInvoke(new Action(CheckPages), DispatcherPriority.ContextIdle);
        }

        /// <summary>One page of one alarm list, with the controls added to it.</summary>
        private sealed class PageParts
        {
            private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

            private readonly object _page;
            private readonly ListView _rows;
            private readonly bool _isEvents;
            private readonly FilterBar _filterBar;
            private SendToMenu? _sendTo;
            private MenuItem? _hideItem;

            private PageParts(object page, ListView rows, bool isEvents, FilterBar filterBar)
            {
                _page = page;
                _rows = rows;
                _isEvents = isEvents;
                _filterBar = filterBar;
            }

            /// <summary>Shared settings changed (here or on another Smart Client): recolour and re-filter.</summary>
            public void SettingsChanged()
            {
                Recolour();
                _filterBar.SettingsChanged();
            }

            public static PageParts? TryAdd(System.Windows.Forms.Control list, object page, AlarmListDecorator owner)
            {
                if (!(AlarmListAccess.Field(page, XProtectAlarms.AlarmListRowsField) is ListView rows)
                    || !(AlarmListAccess.Field(page, XProtectAlarms.HeaderBarField) is DockPanel bar))
                {
                    PluginLog.InfoOnce(nameof(AlarmListDecorator), "parts", "The alarm list's page has no list or bar where expected (" + page.GetType().Name + "); nothing added.");
                    return null;
                }

                bool isEvents = page.GetType().Name == XProtectAlarms.EventViewTypeName;
                FrameworkElement? clearFilter = bar.Children.OfType<FrameworkElement>()
                    .FirstOrDefault(e => AutomationProperties.GetAutomationId(e) == XProtectAlarms.ClearFilterAutomationId);

                // The Alarms / Events switch.
                var toggle = new ToggleButton
                {
                    Template = SwitchTemplate.Value,
                    IsChecked = isEvents,
                    VerticalAlignment = VerticalAlignment.Center,
                    ToolTip = "Show Alarms or Events in This List",
                };
                AutomationProperties.SetName(toggle, "Show Events");

                // The bar sets no text colour of its own (each of XProtect's controls sets it), so the switch's words
                // take the Clear Filter button's text colour, which follows the Smart Client's theme. Without that
                // button, they copy the bar's own caption once it is drawn.
                if (clearFilter is Control clearButton)
                {
                    toggle.SetBinding(Control.ForegroundProperty, new System.Windows.Data.Binding(nameof(Control.Foreground)) { Source = clearButton });
                }
                else
                {
                    toggle.Foreground = Brushes.White;
                    toggle.Loaded += (s, e) =>
                    {
                        if (CaptionBrush(bar) is Brush caption) toggle.Foreground = caption;
                    };
                }
                toggle.Click += (s, e) =>
                {
                    bool events = toggle.IsChecked == true;
                    if (AlarmListAccess.SetEventMode(list, events))
                    {
                        owner.CheckSoon();
                    }
                    else
                    {
                        toggle.IsChecked = !events;
                        Notice.Show("This Smart Client version does not let Alarm Tools switch the alarm list. Use Setup mode to switch it.", true);
                    }
                };

                var filterBar = new FilterBar(list, page, isEvents, rows);
                // Left, right after Clear Filter: State and Priority (alarms only), a menu per supplied column (Panel, Area), Clear.
                var filters = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Tag = "XpAlarmTools" };
                foreach (FrameworkElement control in filterBar.FilterControls) filters.Children.Add(control);
                DockPanel.SetDock(filters, Dock.Left);
                if (filters.Children.Count > 0) bar.Children.Insert(clearFilter != null ? bar.Children.IndexOf(clearFilter) + 1 : FirstRightDocked(bar), filters);

                // Right, just left of XProtect's own buttons there: the Alarms / Events switch and the Hidden menu.
                var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 16, 0), Tag = "XpAlarmTools" };
                right.Children.Add(toggle);
                if (filterBar.HiddenMenuButton is FrameworkElement hidden)
                {
                    hidden.Margin = new Thickness(18, 0, 0, 0);
                    right.Children.Add(hidden);
                }

                DockPanel.SetDock(right, Dock.Right);
                bar.Children.Insert(RightGroupIndex(bar), right);

                bool cleaned = false;
                try { cleaned = MessageColumn.Clean(rows); }
                catch (Exception ex) { PluginLog.ErrorOnce(nameof(AlarmListDecorator), "message", ex); }
                PluginLog.InfoOnce(nameof(AlarmListDecorator), "message" + isEvents, cleaned
                    ? "The " + (isEvents ? "events" : "alarms") + " list's Message column leaves out \"(Access Control Events)\"."
                    : "The " + (isEvents ? "events" : "alarms") + " list has no Message column where expected; its messages are shown as XProtect gives them.");

                var parts = new PageParts(page, rows, isEvents, filterBar);
                parts.AddMenuItemsIfMissing();
                parts.Recolour();
                filterBar.Attach(list);
                PluginLog.InfoOnce(nameof(AlarmListDecorator), isEvents ? "events" : "alarms",
                    "Alarms / Events switch added to an alarm list showing " + (isEvents ? "events" : "alarms") + (clearFilter == null ? " (no Clear Filter found; placed before the right-hand buttons)." : "."));
                return parts;
            }

            /// <summary>The right-click menu may be made after the page; add the items once it exists.</summary>
            public void AddMenuItemsIfMissing()
            {
                if (_sendTo != null || !(AlarmListAccess.Field(_page, XProtectAlarms.ContextMenuField) is ContextMenu menu)) return;

                // One "Send To" item with what the selected rows can be sent to; Hide beside it. Text colours are
                // set in Alarm Tools' settings (Settings › Alarm Manager) only.
                SendToMenu sendTo = _sendTo = new SendToMenu(ReadSelection, dialog => dialog.Owner = Window.GetWindow(_rows), "the alarm list");
                _hideItem = new MenuItem { Header = "Hide Messages Like This" };
                _hideItem.Click += (s, e) => HideLikeThis();
                menu.Items.Insert(0, sendTo.AsSubmenu());
                menu.Items.Insert(1, _hideItem);
                menu.Items.Insert(2, new Separator());
                menu.Opened += (s, e) =>
                {
                    sendTo.Refresh(_rows.SelectedItems.Count > 0);
                    string message = _rows.SelectedItem == null ? string.Empty : RowColorConverter.Read(_rows.SelectedItem, RuleField.Message) ?? string.Empty;
                    _hideItem.Header = message.Trim().Length > 0 ? "Hide \"" + Shorten(AlarmText.Clean(message.Trim())) + "\"" : "Hide Messages Like This";
                    _hideItem.IsEnabled = message.Trim().Length > 0;
                };
                PluginLog.InfoOnce(nameof(AlarmListDecorator), "menu" + _isEvents, "Send To and Hide added to the right-click menu (" + (_isEvents ? "events" : "alarms") + ").");
            }

            /// <summary>Twice a second: the filter bar keeps its rows hidden and gives new queries its conditions; supplied columns are added or refreshed.</summary>
            public void Tick()
            {
                _filterBar.Tick();
                SuppliedColumns.Sync(_rows);
            }

            /// <summary>Text colours from Settings, applied to this page's rows.</summary>
            public void Recolour() => RowColors.Apply(_rows, _isEvents);

            /// <summary>Hides every alarm and event with the clicked row's message, for every Smart Client (Hidden › Show Again brings it back).</summary>
            private void HideLikeThis()
            {
                try
                {
                    string message = _rows.SelectedItem == null ? string.Empty : RowColorConverter.Read(_rows.SelectedItem, RuleField.Message) ?? string.Empty;
                    if (message.Trim().Length == 0) return;
                    ToolSettings.Hide(message);
                    PluginLog.Info(nameof(AlarmListDecorator), "Message hidden from the alarm lists.");
                }
                catch (Exception ex)
                {
                    PluginLog.Error(nameof(AlarmListDecorator), ex);
                    Notice.Show(ex.Message, true);
                }
            }

            private static string Shorten(string text) => text.Length <= 48 ? text : text.Substring(0, 47) + "…";

            /// <summary>What Send To works on: the selected rows, or null when they cannot be read.</summary>
            private SendSelection? ReadSelection() =>
                ReadSelected(out List<Alarm> alarms, out List<BaseEvent> events, out List<AlarmRef?> refs) ? new SendSelection(alarms, events, _isEvents, refs) : null;

            /// <summary>
            /// The full alarms or events selected in this list, with each alarm's id and server as the row knows them;
            /// false (and the operator told) when they cannot be read.
            /// </summary>
            private bool ReadSelected(out List<Alarm> alarms, out List<BaseEvent> events, out List<AlarmRef?> refs)
            {
                alarms = new List<Alarm>();
                events = new List<BaseEvent>();
                refs = new List<AlarmRef?>();
                IList selected = _rows.SelectedItems;
                if (selected.Count > MaxRows)
                {
                    Notice.Show("Select at most " + MaxRows + " rows at once.", false);
                    return false;
                }

                object? cache = AlarmListAccess.Field(_page, XProtectAlarms.AlarmListCacheField);
                foreach (object row in selected)
                {
                    object? full = FromCache(cache, row) ?? FromServer(row);
                    if (full is Alarm alarm)
                    {
                        alarms.Add(alarm);
                        refs.Add(RowRef(row));
                    }
                    else if (full is BaseEvent baseEvent)
                    {
                        events.Add(baseEvent);
                    }
                }

                if (selected.Count > 0 && alarms.Count + events.Count == 0)
                {
                    PluginLog.InfoOnce(nameof(AlarmListDecorator), "rows", "Could not read the selected rows (" + selected[0]?.GetType().Name + ").");
                    Notice.Show("Could not read the selected rows. Use the alarm window to work with one alarm at a time.", true);
                    return false;
                }

                return true;
            }

            private object? FromCache(object? cache, object row)
            {
                if (cache == null) return null;
                try
                {
                    MethodInfo? get = cache.GetType().GetMethod(_isEvents ? "GetEvent" : "GetAlarm", AnyInstance, null, new[] { row.GetType() }, null);
                    return get?.Invoke(cache, new[] { row });
                }
                catch (Exception ex)
                {
                    PluginLog.ErrorOnce(nameof(AlarmListDecorator), "cache", ex);
                    return null;
                }
            }

            private static AlarmRef? RowRef(object row)
            {
                try
                {
                    if (!(row.GetType().GetProperty(XProtectAlarms.RowIdProperty)?.GetValue(row) is Guid id) || id == Guid.Empty) return null;
                    return new AlarmRef(id, row.GetType().GetProperty(XProtectAlarms.RowServerProperty)?.GetValue(row) as ServerId);
                }
                catch (Exception ex)
                {
                    PluginLog.ErrorOnce(nameof(AlarmListDecorator), "rowref", ex);
                    return null;
                }
            }

            private object? FromServer(object row)
            {
                try
                {
                    if (!(row.GetType().GetProperty(XProtectAlarms.RowIdProperty)?.GetValue(row) is Guid id) || id == Guid.Empty) return null;
                    ServerId server = row.GetType().GetProperty(XProtectAlarms.RowServerProperty)?.GetValue(row) as ServerId
                        ?? EnvironmentManager.Instance.MasterSite.ServerId;
                    IAlarmClient client = new AlarmClientManager().GetAlarmClient(server);
                    return _isEvents ? (object)client.GetEvent(id) : client.Get(id);
                }
                catch (Exception ex)
                {
                    PluginLog.ErrorOnce(nameof(AlarmListDecorator), "server", ex);
                    return null;
                }
            }

            /// <summary>The colour of the first piece of text XProtect shows in the bar (its "Alarms" caption).</summary>
            private static Brush? CaptionBrush(DockPanel bar)
            {
                var stack = new Stack<DependencyObject>();
                stack.Push(bar);
                while (stack.Count > 0)
                {
                    DependencyObject node = stack.Pop();
                    if (node is FrameworkElement element && Equals(element.Tag, "XpAlarmTools")) continue;
                    if (node is TextBlock text && !string.IsNullOrWhiteSpace(text.Text) && text.IsVisible) return text.Foreground;
                    int count = node is Visual ? VisualTreeHelper.GetChildrenCount(node) : 0;
                    for (int i = count - 1; i >= 0; i--) stack.Push(VisualTreeHelper.GetChild(node, i));
                }

                return null;
            }

            /// <summary>
            /// Where a right-docked group sits just left of XProtect's right-docked buttons: a DockPanel lays out
            /// right-docked children from the right edge inwards, in order, so after the last of them, but never as
            /// the last child when that one fills the rest of the bar.
            /// </summary>
            private static int RightGroupIndex(DockPanel bar)
            {
                int index = 0;
                for (int i = 0; i < bar.Children.Count; i++)
                {
                    if (DockPanel.GetDock(bar.Children[i]) == Dock.Right) index = i + 1;
                }

                if (index == 0) index = bar.Children.Count;
                if (bar.LastChildFill && index >= bar.Children.Count && bar.Children.Count > 0) index = bar.Children.Count - 1;
                return index;
            }

            private static int FirstRightDocked(DockPanel bar)
            {
                for (int i = 0; i < bar.Children.Count; i++)
                {
                    if (DockPanel.GetDock(bar.Children[i]) == Dock.Right) return i;
                }

                return bar.Children.Count;
            }
        }

        /// <summary>"Alarms (switch) Events": the knob sits left for alarms and right for events.</summary>
        private static readonly Lazy<ControlTemplate> SwitchTemplate = new Lazy<ControlTemplate>(() => (ControlTemplate)XamlReader.Parse(
            "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ToggleButton'>" +
            "  <StackPanel Orientation='Horizontal' Background='Transparent' Cursor='Hand'>" +
            "    <TextBlock Text='Alarms' VerticalAlignment='Center' Foreground='{TemplateBinding Foreground}' Margin='0,0,7,0'/>" +
            "    <Border x:Name='Track' Width='30' Height='16' CornerRadius='8' BorderThickness='1' BorderBrush='#FF8A9094' Background='Transparent' VerticalAlignment='Center'>" +
            "      <Ellipse x:Name='Knob' Width='12' Height='12' Margin='1,0' Fill='#FF3C9FE6' HorizontalAlignment='Left' VerticalAlignment='Center'/>" +
            "    </Border>" +
            "    <TextBlock Text='Events' VerticalAlignment='Center' Foreground='{TemplateBinding Foreground}' Margin='7,0,0,0'/>" +
            "  </StackPanel>" +
            "  <ControlTemplate.Triggers>" +
            "    <Trigger Property='IsChecked' Value='True'><Setter TargetName='Knob' Property='HorizontalAlignment' Value='Right'/></Trigger>" +
            "    <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Track' Property='BorderBrush' Value='#FFC8CDD0'/></Trigger>" +
            "    <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='Track' Property='BorderBrush' Value='#FF90CDFB'/></Trigger>" +
            "  </ControlTemplate.Triggers>" +
            "</ControlTemplate>"));
    }
}
