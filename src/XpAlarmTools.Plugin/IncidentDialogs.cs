using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using VideoOS.Platform;
using VideoOS.Platform.UI;
using VideoOS.Platform.UI.Controls;
using XpAlarmTools.Core;

namespace XpAlarmTools.Plugin
{
    /// <summary>
    /// The video part of both incident dialogs: Before / After (starting from the export settings), one row per
    /// camera clip with ×, and Add Cameras… (XProtect's own camera picker). Clips are planned by
    /// <see cref="IncidentPlan"/>: overlapping stretches of one camera are one clip.
    /// </summary>
    internal sealed class ClipEditor
    {
        private readonly IReadOnlyList<SelectedRow> _rows;
        private readonly Func<Window> _owner;
        private readonly HashSet<Guid> _removed = new HashSet<Guid>();
        private readonly List<Guid> _added = new List<Guid>();
        private readonly VideoOSTextBoxSmall _before;
        private readonly VideoOSTextBoxSmall _after;
        private readonly VideoOSTextBlockLabel _title;
        private readonly StackPanel _list = new StackPanel();

        public ClipEditor(IReadOnlyList<SelectedRow> rows, Func<Window> owner)
        {
            _rows = rows;
            _owner = owner;
            Window = ToolSettings.Load();
            _before = new VideoOSTextBoxSmall { Text = DurationText.Of(Window.BeforeSeconds), Width = 76, Margin = new Thickness(6, 0, 0, 0) };
            _after = new VideoOSTextBoxSmall { Text = DurationText.Of(Window.AfterSeconds), Width = 76, Margin = new Thickness(6, 0, 0, 0) };
            System.Windows.Automation.AutomationProperties.SetName(_before, "Video Before Each Alarm");
            System.Windows.Automation.AutomationProperties.SetName(_after, "Video After Each Alarm");
            _before.TextChanged += (s, e) => Recompute();
            _after.TextChanged += (s, e) => Recompute();
            _title = new VideoOSTextBlockLabel { VerticalAlignment = VerticalAlignment.Center };

            var times = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            times.Children.Add(new VideoOSTextBlockLabel { Text = "Before", VerticalAlignment = VerticalAlignment.Center });
            times.Children.Add(_before);
            times.Children.Add(new VideoOSTextBlockLabel { Text = "After", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) });
            times.Children.Add(_after);
            var head = new DockPanel { Margin = new Thickness(0, 14, 0, 6), LastChildFill = false };
            DockPanel.SetDock(times, Dock.Right);
            head.Children.Add(times);
            head.Children.Add(_title);

            var addCameras = new VideoOSButtonSecondarySmall { Content = "Add Cameras…", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
            addCameras.Click += (s, e) => ChooseCameras();

            var view = new StackPanel();
            view.Children.Add(head);
            view.Children.Add(new Border
            {
                BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x80, 0x8A, 0x90, 0x94)),
                Padding = new Thickness(10, 2, 4, 2),
                Child = new ScrollViewer { Content = _list, MaxHeight = 210, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            });
            view.Children.Add(addCameras);
            View = view;
            Recompute();
        }

        public FrameworkElement View { get; }

        public ExportWindow Window { get; private set; }

        public IReadOnlyList<Clip> Clips { get; private set; } = Array.Empty<Clip>();

        /// <summary>Set while Before or After cannot be read.</summary>
        public string? Problem { get; private set; }

        public event Action? Changed;

        /// <summary>A camera's name for the clip list and Incident Manager.</summary>
        public static string CameraName(Guid camera)
        {
            try { return Configuration.Instance.GetItem(camera, Kind.Camera)?.Name ?? "Camera"; }
            catch { return "Camera"; }
        }

        private void Recompute()
        {
            if (DurationText.TryParse(_before.Text, out int before) && DurationText.TryParse(_after.Text, out int after))
            {
                Window = new ExportWindow(before, after);
                Problem = null;
            }
            else
            {
                Problem = "Enter Before and After as durations, for example 30 s or 1 min (up to 60 min).";
            }

            var sources = _rows.Select(r => new ClipSource(r.TimeUtc, r.Cameras));
            Clips = IncidentPlan.Clips(sources, Window, _removed, _added);
            Show();
            Changed?.Invoke();
        }

        private void Show()
        {
            _title.Text = "Video · " + (Clips.Count == 1 ? "1 Clip" : Clips.Count + " Clips");
            _list.Children.Clear();
            if (Clips.Count == 0)
            {
                _list.Children.Add(new VideoOSTextBlockBodyMedium { Text = "No video. Use Add Cameras to choose some.", Opacity = 0.75, Margin = new Thickness(0, 8, 0, 8) });
                return;
            }

            foreach (Clip clip in Clips)
            {
                string name = CameraName(clip.Camera);
                var remove = new VideoOSButtonTransparentSmall { Content = "×", ToolTip = "Remove " + name, Padding = new Thickness(8, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
                System.Windows.Automation.AutomationProperties.SetName(remove, "Remove " + name);
                Guid camera = clip.Camera;
                remove.Click += (s, e) =>
                {
                    _removed.Add(camera);
                    _added.Remove(camera);
                    Recompute();
                };
                var when = new VideoOSTextBlockBodyMedium { Text = Range(clip), Opacity = 0.75, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 4, 0) };
                var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                names.Children.Add(new VideoOSTextBlockBodyMedium { Text = name, TextTrimming = TextTrimming.CharacterEllipsis });
                names.Children.Add(new VideoOSTextBlockBodySmall { Text = Why(camera), Opacity = 0.7, TextTrimming = TextTrimming.CharacterEllipsis });
                var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
                DockPanel.SetDock(remove, Dock.Right);
                DockPanel.SetDock(when, Dock.Right);
                row.Children.Add(remove);
                row.Children.Add(when);
                row.Children.Add(names);
                _list.Children.Add(row);
            }
        }

        /// <summary>Which selected rows a camera's clip comes from, or "Added by Hand".</summary>
        private string Why(Guid camera)
        {
            var from = _rows.Where(r => r.Cameras.Contains(camera)).Select(r => r.Source.Length > 0 ? r.Source : r.Name).Where(s => s.Length > 0).Distinct().ToList();
            if (from.Count == 0) return "Added by Hand · All Selected";
            return from.Count <= 2 ? string.Join(", ", from) : from[0] + ", " + from[1] + " and " + (from.Count - 2) + " More";
        }

        private static string Range(Clip clip)
        {
            DateTime from = clip.From.ToLocalTime();
            DateTime to = clip.To.ToLocalTime();
            string day = from.Date == DateTime.Today ? string.Empty : from.ToString("d", CultureInfo.CurrentCulture) + " ";
            return day + from.ToString("T", CultureInfo.CurrentCulture) + " – " + to.ToString("T", CultureInfo.CurrentCulture);
        }

        private void ChooseCameras()
        {
            try
            {
                var chosen = Clips.Select(c => c.Camera).Distinct().Select(id => { try { return Configuration.Instance.GetItem(id, Kind.Camera); } catch { return null; } })
                    .OfType<Item>().ToList();
                var picker = new ItemPickerWpfWindow
                {
                    Items = Configuration.Instance.GetItemsByKind(Kind.Camera),
                    KindsFilter = new List<Guid> { Kind.Camera },
                    SelectionMode = SelectionModeOptions.MultiSelect,
                    SelectedItems = chosen,
                    SearchEnabled = true,
                    Header = "Choose Cameras",
                    Description = "Choose the cameras whose video goes in the incident.",
                    AcceptButtonText = "Use These Cameras",
                    CancelButtonText = "Cancel",
                    Owner = _owner(),
                };
                if (picker.ShowDialog() != true) return;
                var picked = (picker.SelectedItems ?? Enumerable.Empty<Item>()).Where(i => i?.FQID?.Kind == Kind.Camera).Select(i => i.FQID.ObjectId).Distinct().ToList();
                foreach (Guid camera in Clips.Select(c => c.Camera).Distinct().Where(c => !picked.Contains(c)).ToList()) _removed.Add(camera);
                foreach (Guid camera in picked)
                {
                    _removed.Remove(camera);
                    if (!_added.Contains(camera)) _added.Add(camera);
                }

                Recompute();
            }
            catch (Exception ex)
            {
                PluginLog.Error(nameof(ClipEditor), ex);
                Notice.Show("Could not open the camera picker: " + ex.Message, true);
            }
        }
    }

    /// <summary>Text shared by both incident dialogs.</summary>
    internal static class IncidentText
    {
        /// <summary>One line per selected row, oldest first: "11/20/2026 4:32 PM · Point Alarm · Point 14 · Back Door".</summary>
        public static string Lines(IReadOnlyList<SelectedRow> rows) =>
            string.Join(Environment.NewLine, rows.OrderBy(r => r.TimeUtc).Select(r => EvidenceLockPlan.DescriptionLine(r.TimeUtc.ToLocalTime(), r.Name, r.Source)));

        public static string Selection(int count, bool events) =>
            count == 1 ? (events ? "the event" : "the alarm") : "the " + count + (events ? " events" : " alarms");

        public static string Clips(int count) => count == 1 ? "1 clip" : count + " clips";

        public static VideoOSTextBlockLabel Caption(string text) => new VideoOSTextBlockLabel { Text = text, Margin = new Thickness(0, 14, 0, 4) };

        public static VideoOSTextBlockBodyMedium ProblemText() => new VideoOSTextBlockBodyMedium
        {
            Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x5C, 0x61)),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 12, 0, 0),
            Visibility = Visibility.Collapsed,
        };

        public static void Show(TextBlock problem, string? text)
        {
            problem.Text = text ?? string.Empty;
            problem.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        }

        /// <summary>Adds each clip; returns how many went in and the first refusal, if any.</summary>
        public static (int Added, string? Refused) AddClips(object incident, IReadOnlyList<Clip> clips)
        {
            int added = 0;
            string? refused = null;
            foreach (Clip clip in clips)
            {
                try
                {
                    IncidentManagerAccess.AddClip(incident, clip.Camera, ClipEditor.CameraName(clip.Camera), clip.From, clip.To);
                    added++;
                }
                catch (Exception ex)
                {
                    refused ??= ex.Message;
                    PluginLog.ErrorOnce(nameof(IncidentText), "clip|" + ex.Message, ex);
                }
            }

            return (added, refused);
        }
    }

    /// <summary>
    /// "Create Incident…": Type (Incident Manager's own types, or none), Description (the selected rows, editable)
    /// and the video, as Incident Manager's own new-incident dialog plus the clips. Status and categories are set in
    /// Incident Manager afterwards, as for any new incident.
    /// </summary>
    internal sealed class CreateIncidentDialog : VideoOSDialog
    {
        private static readonly IncidentManagerAccess.IncidentType NoType = new IncidentManagerAccess.IncidentType(null, "No Type");

        private readonly IReadOnlyList<SelectedRow> _rows;
        private readonly bool _events;
        private readonly ComboBox _type;
        private readonly VideoOSTextBoxMedium _description;
        private readonly ClipEditor _clips;
        private readonly VideoOSTextBlockBodyMedium _problem = IncidentText.ProblemText();
        private readonly VideoOSDialogActionButtonPrimary _create;
        private readonly VideoOSDialogActionButtonSecondary _cancel;

        public CreateIncidentDialog(IReadOnlyList<SelectedRow> rows, bool events)
        {
            _rows = rows;
            _events = events;
            Title = "Create Incident";
            Width = 640;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;

            _type = DarkStyles.ComboBox(new List<IncidentManagerAccess.IncidentType> { NoType }, NoType, 320);
            _description = new VideoOSTextBoxMedium
            {
                Text = IncidentText.Lines(rows),
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                Height = 96,
                VerticalContentAlignment = VerticalAlignment.Top,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            };
            _clips = new ClipEditor(rows, () => this);
            _clips.Changed += () => IncidentText.Show(_problem, _clips.Problem);

            var form = new StackPanel { Margin = new Thickness(24, 16, 24, 12) };
            form.Children.Add(new VideoOSTextBlockBodyMedium { Text = "From " + IncidentText.Selection(rows.Count, events) + " selected in the list.", Opacity = 0.8 });
            form.Children.Add(IncidentText.Caption("Type"));
            form.Children.Add(_type);
            form.Children.Add(IncidentText.Caption("Description"));
            form.Children.Add(_description);
            form.Children.Add(_clips.View);
            form.Children.Add(new VideoOSTextBlockBodySmall
            {
                Text = "Status and categories are set in Incident Manager afterwards, as for any new incident.",
                TextWrapping = TextWrapping.Wrap,
                Opacity = 0.75,
                Margin = new Thickness(0, 12, 0, 0),
            });
            form.Children.Add(_problem);
            Content = form;

            _cancel = new VideoOSDialogActionButtonSecondary { Text = "Cancel" };
            _cancel.Click += (s, e) => Close();
            _create = new VideoOSDialogActionButtonPrimary { Text = "Create Incident", ActivateOnSubmit = true };
            _create.Click += async (s, e) => await CreateAsync();
            DialogActions.Add(_cancel);
            DialogActions.Add(_create);

            Loaded += async (s, e) =>
            {
                try
                {
                    IReadOnlyList<IncidentManagerAccess.IncidentType> types = await Task.Run(() => IncidentManagerAccess.Types());
                    _type.ItemsSource = new[] { NoType }.Concat(types).ToList();
                    _type.SelectedItem = NoType;
                }
                catch (Exception ex)
                {
                    PluginLog.ErrorOnce(nameof(CreateIncidentDialog), "types", ex);
                    IncidentText.Show(_problem, "Could not read Incident Manager's incident types (" + ex.Message + "). The incident can still be created without one.");
                }
            };
        }

        private async Task CreateAsync()
        {
            if (_clips.Problem != null)
            {
                IncidentText.Show(_problem, _clips.Problem);
                return;
            }

            IncidentText.Show(_problem, null);
            _create.IsEnabled = false;
            _cancel.IsEnabled = false;
            _create.Text = "Creating…";
            long? typeId = (_type.SelectedItem as IncidentManagerAccess.IncidentType)?.Id;
            string description = _description.Text.Trim();
            IReadOnlyList<Clip> clips = _clips.Clips;
            var (fromUtc, toUtc) = IncidentPlan.Span(clips, _rows.Select(r => r.TimeUtc), _clips.Window);
            try
            {
                var (id, added, refused) = await Task.Run(() =>
                {
                    object incident = IncidentManagerAccess.Create(typeId, description, fromUtc, toUtc);
                    var (count, why) = IncidentText.AddClips(incident, clips);
                    return (IncidentManagerAccess.IdOf(incident), count, why);
                });
                PluginLog.Info(nameof(CreateIncidentDialog), "Incident " + id + " created from " + _rows.Count + (_events ? " event(s)" : " alarm(s)") + " with " + added + " of " + clips.Count + " clip(s).");
                if (refused == null)
                {
                    Notice.Show("Incident " + id + " created with " + IncidentText.Clips(added) + ". It is in the Incident Manager tab.", false);
                }
                else
                {
                    Notice.Show("Incident " + id + " created, but " + (clips.Count - added) + " of " + clips.Count + " clips could not be added: " + refused, true);
                }

                AlarmNotes.Add(_rows, AlarmNoteText.IncidentCreated(id, added));
                Close();
            }
            catch (Exception ex)
            {
                PluginLog.Error(nameof(CreateIncidentDialog), ex);
                _create.IsEnabled = true;
                _cancel.IsEnabled = true;
                _create.Text = "Create Incident";
                IncidentText.Show(_problem, "The incident was not created: " + ex.Message);
            }
        }
    }

    /// <summary>
    /// "Add to Incident…": the newest incidents (find by number or text), the same video, and the selected rows as a
    /// comment, so the incident's own description is left as it is.
    /// </summary>
    internal sealed class AddToIncidentDialog : VideoOSDialog
    {
        private const int Newest = 200;

        private static readonly Lazy<ControlTemplate> RowTemplate = new Lazy<ControlTemplate>(() => (ControlTemplate)XamlReader.Parse(
            "<ControlTemplate TargetType='RadioButton' xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>" +
            "<Border x:Name='Row' Background='Transparent' BorderBrush='#26808080' BorderThickness='0,0,0,1' Padding='10,0,10,0' MinHeight='38'>" +
            "<ContentPresenter VerticalAlignment='Center'/></Border>" +
            "<ControlTemplate.Triggers>" +
            "<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Row' Property='Background' Value='#1F808080'/></Trigger>" +
            "<Trigger Property='IsChecked' Value='True'><Setter TargetName='Row' Property='Background' Value='#663C9FE6'/></Trigger>" +
            "<Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='Row' Property='BorderBrush' Value='#90CDFB'/></Trigger>" +
            "</ControlTemplate.Triggers></ControlTemplate>"));

        private static readonly double[] Columns = { 64, 140, 110, 150 };

        private readonly IReadOnlyList<SelectedRow> _rows;
        private readonly bool _events;
        private readonly VideoOSTextBoxSmall _find;
        private readonly StackPanel _list = new StackPanel();
        private readonly ClipEditor _clips;
        private readonly VideoOSCheckBoxMedium _comment;
        private readonly VideoOSTextBlockBodyMedium _problem = IncidentText.ProblemText();
        private readonly VideoOSDialogActionButtonPrimary _add;
        private readonly VideoOSDialogActionButtonSecondary _cancel;
        private IReadOnlyList<IncidentManagerAccess.Listed>? _incidents;
        private IncidentManagerAccess.Listed? _picked;

        public AddToIncidentDialog(IReadOnlyList<SelectedRow> rows, bool events)
        {
            _rows = rows;
            _events = events;
            Title = "Add to Incident";
            Width = 760;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;

            _find = new VideoOSTextBoxSmall { PlaceholderText = "Find by Number or Text", Width = 230 };
            System.Windows.Automation.AutomationProperties.SetName(_find, "Find an Incident");
            _find.TextChanged += (s, e) => ShowIncidents();
            var top = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(_find, Dock.Right);
            top.Children.Add(_find);
            top.Children.Add(new VideoOSTextBlockBodyMedium { Text = "Add " + IncidentText.Selection(rows.Count, events) + " selected in the list to an incident.", Opacity = 0.8, VerticalAlignment = VerticalAlignment.Center });

            var header = Cells(new VideoOSTextBlockLabel { Text = "No." }, new VideoOSTextBlockLabel { Text = "Type" }, new VideoOSTextBlockLabel { Text = "Status" },
                new VideoOSTextBlockLabel { Text = "Started" }, new VideoOSTextBlockLabel { Text = "Description" });
            header.Margin = new Thickness(10, 6, 10, 6);

            var table = new StackPanel();
            table.Children.Add(header);
            table.Children.Add(new ScrollViewer { Content = _list, Height = 230, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

            _clips = new ClipEditor(rows, () => this);
            _clips.Changed += () => IncidentText.Show(_problem, _clips.Problem);
            _comment = new VideoOSCheckBoxMedium { Content = "Add the " + (events ? "Event" : "Alarm") + " Details as a Comment", IsChecked = true, Margin = new Thickness(0, 12, 0, 0) };

            var form = new StackPanel { Margin = new Thickness(24, 16, 24, 12) };
            form.Children.Add(top);
            form.Children.Add(new Border
            {
                BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x80, 0x8A, 0x90, 0x94)),
                Margin = new Thickness(0, 10, 0, 0),
                Child = table,
            });
            form.Children.Add(_clips.View);
            form.Children.Add(_comment);
            form.Children.Add(_problem);
            Content = form;

            _cancel = new VideoOSDialogActionButtonSecondary { Text = "Cancel" };
            _cancel.Click += (s, e) => Close();
            _add = new VideoOSDialogActionButtonPrimary { Text = "Add to Incident", ActivateOnSubmit = true, IsEnabled = false };
            _add.Click += async (s, e) => await AddAsync();
            DialogActions.Add(_cancel);
            DialogActions.Add(_add);

            Note("Loading incidents…");
            Loaded += async (s, e) =>
            {
                _find.Focus();
                try
                {
                    _incidents = await Task.Run(() => IncidentManagerAccess.Recent(Newest));
                    ShowIncidents();
                }
                catch (Exception ex)
                {
                    PluginLog.ErrorOnce(nameof(AddToIncidentDialog), "list", ex);
                    Note("Could not list Incident Manager's incidents: " + ex.Message);
                }
            };
        }

        private void ShowIncidents()
        {
            if (_incidents == null) return;
            if (_incidents.Count == 0)
            {
                Note("There are no incidents yet. Use Create Incident instead.");
                return;
            }

            DateTime now = DateTime.Now;
            var shown = _incidents.Where(i => i.Choice.Matches(_find.Text)).ToList();
            _list.Children.Clear();
            if (shown.Count == 0)
            {
                Note("No incident matches \"" + _find.Text.Trim() + "\".");
            }

            foreach (IncidentManagerAccess.Listed incident in shown)
            {
                IncidentChoice c = incident.Choice;
                var row = new RadioButton
                {
                    Template = RowTemplate.Value,
                    GroupName = "Incidents",
                    IsChecked = ReferenceEquals(incident, _picked),
                    Content = Cells(
                        new VideoOSTextBlockBodyMedium { Text = c.Id.ToString(CultureInfo.CurrentCulture), FontWeight = FontWeights.SemiBold },
                        new VideoOSTextBlockBodyMedium { Text = c.Type.Length > 0 ? c.Type : "—" },
                        new VideoOSTextBlockBodyMedium { Text = c.Status.Length > 0 ? c.Status : "—" },
                        new VideoOSTextBlockBodyMedium { Text = IncidentChoice.When(c.StartedLocal, now, CultureInfo.CurrentCulture) },
                        new VideoOSTextBlockBodyMedium { Text = c.FirstLine, ToolTip = c.Description.Length > 0 ? c.Description : null }),
                };
                System.Windows.Automation.AutomationProperties.SetName(row, "Incident " + c.Id + (c.Type.Length > 0 ? ", " + c.Type : string.Empty) + (c.FirstLine.Length > 0 ? ", " + c.FirstLine : string.Empty));
                row.Checked += (s, e) =>
                {
                    _picked = incident;
                    _add.IsEnabled = true;
                };
                _list.Children.Add(row);
            }

            if (_picked != null && !shown.Contains(_picked))
            {
                _picked = null;
                _add.IsEnabled = false;
            }
        }

        /// <summary>The five columns of a row (or of the header): fixed widths, description fills.</summary>
        private static Grid Cells(params TextBlock[] cells)
        {
            var grid = new Grid();
            foreach (double width in Columns) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (int i = 0; i < cells.Length; i++)
            {
                cells[i].TextTrimming = TextTrimming.CharacterEllipsis;
                cells[i].VerticalAlignment = VerticalAlignment.Center;
                cells[i].Margin = new Thickness(0, 0, 10, 0);
                Grid.SetColumn(cells[i], i);
                grid.Children.Add(cells[i]);
            }

            return grid;
        }

        private void Note(string text)
        {
            _list.Children.Clear();
            _list.Children.Add(new VideoOSTextBlockBodyMedium { Text = text, Opacity = 0.75, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(10, 12, 10, 12) });
        }

        private async Task AddAsync()
        {
            IncidentManagerAccess.Listed? picked = _picked;
            if (picked == null) return;
            if (_clips.Problem != null)
            {
                IncidentText.Show(_problem, _clips.Problem);
                return;
            }

            IncidentText.Show(_problem, null);
            _add.IsEnabled = false;
            _cancel.IsEnabled = false;
            _add.Text = "Adding…";
            IReadOnlyList<Clip> clips = _clips.Clips;
            bool comment = _comment.IsChecked == true;
            string lines = IncidentText.Lines(_rows);
            try
            {
                var (added, refused, commented) = await Task.Run(() =>
                {
                    var (count, why) = IncidentText.AddClips(picked.Dto, clips);
                    string? commentRefused = null;
                    if (comment)
                    {
                        try { IncidentManagerAccess.AddComment(picked.Dto, lines); }
                        catch (Exception ex) { commentRefused = ex.Message; PluginLog.Error(nameof(AddToIncidentDialog), ex); }
                    }

                    return (count, why ?? commentRefused, comment && commentRefused == null);
                });

                long id = picked.Choice.Id;
                PluginLog.Info(nameof(AddToIncidentDialog), "Added " + added + " of " + clips.Count + " clip(s)" + (commented ? " and a comment" : string.Empty) + " to incident " + id + " from " + _rows.Count + (_events ? " event(s)." : " alarm(s)."));
                if (added == 0 && !commented && (clips.Count > 0 || comment))
                {
                    throw new InvalidOperationException(refused ?? "Incident Manager refused it.");
                }

                string what = IncidentText.Clips(added) + (commented ? " and a comment" : string.Empty);
                Notice.Show(refused == null ? "Added " + what + " to incident " + id + "." : "Added " + what + " to incident " + id + ", but not everything: " + refused, refused != null);
                AlarmNotes.Add(_rows, AlarmNoteText.AddedToIncident(id, added));
                Close();
            }
            catch (Exception ex)
            {
                PluginLog.Error(nameof(AddToIncidentDialog), ex);
                _add.IsEnabled = true;
                _cancel.IsEnabled = true;
                _add.Text = "Add to Incident";
                IncidentText.Show(_problem, "Nothing was added: " + ex.Message);
            }
        }
    }
}
