using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Media;
using XpAlarmTools.Core;

namespace XpAlarmTools.Plugin
{
    /// <summary>
    /// Colours the rows of an alarm list by the operator's rules, without touching any other row.
    ///
    /// XProtect sets its row text colour through a theme resource, so overriding the colour for every row (and
    /// handing unmatched rows back a guess) dims them. Instead the list keeps XProtect's own row style, and a copy
    /// based on it adds one trigger per colour that fires only when a row matches a rule and is not selected.
    /// With no rules the list gets XProtect's style back untouched. The triggers watch the fields rules look at
    /// (message, source, name, priority, state, owner), so a row recolours as soon as, say, its state changes.
    /// </summary>
    internal static class RowColors
    {
        /// <summary>XProtect's own row style per list, so re-colouring never stacks copies on copies.</summary>
        private static readonly ConditionalWeakTable<ListView, Holder> Originals = new ConditionalWeakTable<ListView, Holder>();

        private static readonly ConcurrentDictionary<string, SolidColorBrush> Brushes = new ConcurrentDictionary<string, SolidColorBrush>();

        public static void Apply(ListView rows, bool isEvents)
        {
            try
            {
                Holder original = Originals.GetValue(rows, r => new Holder(r.ItemContainerStyle));
                IReadOnlyList<ColorRule> rules = ToolSettings.Options.Rules;
                if (rules.Count == 0)
                {
                    if (!ReferenceEquals(rows.ItemContainerStyle, original.Style)) rows.ItemContainerStyle = original.Style;
                    return;
                }

                var style = new Style(typeof(ListViewItem), original.Style);
                var converter = new RowColorConverter(isEvents);
                foreach (RuleColor color in RuleColor.All)
                {
                    var matches = new MultiBinding { Converter = converter };
                    matches.Bindings.Add(new Binding("."));
                    foreach (string path in RowColorConverter.Watched(isEvents)) matches.Bindings.Add(new Binding(path));

                    var trigger = new MultiDataTrigger();
                    trigger.Conditions.Add(new Condition(matches, color.Name));
                    trigger.Conditions.Add(new Condition(new Binding(nameof(ListViewItem.IsSelected)) { RelativeSource = RelativeSource.Self }, false));
                    trigger.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.GetOrAdd(color.Hex, MakeBrush)));
                    style.Triggers.Add(trigger);
                }

                rows.ItemContainerStyle = style;
            }
            catch (Exception ex)
            {
                PluginLog.ErrorOnce(nameof(RowColors), "apply", ex);
            }
        }

        private static SolidColorBrush MakeBrush(string hex)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            return brush;
        }

        private sealed class Holder
        {
            public Holder(Style? style) => Style = style;

            public Style? Style { get; }
        }
    }

    /// <summary>
    /// Row → the name of the colour its first matching rule gives, or nothing. The first value is the row itself
    /// (XProtect's ObservableAlarm / ObservableEvent); the rest are only there so the binding re-runs when one of
    /// the watched fields changes. Fields are read from the row by property name.
    /// </summary>
    internal sealed class RowColorConverter : IMultiValueConverter
    {
        private static readonly ConcurrentDictionary<(Type, string), PropertyInfo?> Properties = new ConcurrentDictionary<(Type, string), PropertyInfo?>();

        private static readonly Dictionary<RuleField, string[]> Names = new Dictionary<RuleField, string[]>
        {
            [RuleField.Message] = new[] { "Message" },
            [RuleField.Source] = new[] { "Source" },
            [RuleField.Name] = new[] { "Name" },
            [RuleField.Priority] = new[] { "PriorityName", "Priority" },
            [RuleField.State] = new[] { "StateName" },
            [RuleField.Owner] = new[] { "AssignedTo" },
        };

        private readonly bool _isEvents;

        public RowColorConverter(bool isEvents) => _isEvents = isEvents;

        /// <summary>The row properties whose changes should recolour it. Events have no priority, state or owner.</summary>
        public static IEnumerable<string> Watched(bool isEvents) =>
            isEvents ? new[] { "Message", "Source", "Name" } : new[] { "Message", "Source", "Name", "PriorityName", "StateName", "AssignedTo" };

        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            try
            {
                object? row = values != null && values.Length > 0 ? values[0] : null;
                if (row == null || row == DependencyProperty.UnsetValue) return DependencyProperty.UnsetValue;
                RuleColor? color = ColorRules.Pick(ToolSettings.Options.Rules, _isEvents, field => Read(row, field));
                return (object?)color?.Name ?? DependencyProperty.UnsetValue;
            }
            catch (Exception ex)
            {
                PluginLog.ErrorOnce(nameof(RowColorConverter), "convert", ex);
                return DependencyProperty.UnsetValue;
            }
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) => new object[0];

        /// <summary>One field of a row as text, e.g. its Message or Priority name.</summary>
        public static string? Read(object row, RuleField field)
        {
            foreach (string name in Names[field])
            {
                PropertyInfo? property = Properties.GetOrAdd((row.GetType(), name), key => key.Item1.GetProperty(key.Item2, BindingFlags.Instance | BindingFlags.Public));
                if (property == null) continue;
                object? value = property.GetValue(row);
                if (value != null) return System.Convert.ToString(value, CultureInfo.CurrentCulture);
            }

            return null;
        }
    }
}
