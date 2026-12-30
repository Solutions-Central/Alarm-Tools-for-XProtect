using System;
using System.Collections.Generic;
using VideoOS.Platform;
using VideoOS.Platform.Background;

namespace XpAlarmTools.Plugin
{
    /// <summary>
    /// Alarm Tools' part in the Event Server: the shared settings poll and the rule actions.
    ///
    /// It has to be a background plugin. After starting the plugins, the Event Server keeps only those with a
    /// background plugin for the Event Server in its plugin list (MapPlugInManager.InitializePlugins unloads the
    /// rest, without logging anything), and its rule system takes each plugin's rule actions from that list. Up to
    /// 1.2.2 the rule actions were started from the plugin's Init instead: they ran, but the Event Server never
    /// offered them in Rules. Checked on a 2026 R1 Event Server.
    /// </summary>
    internal sealed class EventServerPart : BackgroundPlugin
    {
        public override Guid Id => Ids.EventServerPart;

        public override string Name => "Alarm Tools Rule Actions";

        public override List<EnvironmentType> TargetEnvironments => new List<EnvironmentType> { EnvironmentType.Service };

        public override void Init()
        {
            // Nothing is read, written or connected while the Event Server starts (see ToolSettings.StartInEventServer).
            Run("settings", ToolSettings.StartInEventServer);
            Run("rule actions", RuleActions.Instance.Start);
            Run("source cameras", SourceCamerasRelay.Instance.ListenInEventServer);
            PluginLog.Info("Plugin", "Alarm Tools " + AlarmToolsDefinition.Version + " started in the Event Server. Its rule actions read the shared settings when a rule first uses them.");
        }

        public override void Close()
        {
            Run("rule actions", RuleActions.Instance.Stop);
            Run("settings", ToolSettings.Stop);
        }

        private static void Run(string what, Action action)
        {
            try { action(); }
            catch (Exception ex) { PluginLog.Error("Plugin." + what, ex); }
        }
    }
}
