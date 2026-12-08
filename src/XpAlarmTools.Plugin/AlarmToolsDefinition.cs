using System;
using System.Collections.ObjectModel;
using System.Drawing;
using VideoOS.Platform;
using VideoOS.Platform.Client;
using XpAlarmTools.Core;

namespace XpAlarmTools.Plugin
{
    /// <summary>
    /// Alarm Tools for XProtect: additions to XProtect's Alarm Manager.
    ///   - Smart Client: the alarm lists (Alarms / Events switch, filter bar, right-click Send To and Hide, text
    ///     colours), the alarm window's Send To button and right-click Send To, notes in alarms' activity lists,
    ///     related cameras in the preview, its settings (on Settings › Alarm Manager, else a page of their own), and
    ///     clips XProtect rules send to the export list.
    ///   - Management Client: the rule actions, so they can be chosen in Rules.
    ///   - Event Server: runs the rule actions (<see cref="RuleActions"/>).
    /// Each part starts on its own, so one that fails (logged) does not stop the others.
    /// </summary>
    public sealed class AlarmToolsDefinition : PluginDefinition
    {
        private readonly Collection<SettingsPanelPlugin> _settings = new Collection<SettingsPanelPlugin>();
        private Image? _icon;

        /// <summary>The rule actions: listed in the Management Client, run in the Event Server.</summary>
        public override VideoOS.Platform.RuleAction.ActionManager? ActionManager =>
            Environment() == EnvironmentType.Service || Environment() == EnvironmentType.Administration ? RuleActions.Instance : null;

        public override Guid Id => Ids.Plugin;

        public override string Name => "Alarm Tools";

        public override string Manufacturer => "Solutions Central";

        public override string VersionString => typeof(AlarmToolsDefinition).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

        public override Image Icon => _icon ??= ToolIcons.ToImage(ToolIcons.Shield);

        /// <summary>
        /// Alarm Tools' own Settings page, only when its settings cannot be shown on Settings › Alarm Manager
        /// (<see cref="AlarmManagerSettings"/>). The Smart Client asks each time Settings opens.
        /// </summary>
        public override Collection<SettingsPanelPlugin> SettingsPanelPlugins =>
            AlarmManagerSettings.OnAlarmManagerPage ? new Collection<SettingsPanelPlugin>() : _settings;

        public override void Init()
        {
            EnvironmentType where = Environment();
            if (where == EnvironmentType.Service)
            {
                Run("settings", ToolSettings.Start);
                Run("rule actions", RuleActions.Instance.Start);
                PluginLog.Info("Plugin", "Alarm Tools " + VersionString + " started in the Event Server. Rule video " + ToolSettings.Load().Describe()
                    + ", rule evidence locks kept " + RuleText.Keep(ToolSettings.Options.RuleLockKeep).Label
                    + ", one incident per source for " + GroupChoice.ByMinutes(ToolSettings.Options.RuleGroupMinutes).Label + ".");
                return;
            }

            if (where == EnvironmentType.Administration)
            {
                PluginLog.Info("Plugin", "Alarm Tools " + VersionString + " started in the Management Client: its rule actions are offered in Rules.");
                return;
            }

            if (where != EnvironmentType.SmartClient) return;
            Run("settings", ToolSettings.Start);
            PluginLog.Info("Plugin", "Alarm Tools " + VersionString + " started. Export window " + ToolSettings.Load().Describe() + ", "
                + ToolSettings.Options.Rules.Count + " colour rule(s), " + ToolSettings.Options.Hidden.Count + " hidden message(s).");
            _settings.Add(new SettingsPanel());
            Run("settings page", AlarmManagerSettings.Start);
            Run("alarm lists", AlarmListDecorator.Instance.Start);
            Run("alarm window", AlarmWindowParts.Instance.Start);
            Run("preview cameras", PreviewCameras.Instance.Start);
            Run("rule export list", ExportRelay.Instance.Start);
            Run("source cameras", SourceCamerasRelay.Instance.Start);
        }

        public override void Close()
        {
            EnvironmentType where = Environment();
            if (where == EnvironmentType.Service)
            {
                Run("rule actions", RuleActions.Instance.Stop);
                Run("settings", ToolSettings.Stop);
                return;
            }

            if (where != EnvironmentType.SmartClient) return;
            Run("source cameras", SourceCamerasRelay.Instance.Stop);
            Run("rule export list", ExportRelay.Instance.Stop);
            Run("preview cameras", PreviewCameras.Instance.Stop);
            Run("alarm window", AlarmWindowParts.Instance.Stop);
            Run("alarm lists", AlarmListDecorator.Instance.Stop);
            Run("settings page", AlarmManagerSettings.Stop);
            Run("settings", ToolSettings.Stop);
            _settings.Clear();
        }

        private static EnvironmentType Environment()
        {
            try { return EnvironmentManager.Instance.EnvironmentType; }
            catch { return EnvironmentType.SmartClient; }
        }

        private static void Run(string part, Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                PluginLog.Error("Plugin." + part, ex);
            }
        }
    }
}
