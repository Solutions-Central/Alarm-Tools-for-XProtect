using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using VideoOS.Platform.Client;
using VideoOS.Platform.UI.Controls;
using XpAlarmTools.Core;

namespace XpAlarmTools.Plugin
{
    /// <summary>
    /// Alarm Tools' settings: the export list's before / after times, whether the alarm list switches back to
    /// alarms when one arrives, the text colour rules (first match wins), hidden messages and the rule actions.
    /// Shown under XProtect's own settings on Settings › Alarm Manager (<see cref="AlarmManagerSettings"/>), or as
    /// a page of its own, "Alarm Tools", where that cannot be done.
    /// </summary>
    internal sealed class SettingsPanel : SettingsPanelPlugin
    {
        private readonly bool _embedded;

        /// <param name="embedded">Drawn under XProtect's settings on the Alarm Manager page rather than as a page of its own.</param>
        public SettingsPanel(bool embedded = false)
        {
            _embedded = embedded;
        }

        private VideoOSTextBoxMedium? _before;
        private VideoOSTextBoxMedium? _after;
        private VideoOSCheckBoxMedium? _switch;
        private StackPanel? _ruleRows;
        private StackPanel? _hiddenRows;
        private List<ColorRule> _rules = new List<ColorRule>();
        private List<string> _hidden = new List<string>();
        private ComboBox? _ruleKeep;
        private ComboBox? _ruleType;
        private ComboBox? _ruleGroup;

        public override Guid Id => Ids.SettingsPage;

        public override string Title => "Alarm Tools";

        public override void Init()
        {
        }

        public override void Close()
        {
        }

        public override UserControl GenerateUserControl() =>
            new UserControl { Content = new ScrollViewer { Content = BuildPage(), VerticalScrollBarVisibility = ScrollBarVisibility.Auto } };

        /// <summary>The settings themselves; <see cref="TrySaveChanges"/> saves what is in them.</summary>
        public FrameworkElement BuildPage()
        {
            ToolOptions current = ToolSettings.Options;
            _rules = current.Rules.ToList();
            _hidden = current.Hidden.ToList();
            _hiddenRows = new StackPanel();
            _before = new VideoOSTextBoxMedium { Text = current.Window.BeforeSeconds.ToString(CultureInfo.CurrentCulture), Width = 90 };
            _after = new VideoOSTextBoxMedium { Text = current.Window.AfterSeconds.ToString(CultureInfo.CurrentCulture), Width = 90 };
            _switch = new VideoOSCheckBoxMedium { Content = "Switch the List to Alarms When an Alarm Arrives", IsChecked = current.SwitchToAlarms, Margin = new Thickness(0, 4, 0, 0) };
            _ruleRows = new StackPanel();

            // On the Alarm Manager page, the sections line up with XProtect's own (left edge 10, its section
            // headings) under an "Alarm Tools" heading; on a page of their own they use the SDK's headings.
            var page = new StackPanel
            {
                Margin = _embedded ? new Thickness(10, 30, 16, 16) : new Thickness(16),
                MaxWidth = 720,
                HorizontalAlignment = HorizontalAlignment.Left,
            };

            if (_embedded) page.Children.Add(new VideoOSTextBlockH3 { Text = "Alarm Tools", Margin = new Thickness(0, 0, 0, 4) });
            page.Children.Add(new VideoOSTextBlockBodyMedium
            {
                Text = _embedded
                    ? "Shared by every Smart Client on this XProtect system (the settings above are yours alone). Changes reach the others within a minute."
                    : "These settings are shared by every Smart Client on this XProtect system. Changes reach the others within a minute.",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, _embedded ? 6 : 16),
            });
            page.Children.Add(Heading("Export List", first: true));
            page.Children.Add(Help("When alarms or events are added to the export list or locked, each camera's video starts this long before the alarm and ends this long after it."));
            page.Children.Add(Row(Labelled("Seconds Before Each Alarm", _before), Labelled("Seconds After Each Alarm", _after)));

            page.Children.Add(Heading("Alarm List"));
            page.Children.Add(_switch);

            page.Children.Add(Heading("Text Colours"));
            page.Children.Add(Help("Rows in the alarm list take the colour of the first rule they match. Colours are set here only."));
            page.Children.Add(_ruleRows);
            page.Children.Add(AddRuleRow());
            ShowRules();

            page.Children.Add(Heading("Hidden Messages"));
            page.Children.Add(Help("Alarms and events with these messages are left out of every alarm list. Right-click a row and choose Hide to add one."));
            page.Children.Add(_hiddenRows);
            ShowHidden();

            page.Children.Add(Heading("Rule Actions"));
            page.Children.Add(Help("Alarm Tools adds four actions to Rules in the Management Client: Add the Event's Video to the Export List, "
                + "Lock the Event's Video as Evidence, Create an Incident With the Event's Video, and Add the Event's Video to the Newest Incident "
                + "From Its Source. The Event Server runs them for the event that triggers the rule, with that event's cameras and the times under "
                + "Export List above. The last one puts a source's events into the incident a rule started for that source, until the incident is "
                + "older than the time below; the next event then starts a new incident."));
            _ruleKeep = DarkStyles.ComboBox(KeepChoices(RetentionChoice.All, current.RuleLockKeep), RuleText.Keep(current.RuleLockKeep).Label, 180);
            _ruleType = DarkStyles.ComboBox(TypeChoices(Array.Empty<string>(), current.RuleIncidentType), TypeLabel(current.RuleIncidentType), 220);
            _ruleGroup = DarkStyles.ComboBox(GroupChoice.All.Select(c => c.Label).ToList(), GroupChoice.ByMinutes(current.RuleGroupMinutes).Label, 160);
            page.Children.Add(Row(Labelled("Keep Rule Evidence Locks For", _ruleKeep), Labelled("Type of Rule Incidents", _ruleType)));
            var groupRow = Row(Labelled("Use One Incident per Source For", _ruleGroup));
            groupRow.Margin = new Thickness(0, 12, 0, 0);
            page.Children.Add(groupRow);
            FillRuleChoicesAsync(current);
            return page;
        }

        /// <summary>A section heading: the SDK's on a page of its own; XProtect's own Alarm Manager style (12, semibold) under its settings.</summary>
        private FrameworkElement Heading(string text, bool first = false)
        {
            if (!_embedded) return new VideoOSTextBlockH3 { Text = text, Margin = new Thickness(0, first ? 0 : 24, 0, 0) };
            return new TextBlock { Text = text, FontSize = 12, FontWeight = FontWeights.DemiBold, Margin = new Thickness(0, first ? 14 : 26, 0, 2) };
        }

        private const string NoType = "No Type";

        private static List<string> KeepChoices(IEnumerable<RetentionChoice> offered, string saved)
        {
            var labels = offered.Where(c => !c.IsUntilDate).Select(c => c.Label).ToList();
            string current = RuleText.Keep(saved).Label;
            if (!labels.Contains(current)) labels.Insert(0, current);
            return labels;
        }

        private static List<string> TypeChoices(IEnumerable<string> types, string saved)
        {
            var labels = new List<string> { NoType };
            labels.AddRange(types.Where(t => !string.IsNullOrWhiteSpace(t)));
            if (!string.IsNullOrWhiteSpace(saved) && !labels.Contains(saved.Trim(), StringComparer.OrdinalIgnoreCase)) labels.Add(saved.Trim());
            return labels;
        }

        private static string TypeLabel(string saved) => string.IsNullOrWhiteSpace(saved) ? NoType : saved.Trim();

        /// <summary>The evidence lock profile's own durations and Incident Manager's types, once read from the servers.</summary>
        private async void FillRuleChoicesAsync(ToolOptions current)
        {
            try
            {
                IReadOnlyList<RetentionChoice> offered = await System.Threading.Tasks.Task.Run(() => EvidenceLocker.ReadProfileChoices());
                if (_ruleKeep != null && offered.Count > 0)
                {
                    string chosen = _ruleKeep.SelectedItem as string ?? RuleText.Keep(current.RuleLockKeep).Label;
                    var labels = KeepChoices(offered, chosen);
                    _ruleKeep.ItemsSource = labels;
                    _ruleKeep.SelectedItem = labels.Contains(chosen) ? chosen : labels[0];
                }
            }
            catch (Exception ex)
            {
                PluginLog.ErrorOnce(nameof(SettingsPanel), "profile", ex);
            }

            try
            {
                if (!IncidentManagerAccess.IsInstalled)
                {
                    if (_ruleType != null) _ruleType.ToolTip = "Incident Manager is not installed in this Smart Client.";
                    return;
                }

                IReadOnlyList<IncidentManagerAccess.IncidentType> types = await System.Threading.Tasks.Task.Run(() => IncidentManagerAccess.Types());
                if (_ruleType == null) return;
                string chosen = _ruleType.SelectedItem as string ?? TypeLabel(current.RuleIncidentType);
                var labels = TypeChoices(types.Select(t => t.Title), chosen == NoType ? string.Empty : chosen);
                _ruleType.ItemsSource = labels;
                _ruleType.SelectedItem = labels.FirstOrDefault(l => string.Equals(l, chosen, StringComparison.OrdinalIgnoreCase)) ?? NoType;
            }
            catch (Exception ex)
            {
                PluginLog.ErrorOnce(nameof(SettingsPanel), "types", ex);
            }
        }

        public override void CloseUserControl()
        {
            _before = null;
            _after = null;
            _switch = null;
            _ruleRows = null;
            _hiddenRows = null;
            _ruleKeep = null;
            _ruleType = null;
            _ruleGroup = null;
        }

        private void ShowHidden()
        {
            if (_hiddenRows == null) return;
            _hiddenRows.Children.Clear();
            if (_hidden.Count == 0)
            {
                _hiddenRows.Children.Add(new VideoOSTextBlockBodyMedium { Text = "Nothing is hidden.", Opacity = 0.75, Margin = new Thickness(0, 6, 0, 6) });
                return;
            }

            foreach (string message in _hidden.ToList())
            {
                var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
                var show = new VideoOSButtonTextSmall { Content = "Show Again", VerticalAlignment = VerticalAlignment.Center };
                show.Click += (s, e) =>
                {
                    _hidden.Remove(message);
                    ShowHidden();
                };
                DockPanel.SetDock(show, Dock.Right);
                row.Children.Add(show);
                row.Children.Add(new VideoOSTextBlockBodyMedium { Text = message, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
                _hiddenRows.Children.Add(row);
            }
        }

        public override bool TrySaveChanges(out string error)
        {
            error = string.Empty;
            if (_before == null || _after == null || _switch == null) return true;
            if (!TryRead(_before.Text, out int before) || !TryRead(_after.Text, out int after))
            {
                error = "Enter whole seconds from 0 to " + ExportWindow.MaxSeconds + ".";
                return false;
            }

            try
            {
                ToolOptions saved = ToolSettings.Options;
                string keep = _ruleKeep?.SelectedItem as string ?? saved.RuleLockKeep;
                string type = _ruleType?.SelectedItem as string ?? TypeLabel(saved.RuleIncidentType);
                int group = _ruleGroup?.SelectedItem is string groupLabel ? GroupChoice.ByLabel(groupLabel).Minutes : saved.RuleGroupMinutes;
                var chosen = saved.With(new ExportWindow(before, after), _switch.IsChecked == true, _rules, _hidden, keep, type == NoType ? string.Empty : type, group);
                if (chosen.ToText() != ToolSettings.Options.ToText()) ToolSettings.Save(chosen);
                return true;
            }
            catch (Exception ex)
            {
                PluginLog.Error(nameof(SettingsPanel), ex);
                error = "Could not save: " + ex.Message;
                return false;
            }
        }

        private void ShowRules()
        {
            if (_ruleRows == null) return;
            _ruleRows.Children.Clear();
            if (_rules.Count == 0)
            {
                _ruleRows.Children.Add(new VideoOSTextBlockBodyMedium { Text = "No colour rules yet.", Opacity = 0.75, Margin = new Thickness(0, 6, 0, 6) });
                return;
            }

            foreach (ColorRule rule in _rules.ToList())
            {
                var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
                var remove = new VideoOSButtonTransparentSmall { Content = "×", ToolTip = "Remove This Rule", Padding = new Thickness(8, 0, 8, 0) };
                System.Windows.Automation.AutomationProperties.SetName(remove, "Remove rule: " + rule.Describe());
                remove.Click += (s, e) =>
                {
                    _rules.Remove(rule);
                    ShowRules();
                };
                DockPanel.SetDock(remove, Dock.Right);
                row.Children.Add(remove);
                var dot = new Ellipse { Width = 12, Height = 12, Fill = Brush(rule.Color.Hex), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(dot, Dock.Left);
                row.Children.Add(dot);
                row.Children.Add(new VideoOSTextBlockBodyMedium { Text = rule.Describe(), VerticalAlignment = VerticalAlignment.Center, Foreground = Brush(rule.Color.Hex) });
                _ruleRows.Children.Add(row);
            }
        }

        /// <summary>Field, match, text, colour, scope and an Add button, for a rule typed by hand.</summary>
        private FrameworkElement AddRuleRow()
        {
            var field = DarkStyles.ComboBox(Enum.GetValues(typeof(RuleField)).Cast<RuleField>().ToList(), RuleField.Message, 110);
            var match = DarkStyles.ComboBox(new[] { RuleMatch.Is, RuleMatch.Contains, RuleMatch.StartsWith }.Select(ColorRule.Words).ToList(), "Contains", 110);
            var text = new VideoOSTextBoxMedium { Width = 170, PlaceholderText = "Text" };
            var color = DarkStyles.ComboBox(RuleColor.All, RuleColor.All[0], 100);
            var scope = DarkStyles.ComboBox(new[] { RuleScope.AlarmsAndEvents, RuleScope.Alarms, RuleScope.Events }.Select(ColorRule.Words).ToList(), ColorRule.Words(RuleScope.AlarmsAndEvents), 160);
            var add = new VideoOSButtonSecondarySmall { Content = "Add Rule", VerticalAlignment = VerticalAlignment.Center };
            add.Click += (s, e) =>
            {
                if (string.IsNullOrWhiteSpace(text.Text)) return;
                RuleMatch chosenMatch = new[] { RuleMatch.Is, RuleMatch.Contains, RuleMatch.StartsWith }.FirstOrDefault(m => ColorRule.Words(m) == match.SelectedItem as string);
                RuleScope chosenScope = new[] { RuleScope.AlarmsAndEvents, RuleScope.Alarms, RuleScope.Events }.FirstOrDefault(m => ColorRule.Words(m) == scope.SelectedItem as string);
                var rule = new ColorRule((RuleField)field.SelectedItem, chosenMatch, text.Text, (RuleColor)color.SelectedItem, chosenScope);
                if (!_rules.Contains(rule)) _rules.Add(rule);
                text.Text = string.Empty;
                ShowRules();
            };

            var wrap = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            foreach (FrameworkElement part in new FrameworkElement[] { field, match, text, color, scope, add })
            {
                part.Margin = new Thickness(0, 0, 8, 6);
                wrap.Children.Add(part);
            }

            return wrap;
        }

        private static bool TryRead(string text, out int seconds) =>
            int.TryParse((text ?? string.Empty).Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out seconds)
            && seconds >= 0 && seconds <= ExportWindow.MaxSeconds;

        private static VideoOSTextBlockBodySmall Help(string text) =>
            new VideoOSTextBlockBodySmall { Text = text, TextWrapping = TextWrapping.Wrap, Opacity = 0.8, Margin = new Thickness(0, 4, 0, 10) };

        private static StackPanel Labelled(string caption, FrameworkElement field)
        {
            var panel = new StackPanel { Margin = new Thickness(0, 0, 24, 0) };
            panel.Children.Add(new VideoOSTextBlockLabel { Text = caption, Margin = new Thickness(0, 0, 0, 4) });
            panel.Children.Add(field);
            return panel;
        }

        private static StackPanel Row(params FrameworkElement[] parts)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (FrameworkElement part in parts) row.Children.Add(part);
            return row;
        }

        private static SolidColorBrush Brush(string hex)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            return brush;
        }
    }
}
