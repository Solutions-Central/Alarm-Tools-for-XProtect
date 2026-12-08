using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using VideoOS.Platform;
using VideoOS.Platform.UI;
using VideoOS.Platform.UI.Controls;
using XpAlarmTools.Core;

namespace XpAlarmTools.Plugin
{
    /// <summary>
    /// "Create Evidence Lock", built from the Smart Client's own controls (MIP SDK VideoOS.Platform.UI.Controls), so
    /// it looks and behaves like XProtect's dialogs. Header, description, start and end, the cameras (add any with
    /// XProtect's camera picker, remove any), related microphones and speakers, how long to keep it, and optionally a
    /// video restriction over the same cameras and time. Opens filled in from the selected alarms or events.
    /// </summary>
    internal sealed class EvidenceLockDialog : VideoOSDialog
    {
        private readonly VideoOSTextBoxMedium _header;
        private readonly VideoOSTextBoxMedium _description;
        private readonly VideoOSTextBoxMedium _from;
        private readonly VideoOSTextBoxMedium _to;
        private readonly StackPanel _cameraRows = new StackPanel();
        private readonly List<Item> _cameras = new List<Item>();
        private readonly VideoOSCheckBoxMedium _related;
        private readonly VideoOSCheckBoxMedium _restrict;
        private readonly ComboBox _keep;
        private readonly VideoOSTextBoxMedium _until;
        private readonly VideoOSTextBlockBodyMedium _problem;
        private readonly VideoOSDialogActionButtonPrimary _create;
        private readonly VideoOSDialogActionButtonSecondary _cancel;
        private readonly DateTime _tagUtc;
        private readonly IReadOnlyList<SelectedRow> _rows;

        public EvidenceLockDialog(IReadOnlyList<SelectedRow> rows, bool events)
        {
            _rows = rows;
            Title = "Create Evidence Lock";
            Width = 600;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;

            ExportWindow window = ToolSettings.Load();
            var (fromUtc, toUtc) = EvidenceLockPlan.Interval(rows.Select(r => r.TimeUtc), window);
            _tagUtc = rows.Min(r => r.TimeUtc);

            _header = new VideoOSTextBoxMedium { Text = EvidenceLockPlan.Header(rows.Select(r => r.Name).ToList(), events), MaxLength = EvidenceLockPlan.MaxHeaderLength };
            _description = new VideoOSTextBoxMedium
            {
                Text = string.Join(Environment.NewLine, rows.OrderBy(r => r.TimeUtc).Select(r => EvidenceLockPlan.DescriptionLine(r.TimeUtc.ToLocalTime(), r.Name, r.Source))),
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                Height = 80,
                VerticalContentAlignment = VerticalAlignment.Top,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            };
            _from = new VideoOSTextBoxMedium { Text = Show(fromUtc), Width = 250 };
            _to = new VideoOSTextBoxMedium { Text = Show(toUtc), Width = 250 };

            foreach (Guid id in rows.SelectMany(r => r.Cameras).Distinct())
            {
                Item? camera = CameraItem(id);
                if (camera != null) _cameras.Add(camera);
            }

            var addCameras = new VideoOSButtonSecondarySmall { Content = "Add Cameras…", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
            addCameras.Click += (s, e) => ChooseCameras();

            _related = new VideoOSCheckBoxMedium { Content = "Include Related Microphones and Speakers", IsChecked = true, Margin = new Thickness(0, 12, 0, 0) };
            _restrict = new VideoOSCheckBoxMedium { Content = "Also Restrict This Video", IsChecked = false, Margin = new Thickness(0, 6, 0, 0) };
            var restrictHelp = new VideoOSTextBlockBodySmall
            {
                Text = "Restricted video can only be viewed by roles allowed to see restricted recordings. It uses the same cameras, start, end, header and description.",
                TextWrapping = TextWrapping.Wrap,
                Opacity = 0.75,
                Margin = new Thickness(28, 2, 0, 0),
            };

            _keep = DarkStyles.ComboBox(RetentionChoice.All, RetentionChoice.Default, 180);
            _until = new VideoOSTextBoxMedium { Text = DateTime.Today.AddMonths(1).ToString("d", CultureInfo.CurrentCulture), Width = 140, Margin = new Thickness(12, 0, 0, 0), Visibility = Visibility.Collapsed };
            _keep.SelectionChanged += (s, e) => _until.Visibility = (_keep.SelectedItem as RetentionChoice)?.IsUntilDate == true ? Visibility.Visible : Visibility.Collapsed;

            _problem = new VideoOSTextBlockBodyMedium
            {
                Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x5C, 0x61)),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 12, 0, 0),
                Visibility = Visibility.Collapsed,
            };

            var form = new StackPanel { Margin = new Thickness(24, 16, 24, 12) };
            form.Children.Add(Caption("Header"));
            form.Children.Add(_header);
            form.Children.Add(Caption("Description"));
            form.Children.Add(_description);
            form.Children.Add(Row(Labelled("Start", _from), Labelled("End", _to)));
            form.Children.Add(Caption("Cameras"));
            form.Children.Add(new Border
            {
                BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x80, 0x8A, 0x90, 0x94)),
                Padding = new Thickness(10, 4, 4, 4),
                Child = new ScrollViewer { Content = _cameraRows, MaxHeight = 150, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            });
            form.Children.Add(addCameras);
            form.Children.Add(_related);
            form.Children.Add(_restrict);
            form.Children.Add(restrictHelp);
            form.Children.Add(Caption("Keep Evidence Lock For"));
            form.Children.Add(Row(_keep, _until));
            form.Children.Add(new VideoOSTextBlockBodySmall
            {
                Text = "Your role's evidence lock profile decides which of these you may choose.",
                Opacity = 0.75,
                Margin = new Thickness(0, 6, 0, 0),
            });
            form.Children.Add(_problem);
            Content = form;

            _cancel = new VideoOSDialogActionButtonSecondary { Text = "Cancel" };
            _cancel.Click += (s, e) => Close();
            _create = new VideoOSDialogActionButtonPrimary { Text = "Create Evidence Lock", ActivateOnSubmit = true };
            _create.Click += async (s, e) => await CreateAsync();
            DialogActions.Add(_cancel);
            DialogActions.Add(_create);

            ShowCameras();
            Loaded += async (s, e) =>
            {
                _header.Focus();
                _header.SelectAll();

                // "Keep For" offers what the system's evidence lock profiles allow, once they are read.
                IReadOnlyList<RetentionChoice> offered = await Task.Run(() => EvidenceLocker.ReadProfileChoices());
                if (offered.Count == 0) return;
                string? was = (_keep.SelectedItem as RetentionChoice)?.Label;
                _keep.ItemsSource = offered;
                _keep.SelectedItem = offered.FirstOrDefault(c => c.Label == was) ?? offered.FirstOrDefault(c => c.Label == RetentionChoice.Default.Label) ?? offered[0];
            };
        }

        /// <summary>XProtect's own camera picker, with the cameras already chosen ticked.</summary>
        private void ChooseCameras()
        {
            try
            {
                var picker = new ItemPickerWpfWindow
                {
                    Items = Configuration.Instance.GetItemsByKind(Kind.Camera),
                    KindsFilter = new List<Guid> { Kind.Camera },
                    SelectionMode = SelectionModeOptions.MultiSelect,
                    SelectedItems = _cameras.ToList(),
                    SearchEnabled = true,
                    Header = "Choose Cameras",
                    Description = "Choose the cameras to lock.",
                    AcceptButtonText = "Use These Cameras",
                    CancelButtonText = "Cancel",
                    Owner = this,
                };
                if (picker.ShowDialog() != true) return;
                _cameras.Clear();
                foreach (Item item in picker.SelectedItems ?? Enumerable.Empty<Item>())
                {
                    if (item?.FQID?.Kind == Kind.Camera && !_cameras.Any(c => c.FQID.ObjectId == item.FQID.ObjectId)) _cameras.Add(item);
                }

                ShowCameras();
            }
            catch (Exception ex)
            {
                PluginLog.Error(nameof(EvidenceLockDialog), ex);
                ShowProblems(new[] { "Could not open the camera picker: " + ex.Message });
            }
        }

        private void ShowCameras()
        {
            _cameraRows.Children.Clear();
            if (_cameras.Count == 0)
            {
                _cameraRows.Children.Add(new VideoOSTextBlockBodyMedium { Text = "No cameras. Use Add Cameras to choose some.", Opacity = 0.75, Margin = new Thickness(0, 6, 0, 6) });
                return;
            }

            foreach (Item camera in _cameras.ToList())
            {
                var row = new DockPanel { Margin = new Thickness(0, 1, 0, 1) };
                var remove = new VideoOSButtonTransparentSmall { Content = "×", ToolTip = "Remove " + camera.Name, Padding = new Thickness(8, 0, 8, 0) };
                AutomationRemoveName(remove, camera.Name);
                remove.Click += (s, e) =>
                {
                    _cameras.Remove(camera);
                    ShowCameras();
                };
                DockPanel.SetDock(remove, Dock.Right);
                row.Children.Add(remove);
                row.Children.Add(new VideoOSTextBlockBodyMedium { Text = camera.Name, VerticalAlignment = VerticalAlignment.Center });
                _cameraRows.Children.Add(row);
            }
        }

        private async Task CreateAsync()
        {
            ShowProblems(Array.Empty<string>());
            if (!TryBuild(out EvidenceLockRequest? request, out IReadOnlyList<string> problems) || request == null)
            {
                ShowProblems(problems);
                return;
            }

            _create.IsEnabled = false;
            _cancel.IsEnabled = false;
            _create.Text = "Creating…";
            EvidenceLocker.Result result = await Task.Run(() => EvidenceLocker.Create(request));
            if (result.Created)
            {
                Notice.Show(result.Summary, result.Warning);
                AlarmNotes.Add(_rows, AlarmNoteText.EvidenceLock(result.Summary, request.Keep, request.UntilUtc?.ToLocalTime(), CultureInfo.CurrentCulture));
                Close();
                return;
            }

            _create.IsEnabled = true;
            _cancel.IsEnabled = true;
            _create.Text = "Create Evidence Lock";
            ShowProblems(new[] { result.Message });
        }

        private bool TryBuild(out EvidenceLockRequest? request, out IReadOnlyList<string> problems)
        {
            request = null;
            var errors = new List<string>();
            DateTime? from = Read(_from.Text);
            DateTime? to = Read(_to.Text);
            if (from == null) errors.Add("Enter the start as a date and time, for example " + Show(DateTime.UtcNow) + ".");
            if (to == null) errors.Add("Enter the end as a date and time, for example " + Show(DateTime.UtcNow) + ".");
            var keep = _keep.SelectedItem as RetentionChoice;
            DateTime? untilUtc = null;
            if (keep?.IsUntilDate == true)
            {
                DateTime? day = Read(_until.Text);
                if (day == null) errors.Add("Enter the date to keep it until, for example " + DateTime.Today.AddMonths(1).ToString("d", CultureInfo.CurrentCulture) + ".");
                else untilUtc = day.Value.ToLocalTime().Date.AddDays(1).AddSeconds(-1).ToUniversalTime();
            }

            if (from != null && to != null && (keep?.IsUntilDate != true || untilUtc != null))
            {
                errors.AddRange(EvidenceLockPlan.Problems(_header.Text, from.Value, to.Value, _cameras.Count, keep, untilUtc, DateTime.UtcNow));
            }

            problems = errors;
            if (errors.Count > 0 || from == null || to == null || keep == null) return false;
            request = new EvidenceLockRequest
            {
                Header = _header.Text.Trim(),
                Description = _description.Text.Trim(),
                FromUtc = from.Value,
                ToUtc = to.Value,
                TagUtc = _tagUtc < from.Value || _tagUtc > to.Value ? from.Value : _tagUtc,
                Cameras = _cameras.Select(c => c.FQID.ObjectId).ToList(),
                IncludeRelated = _related.IsChecked == true,
                Restrict = _restrict.IsChecked == true,
                Keep = keep,
                UntilUtc = untilUtc,
            };
            return true;
        }

        private static Item? CameraItem(Guid id)
        {
            try { return Configuration.Instance.GetItem(id, Kind.Camera); }
            catch { return null; }
        }

        private static void AutomationRemoveName(DependencyObject element, string name) =>
            System.Windows.Automation.AutomationProperties.SetName(element, "Remove " + name);

        /// <summary>A local date and time as the operator reads it, e.g. "11/20/2026 6:31:28 AM".</summary>
        private static string Show(DateTime utc) => utc.ToLocalTime().ToString("G", CultureInfo.CurrentCulture);

        /// <summary>A typed local date (and time), as UTC; null when it cannot be read.</summary>
        private static DateTime? Read(string text) =>
            DateTime.TryParse((text ?? string.Empty).Trim(), CultureInfo.CurrentCulture, DateTimeStyles.AssumeLocal, out DateTime local)
                ? local.ToUniversalTime()
                : (DateTime?)null;

        private void ShowProblems(IReadOnlyList<string> problems)
        {
            _problem.Text = string.Join(Environment.NewLine, problems);
            _problem.Visibility = problems.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private static VideoOSTextBlockLabel Caption(string text) => new VideoOSTextBlockLabel { Text = text, Margin = new Thickness(0, 14, 0, 4) };

        private static StackPanel Labelled(string caption, FrameworkElement field)
        {
            var panel = new StackPanel();
            panel.Children.Add(Caption(caption));
            panel.Children.Add(field);
            return panel;
        }

        private static StackPanel Row(params FrameworkElement[] parts)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            for (int i = 0; i < parts.Length; i++)
            {
                if (i > 0 && parts[i].Margin.Left == 0) parts[i].Margin = new Thickness(16, 0, 0, 0);
                row.Children.Add(parts[i]);
            }

            return row;
        }
    }
}
