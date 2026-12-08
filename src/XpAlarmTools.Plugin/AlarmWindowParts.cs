using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using VideoOS.Platform;
using VideoOS.Platform.Data;
using VideoOS.Platform.Proxy.AlarmClient;

namespace XpAlarmTools.Plugin
{
    /// <summary>
    /// Alarm Tools' parts in XProtect's alarm window (the one that opens when an alarm is double-clicked):
    ///   - a "Send To" button beside Print, dropping down Export List / Evidence Lock… / New Incident… / Existing
    ///     Incident…;
    ///   - the same choices under Send To in a right-click menu (<see cref="SendToMenu"/>, as in the alarm list);
    ///   - notes from Alarm Tools go into the open window's activity list at once (<see cref="TryAddNote"/>).
    ///
    /// NOT A SUPPORTED XPROTECT API. That window is a dialog of XProtect's alarm plugin with no place for plugin
    /// controls, so this finds it among the open windows and adds to it. The window has no right-click menu of
    /// its own: the menu is set on its editor, so it opens over the fields, labels and activity list, while the
    /// text boxes keep their Cut / Copy / Paste and the video keeps its own. Any step that does not find what it
    /// expects stops quietly (logged once), and the window stays exactly as XProtect made it.
    /// </summary>
    internal sealed class AlarmWindowParts
    {
        public static readonly AlarmWindowParts Instance = new AlarmWindowParts();

        private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private readonly HashSet<System.Windows.Forms.Form> _seen = new HashSet<System.Windows.Forms.Form>();
        private DispatcherTimer? _timer;

        public void Start()
        {
            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
            _timer.Tick += (s, e) => Look();
            _timer.Start();
        }

        public void Stop()
        {
            _timer?.Stop();
            _timer = null;
            _seen.Clear();
        }

        /// <summary>
        /// Puts the note in the open alarm window of this alarm, the way the window adds an operator's comment (so
        /// it shows there at once and is saved by XProtect). False when no loaded window shows it. UI thread.
        /// </summary>
        public bool TryAddNote(Guid alarmId, string text)
        {
            try
            {
                foreach (System.Windows.Forms.Form form in _seen.ToList())
                {
                    if (form.IsDisposed || !(AlarmListAccess.FindField(form.GetType(), XProtectAlarms.AlarmWindowIdField)?.GetValue(form) is Guid id) || id != alarmId) continue;
                    object? editor = AlarmListAccess.FindField(form.GetType(), XProtectAlarms.AlarmWindowEditorField)?.GetValue(form);
                    if (!(editor is DispatcherObject owner)) return false;
                    return owner.Dispatcher.CheckAccess() ? AddNote(editor, text) : (bool)owner.Dispatcher.Invoke(new Func<bool>(() => AddNote(editor, text)));
                }
            }
            catch (Exception ex)
            {
                PluginLog.ErrorOnce(nameof(AlarmWindowParts), "note", ex);
            }

            return false;
        }

        private static bool AddNote(object editor, string text)
        {
            Type type = editor.GetType();
            if (AlarmListAccess.FindField(type, XProtectAlarms.AlarmWindowLoadingField)?.GetValue(editor) is bool loading && loading) return false;
            if (AlarmListAccess.FindField(type, XProtectAlarms.AlarmWindowHistoryField)?.GetValue(editor) == null) return false;

            Type? activityType = type.Assembly.GetType(XProtectAlarms.AlarmWindowActivityType, false);
            MethodInfo? apply = type.GetMethod(XProtectAlarms.AlarmWindowApplyMethod, AnyInstance, null,
                activityType == null ? Type.EmptyTypes : new[] { activityType, typeof(List<KeyValuePair<string, string>>) }, null);
            if (activityType == null || apply == null)
            {
                PluginLog.InfoOnce(nameof(AlarmWindowParts), "apply", "The alarm window adds comments differently in this version; notes go to the alarm directly.");
                return false;
            }

            object activity = Activator.CreateInstance(activityType, text, Guid.NewGuid());
            apply.Invoke(editor, new[] { activity, new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>("Comment", text) } });
            return true;
        }

        private void Look()
        {
            try
            {
                foreach (System.Windows.Forms.Form form in System.Windows.Forms.Application.OpenForms)
                {
                    if (form.GetType().FullName != XProtectAlarms.AlarmWindowType || _seen.Contains(form)) continue;
                    _seen.Add(form);
                    form.FormClosed += (s, e) => _seen.Remove(form);
                    if (form.InvokeRequired) form.BeginInvoke(new Action(() => Decorate(form)));
                    else Decorate(form);
                }
            }
            catch (Exception ex)
            {
                PluginLog.ErrorOnce(nameof(AlarmWindowParts), "look", ex);
            }
        }

        private static void Decorate(System.Windows.Forms.Form form)
        {
            object? editor = AlarmListAccess.FindField(form.GetType(), XProtectAlarms.AlarmWindowEditorField)?.GetValue(form);
            AddMenu(form, editor);
            AddButton(form, editor);
        }

        private static void AddMenu(System.Windows.Forms.Form form, object? editor)
        {
            try
            {
                if (!(editor is FrameworkElement element))
                {
                    PluginLog.InfoOnce(nameof(AlarmWindowParts), "editor", "The alarm window has no editor where expected; no right-click menu added.");
                    return;
                }

                if (element.ContextMenu != null)
                {
                    PluginLog.InfoOnce(nameof(AlarmWindowParts), "own-menu", "The alarm window has a right-click menu of its own now; Send To not added.");
                    return;
                }

                // The window is a WinForms form of its own, so the Smart Client's menu styles are looked up from the
                // editor and set by hand rather than trusted to reach the menu by themselves.
                var sendTo = new SendToMenu(() => ReadAlarm(form, editor), dialog => Own(dialog, form), "the alarm window",
                    element.TryFindResource(typeof(MenuItem)) as Style);
                var menu = new ContextMenu();
                if (element.TryFindResource(typeof(ContextMenu)) is Style menuStyle) menu.Style = menuStyle;
                menu.Items.Add(sendTo.AsSubmenu());
                menu.Opened += (s, e) => sendTo.Refresh(true);
                element.ContextMenu = menu;
                PluginLog.InfoOnce(nameof(AlarmWindowParts), "menu", "Send To added to the alarm window's right-click menu.");
            }
            catch (Exception ex)
            {
                PluginLog.ErrorOnce(nameof(AlarmWindowParts), "menu", ex);
            }
        }

        private static void AddButton(System.Windows.Forms.Form form, object? editor)
        {
            try
            {
                if (!(AlarmListAccess.FindField(editor?.GetType(), XProtectAlarms.AlarmWindowPrintButtonField)?.GetValue(editor) is Button print))
                {
                    PluginLog.InfoOnce(nameof(AlarmWindowParts), "print", "The alarm window has no Print button where expected; no Send To button added.");
                    return;
                }

                var sendTo = new SendToMenu(() => ReadAlarm(form, editor), dialog => Own(dialog, form), "the alarm window",
                    print.TryFindResource(typeof(MenuItem)) as Style);
                ContextMenu dropDown = sendTo.AsDropDown(print.TryFindResource(typeof(ContextMenu)) as Style);
                var button = new Button
                {
                    Content = ButtonContent(),
                    Style = print.Style,
                    Margin = print.Margin,
                    Padding = print.Padding,
                    MinWidth = print.MinWidth,
                    Height = print.Height,
                    VerticalAlignment = print.VerticalAlignment,
                    ToolTip = "Send This Alarm to the Export List, an Evidence Lock or an Incident",
                };
                AutomationProperties.SetName(button, "Send To");
                dropDown.Opened += (s, e) => sendTo.Refresh(true);
                button.Click += (s, e) =>
                {
                    dropDown.PlacementTarget = button;
                    dropDown.Placement = PlacementMode.Bottom;
                    dropDown.IsOpen = true;
                };

                DependencyObject? parent = VisualTreeHelper.GetParent(print) ?? print.Parent;
                if (parent is Grid grid)
                {
                    // Print sits in a grid cell: put Print and the new button side by side in that same cell.
                    int index = grid.Children.IndexOf(print);
                    var pair = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = print.HorizontalAlignment, VerticalAlignment = print.VerticalAlignment };
                    Grid.SetRow(pair, Grid.GetRow(print));
                    Grid.SetColumn(pair, Grid.GetColumn(print));
                    Grid.SetRowSpan(pair, Grid.GetRowSpan(print));
                    Grid.SetColumnSpan(pair, Grid.GetColumnSpan(print));
                    grid.Children.RemoveAt(index);
                    pair.Children.Add(print);
                    pair.Children.Add(button);
                    grid.Children.Insert(index, pair);
                }
                else if (parent is Panel panel)
                {
                    panel.Children.Insert(panel.Children.IndexOf(print) + 1, button);
                }
                else
                {
                    PluginLog.InfoOnce(nameof(AlarmWindowParts), "parent", "The alarm window's Print button sits in a " + (parent?.GetType().Name ?? "nothing") + "; no Send To button added.");
                    return;
                }

                PluginLog.InfoOnce(nameof(AlarmWindowParts), "added", "Send To button placed in the alarm window.");
            }
            catch (Exception ex)
            {
                PluginLog.ErrorOnce(nameof(AlarmWindowParts), "add", ex);
            }
        }

        /// <summary>"Send To" and a small down chevron in the button's own text colour.</summary>
        private static FrameworkElement ButtonContent()
        {
            var chevron = new Path
            {
                Data = Geometry.Parse("M0,0 L4,4 L8,0"),
                StrokeThickness = 1.5,
                Width = 8,
                Height = 5,
                Stretch = Stretch.None,
                Margin = new Thickness(7, 1, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            chevron.SetBinding(Shape.StrokeProperty, new Binding(nameof(Control.Foreground))
            {
                RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Button), 1),
            });
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(new TextBlock { Text = "Send To", VerticalAlignment = VerticalAlignment.Center });
            content.Children.Add(chevron);
            return content;
        }

        /// <summary>
        /// The window's alarm: the full alarm XProtect loaded for it, else read again from the Event Server it came
        /// from. Null (and the operator told) when neither works.
        /// </summary>
        private static SendSelection? ReadAlarm(System.Windows.Forms.Form form, object? editor)
        {
            Guid id = AlarmListAccess.FindField(form.GetType(), XProtectAlarms.AlarmWindowIdField)?.GetValue(form) is Guid known ? known : Guid.Empty;
            object? row = AlarmListAccess.FindField(editor?.GetType(), XProtectAlarms.AlarmWindowRowField)?.GetValue(editor);
            ServerId? server = row?.GetType().GetProperty(XProtectAlarms.RowServerProperty)?.GetValue(row) as ServerId;

            Alarm? alarm = AlarmListAccess.FindField(editor?.GetType(), XProtectAlarms.AlarmWindowAlarmField)?.GetValue(editor) as Alarm;
            if (alarm == null && id != Guid.Empty)
            {
                alarm = new AlarmClientManager().GetAlarmClient(server ?? EnvironmentManager.Instance.MasterSite.ServerId).Get(id);
            }

            if (alarm == null)
            {
                Notice.Show("Could not read this alarm. Use Send To in the alarm list instead.", true);
                return null;
            }

            AlarmRef? reference = id != Guid.Empty ? new AlarmRef(id, server) : null;
            return new SendSelection(new[] { alarm }, new BaseEvent[0], isEvents: false, new[] { reference });
        }

        /// <summary>A dialog opened from the alarm window stays over it (the window is WinForms, so by handle).</summary>
        private static void Own(Window dialog, System.Windows.Forms.Form form)
        {
            try
            {
                if (!form.IsDisposed) new WindowInteropHelper(dialog).Owner = form.Handle;
            }
            catch (Exception ex)
            {
                PluginLog.ErrorOnce(nameof(AlarmWindowParts), "owner", ex);
            }
        }
    }
}
