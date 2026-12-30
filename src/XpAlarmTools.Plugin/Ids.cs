using System;

namespace XpAlarmTools.Plugin
{
    /// <summary>This plugin's own ids. They must never change once released: XProtect stores settings under them.</summary>
    internal static class Ids
    {
        public static readonly Guid Plugin = new Guid("d1ea5a8f-4bad-4313-8791-84a025d78ec4");
        public static readonly Guid SettingsPage = new Guid("7895ceec-c156-4c74-b6f5-2345598c12df");

        /// <summary>The background plugin that keeps Alarm Tools in the Event Server (<see cref="EventServerPart"/>).</summary>
        public static readonly Guid EventServerPart = new Guid("bc2ba708-6636-45ca-a49b-69ae5077e682");

        /// <summary>Rule actions (Management Client › Rules). Rules store these ids.</summary>
        public static readonly Guid ExportListAction = new Guid("5b0f1e7c-2a44-4d3e-9a51-0c8e6f2d7b31");
        public static readonly Guid EvidenceLockAction = new Guid("9e3c6a12-77d0-4b8f-a1e4-5f2b8c90d6a7");
        public static readonly Guid NewestIncidentAction = new Guid("8e292558-3059-4126-9eb0-2044e401b0b5");
        public static readonly Guid NewIncidentAction =new Guid("c4a8d2f5-1b6e-4e09-8f37-2d9a0b6c51e8");

        /// <summary>
        /// Event Server to Smart Clients: clips a rule put on the export lists (text, <see cref="Core.ClipMessage"/>).
        /// Never name a message "…Command": XProtect drops those unless its message security is set to low.
        /// </summary>
        public const string ExportListMessage = "XpAlarmTools.ExportList";

        /// <summary>Camera lists other plugins send for their event sources, and Alarm Tools' request for them (<see cref="Core.SourceCameras"/>).</summary>
        public const string SourceCamerasMessage = "AlarmTools.SourceCameras";
        public const string SourceCamerasRequest = "AlarmTools.SourceCamerasRequest";

        /// <summary>Extra alarm-list columns other plugins send, and Alarm Tools' request for them (<see cref="Core.SourceColumns"/>).</summary>
        public const string SourceColumnsMessage = "AlarmTools.SourceColumns";
        public const string SourceColumnsRequest = "AlarmTools.SourceColumnsRequest";
    }

    /// <summary>
    /// Names inside XProtect's own Alarm Manager plugin (VideoOS.EventServer.AlarmPlugin), read from the 2026 R1
    /// Smart Client. They are XProtect's, not ours, so a future XProtect could change them; every use copes with
    /// a name that is no longer there by adding nothing.
    /// </summary>
    internal static class XProtectAlarms
    {
        /// <summary>
        /// Posted by the list (followed by a per-window id) when its selection changes; the Alarm Manager's preview
        /// listens to it. Data: the selected events (a List of BaseEvent).
        /// </summary>
        public const string EventSelectionPrefix = "EventList.ObjectSelected.Information";

        /// <summary>
        /// What the list posts (followed by the same per-window id) to send the Alarm Manager's Smart Map to a
        /// selected alarm's source. Data: SmartMapNavigateToDeviceData { Source }. XProtect sends it for alarms only.
        /// </summary>
        public const string SmartMapSelectionPrefix = "AlarmList.ObjectSelected.SmartMap";

        /// <summary>The alarm list (a Windows Forms control). Its settings object holds "EventMode".</summary>
        public const string AlarmListControlType = "VideoOS.EventServer.AlarmPlugin.SmartClient.Client.AlarmView.AlarmViewItemUserControl";
        public const string AlarmListManagerField = "_viewItemManager";
        public const string EventModeProperty = "EventMode";

        /// <summary>The list control's current page: an AlarmView, or an EventView while it shows events (a WPF UserControl).</summary>
        public const string AlarmListViewField = "_view";
        public const string EventViewTypeName = "EventView";

        /// <summary>The bar above the list (a DockPanel), and the AutomationId of its Clear Filter button.</summary>
        public const string HeaderBarField = "ExpanderHeaderPanel";
        public const string ClearFilterAutomationId = "clearFilterButton";

        /// <summary>The list's right-click menu (created once per page) and its rows (ObservableAlarm / ObservableEvent).</summary>
        public const string ContextMenuField = "_alarmListContextMenu";
        public const string AlarmListRowsField = "_alarmListView";

        /// <summary>The page's cache, with GetAlarm(row) / GetEvent(row) giving the full alarm or event.</summary>
        public const string AlarmListCacheField = "_cacheController";

        /// <summary>The page's filter manager: XProtect's own filter for the list (one value per field).</summary>
        public const string FilterManagerField = "_filterManager";
        public const string RowIdProperty = "ID";
        public const string RowServerProperty = "ServerId";

        /// <summary>The alarm window (opened by double-clicking an alarm) and its parts.</summary>
        public const string AlarmWindowType = "VideoOS.EventServer.AlarmPlugin.SmartClient.Client.AlarmView.AlarmDataEditorForm";
        public const string AlarmWindowEditorField = "_alarmEditor";
        public const string AlarmWindowIdField = "_guid";
        public const string AlarmWindowAlarmField = "_fullAlarm";
        public const string AlarmWindowPrintButtonField = "_buttonPrint";

        /// <summary>The editor's list row for its alarm (an ObservableAlarm, with ServerId).</summary>
        public const string AlarmWindowRowField = "_alarm";

        /// <summary>
        /// How the alarm window adds a comment: ApplyChanges(new ObservableAlarmActivity(text, updateId),
        /// [("Comment", text)]) puts it in the window's activity list and sends it through XProtect's own update.
        /// Only once the window has loaded (_isInitialisation false, _history set).
        /// </summary>
        public const string AlarmWindowApplyMethod = "ApplyChanges";
        public const string AlarmWindowActivityType = "VideoOS.EventServer.AlarmPlugin.SmartClient.Client.AlarmView.ObservableAlarmActivity";
        public const string AlarmWindowHistoryField = "_history";
        public const string AlarmWindowLoadingField = "_isInitialisation";

        /// <summary>
        /// Settings › Alarm Manager: XProtect's page (id, its control, the plugin offering it) and how the Smart
        /// Client's Settings window holds plugin pages (its view model's Components; PlatformSettingsPanel with
        /// _plugin, asked to save, and _userControl, the control it made).
        /// </summary>
        public static readonly Guid AlarmSettingsPageId = new Guid("4EAC5101-21F2-471D-B019-C02C0C6A9D59");
        public const string SettingsPageControlType = "VideoOS.EventServer.AlarmPlugin.SmartClient.Client.AlarmSettings.AlarmSettingsPanelUserControl";
        public const string AlarmPluginDefinitionType = "VideoOS.EventServer.AlarmPlugin.SmartClient.AlarmPluginDefinition";
        public const string SettingsViewModelType = "VideoOS.RemoteClient.Application.UI.Settings.SettingsDialogViewModel";
        public const string SettingsComponentsProperty = "Components";
        public const string SettingsHostType = "VideoOS.RemoteClient.Application.UI.Settings.PlatformSettingsPanel";
        public const string SettingsHostPluginField = "_plugin";
        public const string SettingsHostControlField = "_userControl";
    }
}
