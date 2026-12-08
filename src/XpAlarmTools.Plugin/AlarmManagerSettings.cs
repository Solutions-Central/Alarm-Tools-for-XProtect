using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using VideoOS.Platform;
using VideoOS.Platform.Client;

namespace XpAlarmTools.Plugin
{
    /// <summary>
    /// Puts Alarm Tools' settings under XProtect's own on Settings › Alarm Manager, instead of a page of their own.
    ///
    /// NOT A SUPPORTED XPROTECT API. XProtect's alarm plugin makes a new Alarm Manager page each time Settings
    /// opens, and Settings wraps every plugin page in a PlatformSettingsPanel that keeps the page and asks it to
    /// save when the operator leaves the page or closes Settings (a refusal shows XProtect's "could not save,
    /// continue?" message).
    ///   1. As Settings opens (its window is looked for twice a second), the PlatformSettingsPanel holding the
    ///      Alarm Manager page is pointed at a <see cref="CombinedAlarmSettings"/>, which builds the page as
    ///      XProtect's settings with Alarm Tools' under them (one scroll for both) and saves XProtect's settings
    ///      and then Alarm Tools'.
    ///   2. Should the page appear without that (opened faster than the look, or Settings built differently),
    ///      its first layout joins it then, through the same holder when found, else saving when the page closes.
    /// The page's Loaded event cannot be used: WPF only sends Loaded to elements with a handler of their own,
    /// and a class handler does not count. If joining fails, or the Alarm Manager page is not offered (no alarm
    /// licence), Alarm Tools keeps its own "Alarm Tools" page.
    /// </summary>
    internal static class AlarmManagerSettings
    {
        private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly ConditionalWeakTable<UserControl, SettingsPanel> Joined = new ConditionalWeakTable<UserControl, SettingsPanel>();
        private static readonly ConditionalWeakTable<Window, object> SeenWindows = new ConditionalWeakTable<Window, object>();
        private static Type? _pageType;
        private static bool _registered;
        private static bool _active;
        private static bool _failed;
        private static System.Windows.Threading.DispatcherTimer? _look;

        /// <summary>Smart Client, UI thread.</summary>
        public static void Start()
        {
            _active = true;
            _pageType = FindType(XProtectAlarms.SettingsPageControlType);
            if (_pageType != null) Register();
            else AppDomain.CurrentDomain.AssemblyLoad += OnAssemblyLoad;

            _look = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _look.Tick += (s, e) => LookForSettings();
            _look.Start();
        }

        /// <summary>WPF class handlers cannot be removed; once stopped, they do nothing.</summary>
        public static void Stop()
        {
            _active = false;
            _look?.Stop();
            _look = null;
            AppDomain.CurrentDomain.AssemblyLoad -= OnAssemblyLoad;
        }

        /// <summary>A Settings window that opened since the last look: its Alarm Manager page holder gets the combined page.</summary>
        private static void LookForSettings()
        {
            if (!_active || _failed) return;
            try
            {
                WindowCollection? windows = Application.Current?.Windows;
                if (windows == null) return;
                foreach (Window window in windows)
                {
                    if (SeenWindows.TryGetValue(window, out _) || window.DataContext?.GetType().FullName != XProtectAlarms.SettingsViewModelType) continue;
                    SeenWindows.Add(window, new object());
                    Prepare(window.DataContext);
                }
            }
            catch (Exception ex)
            {
                PluginLog.ErrorOnce(nameof(AlarmManagerSettings), "look", ex);
            }
        }

        private static void Prepare(object model)
        {
            if (!(model.GetType().GetProperty(XProtectAlarms.SettingsComponentsProperty, AnyInstance)?.GetValue(model) is IEnumerable components))
            {
                PluginLog.InfoOnce(nameof(AlarmManagerSettings), "no-components", "Settings has no page list where expected; Alarm Tools' settings join the Alarm Manager page when it is shown.");
                return;
            }

            foreach (object component in components)
            {
                if (component?.GetType().FullName != XProtectAlarms.SettingsHostType) continue;
                FieldInfo? pluginField = component.GetType().GetField(XProtectAlarms.SettingsHostPluginField, AnyInstance);
                if (!(pluginField?.GetValue(component) is SettingsPanelPlugin plugin) || plugin is CombinedAlarmSettings || plugin.Id != XProtectAlarms.AlarmSettingsPageId) continue;

                var combined = new CombinedAlarmSettings(plugin);
                pluginField.SetValue(component, combined);
                if (component.GetType().GetField(XProtectAlarms.SettingsHostControlField, AnyInstance)?.GetValue(component) is UserControl shown)
                {
                    try { combined.Adopt(shown); }
                    catch (Exception ex) { Failed(ex); }
                }

                PluginLog.InfoOnce(nameof(AlarmManagerSettings), "prepared", "Settings opened: its Alarm Manager page now shows Alarm Tools' settings under XProtect's and saves both.");
                return;
            }

            PluginLog.InfoOnce(nameof(AlarmManagerSettings), "no-page", "Settings opened without an Alarm Manager page.");
        }

        /// <summary>
        /// True when Alarm Tools' settings will appear on the Alarm Manager page, so its own page is left out of
        /// Settings. Asked each time Settings opens.
        /// </summary>
        public static bool OnAlarmManagerPage
        {
            get
            {
                if (!_active || !_registered || _failed) return false;
                try
                {
                    // The same test XProtect's alarm plugin makes (its page needs the alarm licence).
                    PluginDefinition? alarms = EnvironmentManager.Instance.AllPluginDefinitions?
                        .FirstOrDefault(d => d?.GetType().FullName == XProtectAlarms.AlarmPluginDefinitionType);
                    return alarms?.SettingsPanelPlugins?.Any(p => p != null && p.Id == XProtectAlarms.AlarmSettingsPageId) == true;
                }
                catch (Exception ex)
                {
                    PluginLog.ErrorOnce(nameof(AlarmManagerSettings), "listed", ex);
                    return false;
                }
            }
        }

        /// <summary>Wraps the Alarm Manager page's content with Alarm Tools' settings under it. Throws when it cannot.</summary>
        internal static void Join(UserControl page, SettingsPanel ours)
        {
            if (Joined.TryGetValue(page, out _)) return;
            if (!(page.Content is UIElement theirs)) throw new InvalidOperationException("The Alarm Manager page has no content where expected (" + (page.Content?.GetType().Name ?? "none") + ").");

            FrameworkElement mine = ours.BuildPage();
            var both = new StackPanel();
            page.Content = null;
            both.Children.Add(theirs);
            both.Children.Add(mine);
            page.Content = new ScrollViewer
            {
                Content = both,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Focusable = false,
            };
            Joined.Add(page, ours);
        }

        /// <summary>Joining failed: from the next time Settings opens, Alarm Tools has its own page again.</summary>
        internal static void Failed(Exception ex)
        {
            _failed = true;
            PluginLog.Error(nameof(AlarmManagerSettings), ex);
            Notice.Show("Alarm Tools could not add its settings to the Alarm Manager page. Close and reopen Settings to find them on a page called Alarm Tools.", true);
        }

        private static void OnAssemblyLoad(object? sender, AssemblyLoadEventArgs args)
        {
            try
            {
                Type? type = args.LoadedAssembly.GetType(XProtectAlarms.SettingsPageControlType, false);
                if (type == null) return;
                AppDomain.CurrentDomain.AssemblyLoad -= OnAssemblyLoad;
                _pageType = type;
                Register();
            }
            catch (Exception ex)
            {
                PluginLog.ErrorOnce(nameof(AlarmManagerSettings), "assembly", ex);
            }
        }

        private static void Register()
        {
            if (_registered || _pageType == null) return;

            // SizeChanged is raised for every element at its first layout (unlike Loaded, see above).
            EventManager.RegisterClassHandler(_pageType, FrameworkElement.SizeChangedEvent, new SizeChangedEventHandler(OnPageSized));
            _registered = true;
            PluginLog.InfoOnce(nameof(AlarmManagerSettings), "registered", "Alarm Tools' settings will be shown on Settings › Alarm Manager.");
        }

        /// <summary>The page is being laid out; join it right after this layout pass if nothing did yet.</summary>
        private static void OnPageSized(object sender, SizeChangedEventArgs e)
        {
            if (!_active || !(sender is UserControl page) || Joined.TryGetValue(page, out _)) return;
            page.Dispatcher.BeginInvoke(new Action(() => JoinShown(page)), System.Windows.Threading.DispatcherPriority.Normal);
        }

        private static void JoinShown(UserControl page)
        {
            if (!_active || Joined.TryGetValue(page, out _)) return;
            try
            {
                object? host = FindHost(page);
                FieldInfo? pluginField = host?.GetType().GetField(XProtectAlarms.SettingsHostPluginField, AnyInstance);
                if (host != null && pluginField?.GetValue(host) is SettingsPanelPlugin xprotect && !(xprotect is CombinedAlarmSettings))
                {
                    // Holder first: should showing the settings then fail, saving still saves XProtect's page.
                    var combined = new CombinedAlarmSettings(xprotect);
                    pluginField.SetValue(host, combined);
                    combined.Adopt(page);
                    PluginLog.InfoOnce(nameof(AlarmManagerSettings), "joined", "Alarm Tools' settings shown on Settings › Alarm Manager; saved with XProtect's.");
                    return;
                }

                // Settings is built differently in this version: show them anyway and save when the page closes.
                var ours = new SettingsPanel(embedded: true);
                Join(page, ours);
                page.Unloaded += (s, args) =>
                {
                    if (!ours.TrySaveChanges(out string error)) Notice.Show("Alarm Tools settings were not saved: " + error, true);
                };
                PluginLog.InfoOnce(nameof(AlarmManagerSettings), "joined-alone", "Alarm Tools' settings shown on Settings › Alarm Manager; Settings' page holder was not found, so they are saved when the page closes.");
            }
            catch (Exception ex)
            {
                Failed(ex);
            }
        }

        /// <summary>Settings' PlatformSettingsPanel holding this page: the Settings window's Components, the one whose control it is.</summary>
        private static object? FindHost(UserControl page)
        {
            object? model = Window.GetWindow(page)?.DataContext;
            if (!(model?.GetType().GetProperty(XProtectAlarms.SettingsComponentsProperty, AnyInstance)?.GetValue(model) is IEnumerable components)) return null;
            foreach (object component in components)
            {
                if (component?.GetType().FullName != XProtectAlarms.SettingsHostType) continue;
                if (ReferenceEquals(component.GetType().GetField(XProtectAlarms.SettingsHostControlField, AnyInstance)?.GetValue(component), page)) return component;
            }

            return null;
        }

        private static Type? FindType(string fullName)
        {
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    Type? type = assembly.GetType(fullName, false);
                    if (type != null) return type;
                }
                catch
                {
                    // Dynamic or half-loaded assemblies: skip.
                }
            }

            return null;
        }
    }

    /// <summary>
    /// Settings › Alarm Manager as XProtect's page plus Alarm Tools' settings under it: everything is XProtect's
    /// page's (title, help, its own settings), and saving saves both.
    /// </summary>
    internal sealed class CombinedAlarmSettings : SettingsPanelPlugin
    {
        private readonly SettingsPanelPlugin _xprotect;
        private SettingsPanel _ours = new SettingsPanel(embedded: true);

        public CombinedAlarmSettings(SettingsPanelPlugin xprotect)
        {
            _xprotect = xprotect;
        }

        public override Guid Id => _xprotect.Id;

        public override string Title => _xprotect.Title;

        /// <summary>Settings already started XProtect's page when it made the page holder.</summary>
        public override void Init()
        {
        }

        public override void Close()
        {
            _xprotect.Close();
            _ours.Close();
        }

        /// <summary>The control XProtect's page already made (the first time the page was shown).</summary>
        public void Adopt(UserControl page) => AlarmManagerSettings.Join(page, _ours);

        public override UserControl GenerateUserControl()
        {
            UserControl page = _xprotect.GenerateUserControl();
            _ours = new SettingsPanel(embedded: true);
            try
            {
                AlarmManagerSettings.Join(page, _ours);
            }
            catch (Exception ex)
            {
                AlarmManagerSettings.Failed(ex);
            }

            return page;
        }

        public override void CloseUserControl()
        {
            _xprotect.CloseUserControl();
            _ours.CloseUserControl();
        }

        public override bool TrySaveChanges(out string errorMessage)
        {
            bool theirs = _xprotect.TrySaveChanges(out string theirError);
            bool ours = _ours.TrySaveChanges(out string ourError);
            errorMessage = !theirs ? theirError : !ours ? "Alarm Tools: " + ourError : string.Empty;
            return theirs && ours;
        }

        public override bool ShowHelp() => _xprotect.ShowHelp();
    }
}
