using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using VideoOS.Platform.Data;

namespace XpAlarmTools.Plugin
{
    /// <summary>The alarms or events a "Send To" item works on, read when it is clicked.</summary>
    internal sealed class SendSelection
    {
        /// <param name="alarmRefs">For each alarm, its id and server as the list or window knows them (for notes); may be null.</param>
        public SendSelection(IReadOnlyList<Alarm> alarms, IReadOnlyList<BaseEvent> events, bool isEvents, IReadOnlyList<AlarmRef?>? alarmRefs = null)
        {
            Alarms = alarms;
            Events = events;
            IsEvents = isEvents;
            AlarmRefs = alarmRefs;
        }

        public IReadOnlyList<Alarm> Alarms { get; }

        public IReadOnlyList<BaseEvent> Events { get; }

        public bool IsEvents { get; }

        public IReadOnlyList<AlarmRef?>? AlarmRefs { get; }

        public List<SelectedRow> Rows() => IsEvents
            ? Events.Select(SelectedRow.From).OfType<SelectedRow>().ToList()
            : Alarms.Select((alarm, i) => SelectedRow.From(alarm, AlarmRefs != null && i < AlarmRefs.Count ? AlarmRefs[i] : null)).OfType<SelectedRow>().ToList();
    }

    /// <summary>
    /// Export List / Evidence Lock… / New Incident… / Existing Incident…, the same in the alarm lists and the alarm
    /// window: as a "Send To" submenu of a right-click menu, or as the drop-down of the alarm window's Send To
    /// button. The two incident items show only when Incident Manager is installed and this role may write
    /// incidents. Locks and incidents made from alarms are noted in each alarm's activity list (<see cref="AlarmNotes"/>).
    /// Use one instance per menu. UI thread only.
    /// </summary>
    internal sealed class SendToMenu
    {
        private readonly Func<SendSelection?> _read;
        private readonly Action<Window> _own;
        private readonly string _where;
        private readonly Style? _itemStyle;
        private readonly List<MenuItem> _choices;
        private readonly MenuItem _newIncident;
        private readonly MenuItem _existingIncident;
        private MenuItem? _submenu;

        /// <param name="read">The alarms or events to send; null when they could not be read (the operator was told).</param>
        /// <param name="own">Makes a dialog belong to the window the menu was opened in.</param>
        /// <param name="where">For the log: "the alarm list", "the alarm window".</param>
        /// <param name="itemStyle">The Smart Client's menu item style when it has to be set by hand.</param>
        public SendToMenu(Func<SendSelection?> read, Action<Window> own, string where, Style? itemStyle = null)
        {
            _read = read;
            _own = own;
            _where = where;
            _itemStyle = itemStyle;

            _newIncident = NewItem("New Incident…", () => OpenIncidentDialog(create: true));
            _existingIncident = NewItem("Existing Incident…", () => OpenIncidentDialog(create: false));
            _newIncident.Visibility = Visibility.Collapsed;
            _existingIncident.Visibility = Visibility.Collapsed;
            _choices = new List<MenuItem> { NewItem("Export List", Export), NewItem("Evidence Lock…", CreateEvidenceLock), _newIncident, _existingIncident };

            // Ask Incident Manager about this role now, so the first menu opens without waiting for it.
            if (IncidentManagerAccess.IsInstalled) System.Threading.Tasks.Task.Run(() => IncidentManagerAccess.MayWrite());
        }

        /// <summary>"Send To" ▸ the choices, to put in a right-click menu.</summary>
        public MenuItem AsSubmenu()
        {
            if (_submenu != null) return _submenu;
            _submenu = new MenuItem { Header = "Send To" };
            if (_itemStyle != null) _submenu.Style = _itemStyle;
            foreach (MenuItem choice in _choices) _submenu.Items.Add(choice);
            return _submenu;
        }

        /// <summary>The choices as a menu of their own, for a Send To button to drop down.</summary>
        public ContextMenu AsDropDown(Style? menuStyle)
        {
            var menu = new ContextMenu();
            if (menuStyle != null) menu.Style = menuStyle;
            foreach (MenuItem choice in _choices) menu.Items.Add(choice);
            return menu;
        }

        /// <summary>Call as the menu opens.</summary>
        public void Refresh(bool anythingSelected)
        {
            if (_submenu != null) _submenu.IsEnabled = anythingSelected;
            else foreach (MenuItem choice in _choices) choice.IsEnabled = anythingSelected;
            bool incidents = IncidentManagerAccess.IsInstalled && IncidentManagerAccess.MayWrite();
            _newIncident.Visibility = incidents ? Visibility.Visible : Visibility.Collapsed;
            _existingIncident.Visibility = incidents ? Visibility.Visible : Visibility.Collapsed;
        }

        private MenuItem NewItem(string header, Action click)
        {
            var item = new MenuItem { Header = header };
            if (_itemStyle != null) item.Style = _itemStyle;
            item.Click += (s, e) => click();
            return item;
        }

        private void Export()
        {
            try
            {
                SendSelection? selection = _read();
                if (selection == null) return;
                string from = "Send To › Export List in " + _where;
                if (selection.IsEvents) ExportSender.AddEvents(selection.Events, from);
                else ExportSender.AddAlarms(selection.Alarms, from);
            }
            catch (Exception ex)
            {
                PluginLog.Error(nameof(SendToMenu), ex);
                Notice.Show("Could not add to the export list: " + ex.Message, true);
            }
        }

        private void CreateEvidenceLock()
        {
            try
            {
                SendSelection? selection = _read();
                List<SelectedRow> rows = selection?.Rows() ?? new List<SelectedRow>();
                if (selection == null || rows.Count == 0) return;
                var dialog = new EvidenceLockDialog(rows, selection.IsEvents);
                _own(dialog);
                dialog.ShowDialog();
            }
            catch (Exception ex)
            {
                PluginLog.Error(nameof(SendToMenu), ex);
                Notice.Show("Could not open Create Evidence Lock: " + ex.Message, true);
            }
        }

        private void OpenIncidentDialog(bool create)
        {
            try
            {
                SendSelection? selection = _read();
                List<SelectedRow> rows = selection?.Rows() ?? new List<SelectedRow>();
                if (selection == null || rows.Count == 0) return;
                Window dialog = create ? new CreateIncidentDialog(rows, selection.IsEvents) : (Window)new AddToIncidentDialog(rows, selection.IsEvents);
                _own(dialog);
                dialog.ShowDialog();
            }
            catch (Exception ex)
            {
                PluginLog.Error(nameof(SendToMenu), ex);
                Notice.Show("Could not open " + (create ? "Create Incident" : "Add to Incident") + ": " + ex.Message, true);
            }
        }
    }
}
