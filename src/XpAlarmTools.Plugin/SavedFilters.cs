using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text;
using System.Xml;
using VideoOS.Platform.Proxy.Alarm;
using Condition = VideoOS.Platform.Proxy.Alarm.Condition;
using XpAlarmTools.Core;

namespace XpAlarmTools.Plugin
{
    /// <summary>
    /// Takes out of XProtect's saved alarm / event list filters what earlier Alarm Tools builds left there (see
    /// <see cref="LeftoverConditions"/>): from both filters the list's view item keeps (FilterConfiguration and
    /// EventFilterConfiguration, which each page is built from), and from the page on screen, which was built from
    /// one of them before this ran. Each filter is read and written exactly as XProtect does (DataContractSerializer
    /// of its CustomAlarmFilter). Nothing else in them changes.
    ///
    /// NOT A SUPPORTED XPROTECT API: see <see cref="AlarmListAccess"/>. UI thread only.
    /// </summary>
    internal static class SavedFilters
    {
        private static readonly string[] SavedProperties = { "FilterConfiguration", "EventFilterConfiguration" };

        public static void Repair(System.Windows.Forms.Control list, object filterManager, bool isEvents, IReadOnlyCollection<string> hidden)
        {
            try
            {
                MethodInfo? getFilter = filterManager.GetType().GetMethod("GetFilter", Type.EmptyTypes);
                Type? filterType = getFilter?.ReturnType;
                object? viewItem = AlarmListAccess.Field(list, XProtectAlarms.AlarmListManagerField);
                if (getFilter == null || filterType == null || viewItem == null) return;

                int removed = 0;
                foreach (string name in SavedProperties)
                {
                    PropertyInfo? property = viewItem.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public);
                    if (property == null || !property.CanWrite || !(property.GetValue(viewItem) is string xml) || xml.Length == 0) continue;
                    object? saved = Read(filterType, xml);
                    int taken = Clean(saved, hidden);
                    string? cleaned = taken > 0 && saved != null ? Write(filterType, saved) : null;
                    if (cleaned == null) continue;
                    property.SetValue(viewItem, cleaned);
                    removed += taken;
                }

                // The page on screen: a copy of its filter, cleaned, applied the way XProtect applies a chosen filter.
                object? current = getFilter.Invoke(filterManager, null);
                string? currentXml = current == null ? null : Write(filterType, current);
                object? copy = currentXml == null ? null : Read(filterType, currentXml);
                int onScreen = Clean(copy, hidden);
                if (onScreen > 0)
                {
                    MethodInfo? apply = filterManager.GetType().GetMethod("SetFilter", new[] { typeof(string), filterType });
                    if (apply != null)
                    {
                        apply.Invoke(filterManager, new object?[] { null, copy });
                        removed += onScreen;
                    }
                }

                if (removed > 0)
                {
                    PluginLog.Info(nameof(SavedFilters), "Took " + removed + " condition(s) an earlier Alarm Tools build left out of the saved alarm / event list filters"
                        + (onScreen > 0 ? " (also from the " + (isEvents ? "events" : "alarms") + " page on screen)." : "."));
                }
            }
            catch (Exception ex)
            {
                PluginLog.ErrorOnce(nameof(SavedFilters), "repair", ex);
            }
        }

        /// <summary>Removes the leftovers from a CustomAlarmFilter's AlarmFilter; returns how many were taken out.</summary>
        private static int Clean(object? customFilter, IReadOnlyCollection<string> hidden)
        {
            if (!(customFilter?.GetType().GetProperty("Filter")?.GetValue(customFilter) is AlarmFilter filter) || filter.Conditions == null) return 0;
            Condition[] conditions = filter.Conditions;
            var terms = conditions.Select(c => new FilterTerm(c.Target.ToString(), c.Operator.ToString(), c.Value ?? string.Empty)).ToList();
            var leftovers = new HashSet<int>(LeftoverConditions.Find(terms, hidden));
            if (leftovers.Count == 0) return 0;
            filter.Conditions = conditions.Where((c, i) => !leftovers.Contains(i)).ToArray();
            return leftovers.Count;
        }

        private static object? Read(Type type, string xml)
        {
            try
            {
                using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml)))
                {
                    return new DataContractSerializer(type).ReadObject(stream);
                }
            }
            catch (Exception ex)
            {
                PluginLog.ErrorOnce(nameof(SavedFilters), "read", ex);
                return null;
            }
        }

        private static string? Write(Type type, object value)
        {
            try
            {
                var document = new XmlDocument();
                using (XmlWriter writer = document.CreateNavigator().AppendChild())
                {
                    new DataContractSerializer(type).WriteObject(writer, value);
                }

                return document.OuterXml;
            }
            catch (Exception ex)
            {
                PluginLog.ErrorOnce(nameof(SavedFilters), "write", ex);
                return null;
            }
        }
    }
}
