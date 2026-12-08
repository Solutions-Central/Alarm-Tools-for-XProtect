using System;
using System.Collections.Generic;
using System.Reflection;
using System.Windows;
using System.Windows.Forms.Integration;
using System.Windows.Media;

namespace XpAlarmTools.Plugin
{
    /// <summary>
    /// Finds XProtect's alarm lists on screen and reads or changes their parts.
    ///
    /// NOT A SUPPORTED XPROTECT API. XProtect offers no way for a plugin to reach the alarm list, so this finds it
    /// among the Smart Client's windows and reads its fields by name (names in <see cref="XProtectAlarms"/>,
    /// checked against the 2026 R1 Smart Client). When a later Smart Client renames them, the lookups return null,
    /// the plugin adds nothing, and the alarm list works as XProtect made it. UI thread only.
    /// </summary>
    internal static class AlarmListAccess
    {
        private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        /// <summary>Every alarm list control in the Smart Client's windows; with visibleOnly, only those on screen now.</summary>
        public static List<System.Windows.Forms.Control> FindListControls(bool visibleOnly)
        {
            var found = new List<System.Windows.Forms.Control>();
            if (Application.Current != null)
            {
                foreach (Window window in Application.Current.Windows)
                {
                    foreach (WindowsFormsHost host in Hosts(window))
                    {
                        if (visibleOnly && !host.IsVisible) continue;
                        if (host.Child != null) Search(host.Child, found);
                    }
                }
            }

            foreach (System.Windows.Forms.Form form in System.Windows.Forms.Application.OpenForms)
            {
                if (visibleOnly && !form.Visible) continue;
                Search(form, found);
            }

            return found;
        }

        /// <summary>
        /// Switches one alarm list between alarms and events, through the list's own "EventMode" setting (the one
        /// Setup mode changes). The list then replaces its page with the other kind. False when it could not be set.
        /// </summary>
        public static bool SetEventMode(System.Windows.Forms.Control listControl, bool events)
        {
            try
            {
                object? manager = FindField(listControl.GetType(), XProtectAlarms.AlarmListManagerField)?.GetValue(listControl);
                PropertyInfo? property = manager?.GetType().GetProperty(XProtectAlarms.EventModeProperty, AnyInstance);
                if (manager == null || property == null || property.PropertyType != typeof(bool) || !property.CanWrite)
                {
                    PluginLog.InfoOnce(nameof(AlarmListAccess), "mode", "The alarm list has no EventMode setting where expected.");
                    return false;
                }

                if ((bool)property.GetValue(manager) != events) property.SetValue(manager, events);
                PluginLog.Info(nameof(AlarmListAccess), "Alarm list switched to " + (events ? "events" : "alarms") + ".");
                return true;
            }
            catch (Exception ex)
            {
                PluginLog.Error(nameof(AlarmListAccess), ex);
                return false;
            }
        }

        public static object? Field(object? owner, string name) => owner == null ? null : FindField(owner.GetType(), name)?.GetValue(owner);

        public static FieldInfo? FindField(Type? type, string name)
        {
            for (; type != null; type = type.BaseType)
            {
                FieldInfo? field = type.GetField(name, AnyInstance | BindingFlags.DeclaredOnly);
                if (field != null) return field;
            }

            return null;
        }

        private static IEnumerable<WindowsFormsHost> Hosts(DependencyObject root)
        {
            var stack = new Stack<DependencyObject>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                DependencyObject node = stack.Pop();
                if (node is WindowsFormsHost host)
                {
                    yield return host;
                    continue;
                }

                int count = node is Visual || node is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetChildrenCount(node) : 0;
                for (int i = 0; i < count; i++) stack.Push(VisualTreeHelper.GetChild(node, i));
            }
        }

        private static void Search(System.Windows.Forms.Control control, List<System.Windows.Forms.Control> found)
        {
            if (control.GetType().FullName == XProtectAlarms.AlarmListControlType)
            {
                if (!found.Contains(control)) found.Add(control);
                return;
            }

            foreach (System.Windows.Forms.Control child in control.Controls) Search(child, found);
        }
    }
}
