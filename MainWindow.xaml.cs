using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Donutz_VR_HUD.Capture;
using Donutz_VR_HUD.Input;
using Donutz_VR_HUD.Models;
using Donutz_VR_HUD.OpenXR;
using Donutz_VR_HUD.Services;
using Donutz_VR_HUD.Settings;
using Donutz_VR_HUD.Sources;
using Donutz_VR_HUD.Views;

namespace Donutz_VR_HUD
{
    /// <summary>Whether keyboard edit-mode currently moves the panel in space or rotates it.</summary>
    public enum PanelEditAxisMode
    {
        Move,
        Rotate,
        Scale,
        // Helmet visor only: A/D picks a look setting, W/S changes it.
        Settings
    }

    /// <summary>Helmet visor setting changed by the VR thumbstick up/down (cycled with left/right).</summary>
    public enum VisorVrSetting
    {
        Size,
        OffsetY,
        OffsetZ,
        OffsetX,
        SunOpacity,
        TintOpacity,
        StripHeight,
        StripCurve,
        Scratches,
        Dirt,
        Bubbles,
        Seed
    }

    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window
    {
        private const int MaxPanels = 5;

        private readonly Dictionary<Guid, IOverlaySource> _panelSources = new();
        private readonly ResetButtonBinding _resetButtonBinding = new();
        private readonly ResetButtonBinding _visorToggleBinding = new();
        private readonly PanelNudgeController _panelNudgeController = new();
        private readonly DispatcherTimer _nativeLogTimer = new() { Interval = TimeSpan.FromSeconds(1) };
        private readonly DispatcherTimer _autoProfileTimer = new() { Interval = TimeSpan.FromSeconds(3) };
        private readonly DispatcherTimer _cockpitTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
        private readonly IRacingCockpitMonitor _cockpitMonitor = new();
        private long _nativeLogLastLength = -1;
        private OverlayIpcClient? _ipcClient;
        internal OverlayIpcClient? FrameTimingClient => _ipcClient;
        private SimHubLedReceiver? _ledReceiver;
        private readonly object _ledForwardLock = new();
        private readonly DispatcherTimer _ledStatusTimer = new() { Interval = TimeSpan.FromSeconds(1) };
        private string? _ledReceiverError;
        private string? _simHubDirectory;
        private bool _isLoadingSettings;
        private bool _isApplyingProfile;
        private bool _autoLoadProfiles;
        private bool _autoSaveProfileOnSimExit;
        private bool _wasSimRunning;
        private bool _autoProfileTickRunning;
        private ProfileIdentity? _activeCarIdentity;
        private bool _closeToTray;
        private bool _isExiting;
        private readonly CancellationTokenSource _updateCheckCancellation = new();
        private System.Windows.Forms.NotifyIcon? _trayIcon;
        private OverlayStatus _overlayStatus = OverlayStatus.Stopped;

        /// <summary>
        /// Visual/logical state shown by the single combined overlay
        /// status/action button (replaces the former separate "Overlay
        /// starten"/"Overlay stoppen" buttons): gray = stopped, yellow =
        /// waiting/connecting, green = active, red = an error occurred.
        /// </summary>
        private enum OverlayStatus
        {
            Stopped,
            Waiting,
            Active,
            Error
        }
        private Guid? _lastAutoLoadedProfileId;
        private static readonly float[] NudgeStepSizes = { 0.001f, 0.01f, 0.05f };
        private int _nudgeStepIndex = 0;

        // Keyboard-driven "edit mode": lets the user nudge the active,
        // unlocked panel with WASD/QE while the app window has focus,
        // switch between moving and rotating with Tab, and hold Shift/Alt
        // for finer/coarser steps, with a live on-screen HUD showing the
        // current panel, mode, step size and key legend.
        private readonly DispatcherTimer _editModeTimer = new() { Interval = TimeSpan.FromMilliseconds(33) };
        private readonly HashSet<Key> _editModePressedKeys = new();
        private bool _isEditModeActive;
        private PanelEditAxisMode _editAxisMode = PanelEditAxisMode.Move;
        private VisorVrSetting _visorVrSetting = VisorVrSetting.Size;

        // The keyboard edit-mode HUD is also shown as an actual head-locked
        // VR overlay panel (not just the desktop window's HUD border), so
        // it's visible while wearing the headset. It's tracked separately
        // from the user-managed Panels collection since it's not something
        // the user configures/saves as part of a profile.
        private static readonly Guid EditModeHudPanelId = Guid.Parse("6f2f6b3a-6e63-4b0a-9a63-1f7f5c9d8a11");
        private HudTextSource? _editModeHudSource;

        // Mirrors the colored panel-list border (red = locked, green =
        // unlocked) as an actual VR overlay quad, placed directly in front
        // of/around the currently active edit-mode panel, so the highlight
        // is visible inside the headset and not just in the desktop UI.
        private static readonly Guid EditModeHighlightPanelId = Guid.Parse("9d6a2e3c-6a8a-4a2d-9e1c-2a5b7c9d0f22");
        private Sources.PanelHighlightSource? _editModeHighlightSource;

        public ObservableCollection<OverlayPanel> Panels { get; } = new();

        private int RegularPanelCount => Panels.Count(p => !p.IsFixed);

        private static OverlayPanel CreateFixedHelmetPanel(PanelSettings? settings = null)
        {
            var panel = settings?.ToPanel() ?? new OverlayPanel();
            panel.IsFixed = true;
            panel.Name = "Helm";
            panel.SourceType = PanelSourceType.Visor;
            panel.HeadLocked = true;
            panel.IsLocked = true;
            return panel;
        }
        public ObservableCollection<HelmetPreset> HelmetLibrary { get; } = new(HelmetStore.Load());
        public ObservableCollection<CapturableWindow> AvailableWindows { get; } = new();
        public ObservableCollection<SimHubClient.SimHubDashboard> SimHubDashboards { get; } = new(SimHubClient.GetLocalDashboards());
        public ObservableCollection<Profile> Profiles { get; } = new();
        public ObservableCollection<string> RunningProcessNames { get; } = new();
        public ObservableCollection<NudgeActionRow> NudgeActionRows { get; } = new();
        public ObservableCollection<ResetBindingRow> ResetBindingRows { get; } = new();
        public ObservableCollection<ResetBindingRow> VisorToggleBindingRows { get; } = new();

        public MainWindow()
        {
            InitializeComponent();
            //Wpf.Ui.Appearance.ApplicationThemeManager.Apply(this);
            // ApplicationThemeManager.Apply(...) is supposed to also flip the
            // window's title bar to dark via DWM, but that didn't actually
            // happen in testing (likely a WPF-UI/Windows-build quirk), so the
            // DWM "immersive dark mode" attribute is now set directly via
            // P/Invoke instead, once the native window handle exists
            // (SourceInitialized, same timing reasoning as before).
            SourceInitialized += (_, _) => ApplyImmersiveDarkTitleBar(this);

            DataContext = this;
            PanelsItemsControl.ItemsSource = Panels;
            ProfilesComboBox.ItemsSource = Profiles;

            var version = Assembly.GetExecutingAssembly().GetName().Version!;
            Title = $"Donutz VR HUD v{version.ToString(3)} (Build {GetBuildTimestamp():yyyy-MM-dd HH:mm:ss})";
            Loaded += async (_, _) => await CheckForUpdatesAsync();

            RefreshWindowList();
            RefreshRunningProcessNames();
            InitializeNudgeActionRows();

            _resetButtonBinding.ButtonPressed += () => Dispatcher.Invoke(() => _ipcClient?.Recenter());
            _resetButtonBinding.Learned += (device, buttonIndex) => Dispatcher.Invoke(() =>
            {
                RefreshResetBindingRows();
                LearnResetButton.IsEnabled = true;
                LearnResetButton.Content = "Assign button…";
                SaveSettings();
            });
            _visorToggleBinding.ButtonPressed += () => Dispatcher.Invoke(ToggleVisor);
            _visorToggleBinding.Learned += (device, buttonIndex) => Dispatcher.Invoke(() =>
            {
                RefreshVisorToggleBindingRows();
                LearnVisorToggleButton.Content = Localization.T("Global.VrReset.Learn");
                SaveSettings();
            });

            _panelNudgeController.ActionHeld += action => Dispatcher.Invoke(() => ApplyNudgeAction(action));
            _panelNudgeController.Learned += (action, device, buttonIndex) => Dispatcher.Invoke(() =>
            {
                var row = NudgeActionRows.FirstOrDefault(r => r.Action == action);
                if (row is not null)
                {
                    row.StatusText = $"\"{device.Name}\", button {buttonIndex}";
                }

                NudgeStatusText.Text = $"{GetNudgeActionLabel(action)} assigned: \"{device.Name}\", button {buttonIndex}.";
                SaveSettings();
            });

            LoadSettings();
            ApplyLocalization();
            LoadProfiles();
            RefreshLayerStatus();
            LoadVerboseLoggingState();
            StartLedReceiver();
            RefreshSimHubBridgeStatus();
            _ledStatusTimer.Tick += (_, _) => RefreshSimHubConnectionStatus();
            _ledStatusTimer.Start();

            _nativeLogTimer.Tick += (_, _) => RefreshNativeLog();
            _nativeLogTimer.Start();
            RefreshNativeLog();

            _autoProfileTimer.Tick += async (_, _) => await AutoProfileTimer_TickAsync();
            _autoProfileTimer.Start();

            _cockpitTimer.Tick += (_, _) => RefreshCockpitVisibility();
            _cockpitTimer.Start();
            _spotterTimer.Tick += (_, _) => RefreshSpotter();
            _spotterTimer.Start();

            _editModeTimer.Tick += (_, _) => EditModeTimer_Tick();
            PreviewKeyDown += MainWindow_PreviewKeyDown;
            PreviewKeyUp += MainWindow_PreviewKeyUp;
            ShowTrayIcon();
        }

        /// <summary>
        /// Applies the static edit-mode HUD labels/legend in the desktop GUI (and
        /// refreshes the dynamic parts, including the VR overlay HUD shown
        /// during panel adjustment).
        /// </summary>
        private void ApplyLocalization()
        {
            EditModeToggleCheckBox.Content = Localization.T("EditMode.ToggleCheckBox");

            EditModeHudTitleText.Text = Localization.T("EditMode.Title");
            EditModeHudPanelLabelText.Text = Localization.T("EditMode.PanelLabel");
            EditModeHudModeLabelText.Text = Localization.T("EditMode.ModeLabel");
            EditModeHudSpeedLabelText.Text = Localization.T("EditMode.SpeedLabel");
            EditModeHudLegendMoveText.Text = Localization.T("EditMode.Legend.Move");
            EditModeHudLegendRollText.Text = Localization.T("EditMode.Legend.RollUpDown");
            EditModeHudLegendTabText.Text = Localization.T("EditMode.Legend.Tab");
            EditModeHudLegendSwitchText.Text = Localization.T("EditMode.Legend.SwitchPanel");
            EditModeHudLegendLockText.Text = Localization.T("EditMode.Legend.Lock");
            EditModeHudLegendSpeedKeysText.Text = Localization.T("EditMode.Legend.SpeedKeys");
            EditModeHudLegendEscText.Text = Localization.T("EditMode.Legend.Esc");

            UpdateEditModeHud();
        }

        private void RefreshNativeLogButton_Click(object sender, RoutedEventArgs e)
        {
            // Force a re-read even if the file size didn't change, in case
            // the user just wants to confirm the file still doesn't exist.
            _nativeLogLastLength = -1;
            RefreshNativeLog();
        }

        /// <summary>
        /// Reads the native layer's current log level from
        /// <see cref="OverlayIpcClient.NativeLayerLogLevelPath"/> (defaults
        /// to Info/unchecked if the file doesn't exist yet) and reflects it
        /// in <c>VerboseLoggingCheckBox</c> without triggering the
        /// Checked/Unchecked handler (which would immediately rewrite the
        /// file).
        /// </summary>
        private void LoadVerboseLoggingState()
        {
            bool isDebug = false;
            try
            {
                if (File.Exists(OverlayIpcClient.NativeLayerLogLevelPath))
                {
                    isDebug = File.ReadAllText(OverlayIpcClient.NativeLayerLogLevelPath).Trim()
                        .Equals("Debug", StringComparison.OrdinalIgnoreCase);
                }
            }
            catch (IOException)
            {
            }

            VerboseLoggingCheckBox.Checked -= VerboseLoggingCheckBox_Changed;
            VerboseLoggingCheckBox.Unchecked -= VerboseLoggingCheckBox_Changed;
            VerboseLoggingCheckBox.IsChecked = isDebug;
            VerboseLoggingCheckBox.Checked += VerboseLoggingCheckBox_Changed;
            VerboseLoggingCheckBox.Unchecked += VerboseLoggingCheckBox_Changed;
        }

        /// <summary>
        /// Writes the selected log level ("Debug" or "Info") to
        /// <see cref="OverlayIpcClient.NativeLayerLogLevelPath"/>, which the
        /// native layer (see NativeLayer/Logging.cpp CurrentLogLevel())
        /// re-reads on every log call. This is the only way to control the
        /// native layer's verbosity from here, since this app does not
        /// launch the host application (e.g. iRacing.exe) itself and thus
        /// cannot set an environment variable for it.
        /// </summary>
        private void VerboseLoggingCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            try
            {
                var path = OverlayIpcClient.NativeLayerLogLevelPath;
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, VerboseLoggingCheckBox.IsChecked == true ? "Debug" : "Info");
            }
            catch (IOException)
            {
            }
        }

        /// <summary>
        /// Polls the native layer's diagnostic log file (see
        /// NativeLayer/Logging.cpp) and mirrors its content into
        /// <see cref="NativeLogTextBox"/>, so the user can see directly in
        /// the app whether iRacing ever loaded/negotiated the native OpenXR
        /// API layer, without having to open the file manually. The file is
        /// opened with FileShare.ReadWrite since the native layer keeps it
        /// open for appending while a host application is running.
        /// </summary>
        private void RefreshNativeLog()
        {
            var path = OverlayIpcClient.NativeLayerLogPath;
            try
            {
                if (!File.Exists(path))
                {
                    if (_nativeLogLastLength != 0)
                    {
                        NativeLogTextBox.Text = $"(file does not exist: {path})";
                        _nativeLogLastLength = 0;
                    }
                    return;
                }

                var info = new FileInfo(path);
                if (info.Length == _nativeLogLastLength)
                {
                    return;
                }

                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var reader = new StreamReader(stream);
                NativeLogTextBox.Text = reader.ReadToEnd();
                NativeLogTextBox.CaretIndex = NativeLogTextBox.Text.Length;
                NativeLogTextBox.ScrollToEnd();
                _nativeLogLastLength = info.Length;
            }
            catch (IOException)
            {
                // File is momentarily locked by the native layer while it
                // appends a line; just retry on the next timer tick.
            }
        }

        private void RefreshLayerStatus()
        {
            if (!OpenXrLayerRegistration.IsManifestPresent)
            {
                LayerStatusText.Text = $"Layer-Manifest nicht gefunden ({OpenXrLayerRegistration.ManifestPath}). Natives Layer-Projekt (NativeLayer/) muss zuerst gebaut und dessen Ausgabe neben dieser .exe abgelegt werden.";
                RegisterLayerButton.IsEnabled = false;
                UnregisterLayerButton.IsEnabled = false;
                return;
            }

            RegisterLayerButton.IsEnabled = true;

            if (OpenXrLayerRegistration.IsRegistered())
            {
                LayerStatusText.Text = "OpenXR API layer is registered (HKEY_LOCAL_MACHINE). Overlays should appear in supported titles (e.g. iRacing).";
                UnregisterLayerButton.IsEnabled = true;
            }
            else
            {
                LayerStatusText.Text = "OpenXR API layer is not yet registered.";
                UnregisterLayerButton.IsEnabled = false;
            }
        }

        private void RegisterLayerButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                OpenXrLayerRegistration.Register();
                StatusText.Text = "OpenXR API layer registered (HKEY_LOCAL_MACHINE).";
            }
            catch (UnauthorizedAccessException)
            {
                if (MessageBox.Show(
                        "Administrator rights are required to register the OpenXR API layer (HKEY_LOCAL_MACHINE). " +
                        "Do you want to restart the app as administrator now?",
                        "Administrator rights required",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Question) == MessageBoxResult.Yes)
                {
                    RestartElevated();
                }
                else
                {
                    StatusText.Text = "Layer registration cancelled: administrator rights required.";
                }
            }
            catch (Exception ex)
            {
                StatusText.Text = $"Layer registration failed: {ex.Message}";
            }
            finally
            {
                RefreshLayerStatus();
            }
        }

        private void UnregisterLayerButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                OpenXrLayerRegistration.Unregister();
                StatusText.Text = "OpenXR API layer removed.";
            }
            catch (UnauthorizedAccessException)
            {
                if (MessageBox.Show(
                        "Administrator rights are required to remove the OpenXR API layer (HKEY_LOCAL_MACHINE). " +
                        "Do you want to restart the app as administrator now?",
                        "Administrator rights required",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Question) == MessageBoxResult.Yes)
                {
                    RestartElevated();
                }
                else
                {
                    StatusText.Text = "Layer removal cancelled: administrator rights required.";
                }
            }
            catch (Exception ex)
            {
                StatusText.Text = $"Layer removal failed: {ex.Message}";
            }
            finally
            {
                RefreshLayerStatus();
            }
        }

        /// <summary>
        /// Relaunches this app elevated (UAC prompt) via the "runas" verb,
        /// then exits the current, non-elevated instance. Needed because
        /// registering the OpenXR API layer under HKEY_LOCAL_MACHINE
        /// requires admin rights on this machine (iRacing's OpenXR loader
        /// does not honor a per-user HKCU registration).
        /// </summary>
        private void RestartElevated()
        {
            try
            {
                var exePath = Environment.ProcessPath;
                if (string.IsNullOrEmpty(exePath))
                {
                    StatusText.Text = "Restart as administrator failed: could not determine path to the .exe.";
                    return;
                }

                var startInfo = new System.Diagnostics.ProcessStartInfo(exePath)
                {
                    UseShellExecute = true,
                    Verb = "runas",
                };
                System.Diagnostics.Process.Start(startInfo);
                Application.Current.Shutdown();
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // UAC prompt was cancelled by the user.
                StatusText.Text = "Restart as administrator cancelled.";
            }
        }

        private void LoadSettings()
        {
            _isLoadingSettings = true;
            try
            {
                var settings = SettingsStore.Load();
                _simHubDirectory = settings.SimHubDirectory;
                LoadSpotterSettings(settings);

                var helmetSettings = settings.Panels.FirstOrDefault(p => p.SourceType == PanelSourceType.Visor);
                var helmetPanel = CreateFixedHelmetPanel(helmetSettings);
                helmetPanel.PropertyChanged += Panel_PropertyChanged;
                Panels.Add(helmetPanel);
                PushTransform(helmetPanel);

                if (settings.Panels.Count == 0)
                {
                    var panel = new OverlayPanel { Name = "Panel 1" };
                    panel.PositionX = FindAvailablePanelPositionX(panel);
                    panel.PropertyChanged += Panel_PropertyChanged;
                    Panels.Add(panel);
                    PushTransform(panel);
                }
                else
                {
                    foreach (var panelSettings in settings.Panels
                        .Where(p => p.SourceType != PanelSourceType.Visor)
                        .Take(MaxPanels))
                    {
                        var panel = panelSettings.ToPanel();
                        panel.PropertyChanged += Panel_PropertyChanged;
                        Panels.Add(panel);
                        PushTransform(panel);
                    }
                }

                var resetBindings = settings.ResetBindings.Count > 0
                    ? settings.ResetBindings
                    : (settings.ResetBinding is { ButtonIndex: >= 0 } legacyResetBinding ? new List<ResetBindingSettings> { legacyResetBinding } : new List<ResetBindingSettings>());

                _resetButtonBinding.ClearBindings();
                foreach (var resetBinding in resetBindings.Where(b => b.ButtonIndex >= 0))
                {
                    _resetButtonBinding.AddBinding(resetBinding.DeviceInstanceGuid, resetBinding.ButtonIndex, resetBinding.DeviceName);
                }
                RefreshResetBindingRows();

                _visorToggleBinding.ClearBindings();
                foreach (var b in (settings.VisorToggleBindings ?? new()).Where(b => b.ButtonIndex >= 0))
                {
                    _visorToggleBinding.AddBinding(b.DeviceInstanceGuid, b.ButtonIndex, b.DeviceName);
                }
                RefreshVisorToggleBindingRows();

                foreach (var (actionName, binding) in settings.NudgeBindings)
                {
                    if (binding.ButtonIndex < 0 || !Enum.TryParse<NudgeAction>(actionName, out var action))
                    {
                        continue;
                    }

                    _panelNudgeController.Bind(action, binding.DeviceInstanceGuid, binding.ButtonIndex, binding.DeviceName);
                    var row = NudgeActionRows.FirstOrDefault(r => r.Action == action);
                    if (row is not null)
                    {
                        row.StatusText = $"\"{binding.DeviceName}\", button {binding.ButtonIndex}";
                    }
                }
            }
            finally
            {
                _isLoadingSettings = false;
            }
        }

        /// <summary>Drops every visor panel after the first one (one helmet per profile).</summary>
        private static IEnumerable<PanelSettings> OneVisorOnly(IEnumerable<PanelSettings> panels)
        {
            var visorSeen = false;
            foreach (var p in panels)
            {
                if (p.SourceType == PanelSourceType.Visor)
                {
                    if (visorSeen)
                    {
                        continue;
                    }
                    visorSeen = true;
                }
                yield return p;
            }
        }

        private void HelmetSaveButton_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.Tag is not OverlayPanel panel)
            {
                return;
            }

            var name = (HelmetNameFromSender(sender) ?? string.Empty).Trim();
            if (name.Length == 0)
            {
                name = string.IsNullOrWhiteSpace(panel.VisorText) ? panel.Name : panel.VisorText;
            }

            var preset = new HelmetPreset { Name = name, Visor = PanelSettings.FromPanel(panel) };
            var existing = HelmetLibrary.FirstOrDefault(h => string.Equals(h.Name, name, StringComparison.OrdinalIgnoreCase));
            if (existing is not null)
            {
                HelmetLibrary[HelmetLibrary.IndexOf(existing)] = preset;
            }
            else
            {
                HelmetLibrary.Add(preset);
            }
            HelmetStore.Save(HelmetLibrary);
            StatusText.Text = string.Format(Localization.Instance["Helmet.Saved"], name);
        }

        private void HelmetLoadButton_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.Tag is not OverlayPanel panel || HelmetComboFromSender(sender)?.SelectedItem is not HelmetPreset preset)
            {
                return;
            }

            HelmetStore.ApplyTo(preset.Visor, panel);
            StatusText.Text = string.Format(Localization.Instance["Helmet.Loaded"], preset.Name);
        }

        private void HelmetDeleteButton_Click(object sender, RoutedEventArgs e)
        {
            if (HelmetComboFromSender(sender)?.SelectedItem is not HelmetPreset preset)
            {
                return;
            }

            HelmetLibrary.Remove(preset);
            HelmetStore.Save(HelmetLibrary);
        }

        private static ComboBox? HelmetComboFromSender(object sender)
            => ((sender as FrameworkElement)?.Parent as Panel)?.Children.OfType<ComboBox>().FirstOrDefault();

        private static string? HelmetNameFromSender(object sender)
        {
            var combo = HelmetComboFromSender(sender);
            return combo?.Text;
        }

        private void SaveSettings()
        {
            if (_isLoadingSettings)
            {
                return;
            }

            var settings = new AppSettings
            {
                Panels = Panels.Select(PanelSettings.FromPanel).ToList(),
                AutoLoadProfiles = _autoLoadProfiles,
                AutoSaveProfileOnSimExit = _autoSaveProfileOnSimExit,
                CloseToTray = _closeToTray,
                SimHubDirectory = _simHubDirectory,
                SpotterEnabled = SpotterEnabledCheckBox.IsChecked == true,
                SpotterColor = _spotterColor,
                SpotterOpacity = SpotterOpacitySlider.Value,
                SpotterWidth = SpotterWidthSlider.Value,
                SpotterFlickerEnabled = SpotterFlickerCheckBox.IsChecked == true,
                SpotterFlickerStrength = SpotterFlickerStrengthSlider.Value,
                SpotterFlickerFullRange = true,
                SpotterFlickerSpeed = SpotterFlickerSpeedSlider.Value
            };

            settings.ResetBindings = _resetButtonBinding.Bindings
                .Select(b => new ResetBindingSettings
                {
                    DeviceInstanceGuid = b.DeviceInstanceGuid,
                    DeviceName = b.DeviceName ?? string.Empty,
                    ButtonIndex = b.ButtonIndex
                })
                .ToList();

            settings.VisorToggleBindings = _visorToggleBinding.Bindings
                .Select(b => new ResetBindingSettings
                {
                    DeviceInstanceGuid = b.DeviceInstanceGuid,
                    DeviceName = b.DeviceName ?? string.Empty,
                    ButtonIndex = b.ButtonIndex
                })
                .ToList();

            foreach (var (action, binding) in _panelNudgeController.Bindings)
            {
                settings.NudgeBindings[action.ToString()] = new NudgeBindingSettings
                {
                    DeviceInstanceGuid = binding.DeviceInstanceGuid,
                    DeviceName = binding.DeviceName,
                    ButtonIndex = binding.ButtonIndex
                };
            }

            SettingsStore.Save(settings);
        }

        /// <summary>
        /// Forces the window's native title bar into dark mode via
        /// DWMWA_USE_IMMERSIVE_DARK_MODE. Falls back to the pre-20H1 constant
        /// (19) if the current one is rejected, since older Windows 10
        /// Insider builds used a different attribute id for the same thing.
        /// </summary>
        private static void ApplyImmersiveDarkTitleBar(Window window)
        {
            var hwnd = new WindowInteropHelper(window).EnsureHandle();
            int useImmersiveDarkMode = 1;
            const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
            const int DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1 = 19;

            if (DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref useImmersiveDarkMode, sizeof(int)) != 0)
            {
                DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1, ref useImmersiveDarkMode, sizeof(int));
            }
        }

        [DllImport("dwmapi.dll", PreserveSig = true)]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int pvAttribute, int cbAttribute);

        private void SimHubDashboardComboBox_DropDownOpened(object sender, EventArgs e)
        {
            SimHubDashboards.Clear();
            foreach (var dashboard in SimHubClient.GetLocalDashboards())
            {
                SimHubDashboards.Add(dashboard);
            }
        }

        private void RefreshWindowList()
        {
            AvailableWindows.Clear();
            foreach (var window in WindowEnumerator.GetCapturableWindows())
            {
                AvailableWindows.Add(window);
            }
        }

        private void RefreshRunningProcessNames()
        {
            RunningProcessNames.Clear();
            try
            {
                var names = System.Diagnostics.Process.GetProcesses()
                    .Select(p =>
                    {
                        try { return p.ProcessName; }
                        catch { return null; }
                    })
                    .Where(n => !string.IsNullOrWhiteSpace(n))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(n => n, StringComparer.OrdinalIgnoreCase);

                foreach (var name in names)
                {
                    RunningProcessNames.Add(name!);
                }
            }
            catch
            {
                // Best-effort only; leave the list empty if enumeration fails.
            }
        }

        private void LoadProfiles()
        {
            Profiles.Clear();
            foreach (var profile in ProfileStore.Load())
            {
                Profiles.Add(profile);
            }

            var settings = SettingsStore.Load();
            _autoLoadProfiles = settings.AutoLoadProfiles;
            AutoLoadProfilesCheckBox.IsChecked = _autoLoadProfiles;
            _autoSaveProfileOnSimExit = settings.AutoSaveProfileOnSimExit;
            AutoSaveProfileOnSimExitCheckBox.IsChecked = _autoSaveProfileOnSimExit;
            _closeToTray = settings.CloseToTray;
            CloseToTrayCheckBox.IsChecked = _closeToTray;
        }

        /// <summary>
        /// Builds a <see cref="Profile"/> snapshot of the currently active
        /// panels/reset binding, reusing the same per-panel serialization as
        /// the regular application settings.
        /// </summary>
        private Profile BuildProfileFromCurrentState(string name, Guid? existingId = null)
        {
            var profile = new Profile
            {
                Id = existingId ?? Guid.NewGuid(),
                Name = name,
                GameProcessName = string.IsNullOrWhiteSpace(ProfileGameComboBox.Text) ? null : ProfileGameComboBox.Text.Trim(),
                CarModel = string.IsNullOrWhiteSpace(ProfileCarTextBox.Text) ? null : ProfileCarTextBox.Text.Trim(),
                IsDefault = ProfileIsDefaultCheckBox.IsChecked == true,
                Panels = Panels.Select(PanelSettings.FromPanel).ToList()
            };

            profile.ResetBindings = _resetButtonBinding.Bindings
                .Select(b => new ResetBindingSettings
                {
                    DeviceInstanceGuid = b.DeviceInstanceGuid,
                    DeviceName = b.DeviceName ?? string.Empty,
                    ButtonIndex = b.ButtonIndex
                })
                .ToList();

            return profile;
        }

        private void SaveProfileAsButton_Click(object sender, RoutedEventArgs e)
        {
            // Suggest a sensible default name so an existing profile (e.g.
            // for a different car) can quickly be "cloned" for the
            // currently configured car: prefer the car name, falling back
            // to the name of the profile that was used as a starting point.
            var suggestedName = !string.IsNullOrWhiteSpace(ProfileCarTextBox.Text)
                ? ProfileCarTextBox.Text.Trim()
                : (ProfilesComboBox.SelectedItem as Profile)?.Name ?? string.Empty;

            var name = InputDialog.Show(this, "Name des neuen Profils:", "Profil speichern unter…", suggestedName);
            if (string.IsNullOrWhiteSpace(name))
            {
                return;
            }

            if (!RequireGameAndCarOrDefault())
            {
                return;
            }

            var profile = BuildProfileFromCurrentState(name.Trim());
            EnforceSingleDefaultProfile(profile);
            Profiles.Add(profile);
            var saved = ProfileStore.Save(Profiles.ToList());
            ProfilesComboBox.SelectedItem = profile;
            ProfileStatusText.Text = saved
                ? $"Profile \"{profile.Name}\" saved."
                : "Could not save profiles. Check the application log.";
        }

        /// <summary>
        /// Since this app is meant to support multiple simulations, a
        /// profile that only names a car (or nothing at all) is ambiguous
        /// -- the same car name can exist in several sims, and without the
        /// game/process name attached, auto-loading/-saving can match the
        /// wrong profile (see the Caterham mix-up between iRacing car
        /// variants). So both "Spiel" and "Fahrzeug" are required before
        /// saving/updating a profile, unless it's explicitly marked as the
        /// catch-all default/fallback profile (which is intentionally
        /// game-/car-agnostic).
        /// </summary>
        private bool RequireGameAndCarOrDefault()
        {
            if (ProfileIsDefaultCheckBox.IsChecked == true)
            {
                return true;
            }

            if (!string.IsNullOrWhiteSpace(ProfileGameComboBox.Text) && !string.IsNullOrWhiteSpace(ProfileCarTextBox.Text))
            {
                return true;
            }

            ProfileStatusText.Text = "Bitte sowohl \"Spiel\" als auch \"Fahrzeug\" angeben (oder als Standard-Profil markieren), " +
                "damit das Profil eindeutig einer Sim/einem Fahrzeug zugeordnet werden kann -- wichtig, sobald mehrere Simulationen genutzt werden.";
            return false;
        }

        /// <summary>
        /// Ensures at most one profile is marked as the default (catch-all
        /// fallback for auto-loading): if <paramref name="newDefault"/> is
        /// marked default, clears the flag on every other profile.
        /// </summary>
        private void EnforceSingleDefaultProfile(Profile newDefault)
        {
            if (!newDefault.IsDefault)
            {
                return;
            }

            foreach (var other in Profiles)
            {
                if (other.Id != newDefault.Id)
                {
                    other.IsDefault = false;
                }
            }
        }

        private void UpdateProfileButton_Click(object sender, RoutedEventArgs e)
        {
            if (ProfilesComboBox.SelectedItem is not Profile selected)
            {
                ProfileStatusText.Text = "Please select a profile first.";
                return;
            }

            if (!RequireGameAndCarOrDefault())
            {
                return;
            }

            var updated = BuildProfileFromCurrentState(selected.Name, selected.Id);
            EnforceSingleDefaultProfile(updated);
            var index = Profiles.IndexOf(selected);
            Profiles[index] = updated;
            var saved = ProfileStore.Save(Profiles.ToList());
            ProfilesComboBox.SelectedItem = updated;
            ProfileStatusText.Text = saved
                ? $"Profile \"{updated.Name}\" updated."
                : "Could not save profiles. Check the application log.";
        }

        private void DeleteProfileButton_Click(object sender, RoutedEventArgs e)
        {
            if (ProfilesComboBox.SelectedItem is not Profile selected)
            {
                ProfileStatusText.Text = "Please select a profile first.";
                return;
            }

            Profiles.Remove(selected);
            var saved = ProfileStore.Save(Profiles.ToList());
            if (_lastAutoLoadedProfileId == selected.Id)
            {
                _lastAutoLoadedProfileId = null;
            }
            ProfileStatusText.Text = saved
                ? $"Profile \"{selected.Name}\" deleted."
                : "Could not save profiles. Check the application log.";
        }

        private async void LoadProfileButton_Click(object sender, RoutedEventArgs e)
        {
            if (ProfilesComboBox.SelectedItem is not Profile selected)
            {
                ProfileStatusText.Text = "Please select a profile first.";
                return;
            }

            // Any saved profile can be loaded regardless of the car/game it
            // was originally created for: this lets the user pick a similar
            // car's profile as a starting point, adjust the panels and the
            // "Car"/"Game" fields for the current car, and then use
            // "Save as…" to store it as a new, separate profile
            // without overwriting the original.
            await ApplyProfileAsync(selected, isAutomatic: false);
            ProfileStatusText.Text = $"Profile \"{selected.Name}\" loaded. Adjust car/panels if needed and save under a new name.";
        }

        private void ProfilesComboBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            if (ProfilesComboBox.SelectedItem is not Profile selected)
            {
                return;
            }

            ProfileGameComboBox.Text = selected.GameProcessName ?? string.Empty;
            ProfileCarTextBox.Text = selected.CarModel ?? string.Empty;
            ProfileIsDefaultCheckBox.IsChecked = selected.IsDefault;
        }

        private async void TakeCarFromSimHubButton_Click(object sender, RoutedEventArgs e)
        {
            ProfileStatusText.Text = "Asking SimHub for the current car…";
            var state = await SimHubClient.TryGetGameStateAsync();
            if (state is null)
            {
                ProfileStatusText.Text = "SimHub is not reachable. Please check that SimHub is running and its built-in web server (default port 8888) is active.";
                return;
            }

            if (!string.IsNullOrWhiteSpace(state.GameName) && string.IsNullOrWhiteSpace(ProfileGameComboBox.Text))
            {
                ProfileGameComboBox.Text = state.GameName;
            }

            if (string.IsNullOrWhiteSpace(state.CarModel))
            {
                ProfileStatusText.Text = state.GameRunning
                    ? "SimHub is running, but no car is loaded yet (e.g. still in a menu). Please get in a car and try again."
                    : "SimHub is running, but no game is currently active. Please start the simulation and try again.";
                return;
            }

            ProfileCarTextBox.Text = state.CarModel;
            ProfileStatusText.Text = $"Car \"{state.CarModel}\" retrieved from SimHub.";
        }

        private void AutoLoadProfilesCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            _autoLoadProfiles = AutoLoadProfilesCheckBox.IsChecked == true;
            SaveSettings();
        }

        private void AutoSaveProfileOnSimExitCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            _autoSaveProfileOnSimExit = AutoSaveProfileOnSimExitCheckBox.IsChecked == true;
            SaveSettings();
        }

        private void CloseToTrayCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            _closeToTray = CloseToTrayCheckBox.IsChecked == true;
            SaveSettings();
        }

        /// <summary>Saves a session snapshot only to the exact detected game and car.</summary>
        private void AutoSaveCurrentProfileForCar(ProfileIdentity? identity)
        {
            if (identity is null)
            {
                ProfileStatusText.Text = "Automatic profile save skipped: no game and car were detected by SimHub.";
                OverlayIpcClient.AppendAppLogEntry("Automatic profile save skipped: no game and car were detected by SimHub.");
                return;
            }

            var target = identity.FindExactProfile(Profiles);
            var snapshot = BuildProfileFromCurrentState(target?.Name ?? $"{identity.Game} - {identity.Car}", target?.Id);
            snapshot.GameProcessName = target?.GameProcessName ?? identity.Game;
            snapshot.CarModel = target?.CarModel ?? identity.Car;
            snapshot.IsDefault = target?.IsDefault ?? false;

            if (target is not null)
            {
                var wasSelected = ReferenceEquals(ProfilesComboBox.SelectedItem, target);
                Profiles[Profiles.IndexOf(target)] = snapshot;
                if (wasSelected)
                    ProfilesComboBox.SelectedItem = snapshot;
            }
            else
            {
                Profiles.Add(snapshot);
            }

            if (!ProfileStore.Save(Profiles.ToList()))
            {
                ProfileStatusText.Text = "Automatic profile save failed. Check the application log.";
                return;
            }
            ProfileStatusText.Text = $"Profile \"{snapshot.Name}\" saved automatically for {identity.Game} / {identity.Car}.";
            OverlayIpcClient.AppendAppLogEntry($"Automatically saved profile '{snapshot.Name}' for {identity.Game} / {identity.Car}.");
        }

        /// <summary>
        /// Replaces the currently active panels (and, if present, the reset
        /// button binding) with the given profile's saved configuration.
        ///
        /// If the overlay is currently connected, it is fully stopped and
        /// reconnected from scratch (rather than just swapping panels on
        /// the existing pipe): some host applications (e.g. iRacing when
        /// switching cars) recreate their OpenXR session internally, which
        /// can silently invalidate the native layer's side of the
        /// previously connected pipe even though the managed client still
        /// considers itself connected, leaving the overlay blank until the
        /// user manually toggles it off/on. Reconnecting here reproduces
        /// exactly what that manual toggle does.
        /// </summary>
        private async Task ApplyProfileAsync(Profile profile, bool isAutomatic)
        {
            _isApplyingProfile = true;
            try
            {
                var wasOverlayActive = _ipcClient is not null;
                if (wasOverlayActive)
                {
                    StopOverlay();
                }

                foreach (var panel in Panels.ToList())
                {
                    panel.PropertyChanged -= Panel_PropertyChanged;
                }
                Panels.Clear();

                var helmetSettings = profile.Panels.FirstOrDefault(p => p.SourceType == PanelSourceType.Visor);
                var helmetPanel = CreateFixedHelmetPanel(helmetSettings);
                helmetPanel.PropertyChanged += Panel_PropertyChanged;
                Panels.Add(helmetPanel);

                foreach (var panelSettings in profile.Panels
                    .Where(p => p.SourceType != PanelSourceType.Visor)
                    .Take(MaxPanels))
                {
                    var panel = panelSettings.ToPanel();
                    panel.PropertyChanged += Panel_PropertyChanged;
                    Panels.Add(panel);
                }

                var profileResetBindings = profile.ResetBindings.Count > 0
                    ? profile.ResetBindings
                    : (profile.ResetBinding is { ButtonIndex: >= 0 } legacyResetBinding ? new List<ResetBindingSettings> { legacyResetBinding } : new List<ResetBindingSettings>());

                _resetButtonBinding.ClearBindings();
                foreach (var resetBinding in profileResetBindings.Where(b => b.ButtonIndex >= 0))
                {
                    _resetButtonBinding.AddBinding(resetBinding.DeviceInstanceGuid, resetBinding.ButtonIndex, resetBinding.DeviceName);
                }
                RefreshResetBindingRows();

                ProfileGameComboBox.Text = profile.GameProcessName ?? string.Empty;
                // The next auto-profile tick will immediately re-sync this
                // field to whatever car SimHub actually reports as active
                // (see AutoProfileTimer_TickAsync), so it's fine to show
                // the profile's own saved value here in the meantime.
                ProfileCarTextBox.Text = profile.CarModel ?? string.Empty;
                ProfileIsDefaultCheckBox.IsChecked = profile.IsDefault;
                ProfilesComboBox.SelectedItem = profile;
                _lastAutoLoadedProfileId = profile.Id;

                ProfileStatusText.Text = isAutomatic
                    ? $"Profil \"{profile.Name}\" automatisch geladen."
                    : $"Profil \"{profile.Name}\" geladen.";

                if (wasOverlayActive)
                {
                    await StartOverlayAsync();
                }
            }
            finally
            {
                _isApplyingProfile = false;
            }

            SaveSettings();
        }

        /// <summary>
        /// Periodically (a) asks SimHub which game/car is currently active
        /// and mirrors that into the profile game/car fields (so the user
        /// never has to click "Get from SimHub" manually) and (b), if
        /// auto-loading is enabled, applies the best-matching profile:
        /// game+car match takes precedence over car-only, then game-only,
        /// then (if configured) a designated default profile as a
        /// catch-all fallback.
        /// </summary>
        private async Task AutoProfileTimer_TickAsync()
        {
            if (_autoProfileTickRunning || _isApplyingProfile)
                return;

            _autoProfileTickRunning = true;
            try
            {
                await UpdateAutomaticProfileAsync();
            }
            finally
            {
                _autoProfileTickRunning = false;
            }
        }

        private async Task UpdateAutomaticProfileAsync()
        {
            RefreshRunningProcessNames();

            // Ask SimHub regardless of whether auto-loading is enabled, so
            // the game/car fields (and thus "Speichern unter…"/"Aktualisieren")
            // are always kept up to date automatically. Skipped while a
            // profile is actively being applied to avoid racing with
            // ApplyProfile's own field updates.
            SimHubClient.SimHubGameState? liveState = null;
            if (!_isApplyingProfile)
            {
                liveState = await SimHubClient.TryGetGameStateAsync();
                if (liveState is not null)
                {
                    if (!string.IsNullOrWhiteSpace(liveState.GameName))
                    {
                        ProfileGameComboBox.Text = liveState.GameName;
                    }

                    // Always mirror SimHub's live car value, even after a
                    // profile was loaded (manually or automatically) and
                    // overwrote the field with its own saved value: the
                    // field must reflect the car that's actually being
                    // driven right now, otherwise saving/updating a profile
                    // (e.g. via "Speichern unter...") could tag it with a
                    // stale car name left over from a previously loaded
                    // profile, silently mixing up which profile belongs to
                    // which car.
                    if (!string.IsNullOrWhiteSpace(liveState.CarModel))
                    {
                        ProfileCarTextBox.Text = liveState.CarModel;
                    }

                    ProfileStatusText.Text = !string.IsNullOrWhiteSpace(liveState.CarModel)
                        ? $"SimHub detected: {liveState.GameName} / {liveState.CarModel}"
                        : liveState.GameRunning
                            ? $"SimHub detected: {liveState.GameName} (no car loaded)"
                            : "SimHub is running, no game currently active.";
                }
            }

            // Automatically start the overlay as soon as any supported
            // simulation is detected running, so the user doesn't have to
            // remember to click "Overlay starten" every time — either
            // SimHub reports an active game, or one of the process names
            // configured on a saved profile is running. The same
            // running/not-running state is also used below to detect when
            // the simulation has just been closed, so the current profile
            // for the active car can be auto-saved.
            var isSimRunning = liveState?.GameRunning == true;
            string? detectedProcessName = null;
            if (!isSimRunning)
            {
                var knownProcessNames = Profiles
                    .Where(p => !string.IsNullOrWhiteSpace(p.GameProcessName))
                    .Select(p => p.GameProcessName!)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                detectedProcessName = knownProcessNames.Count > 0 ? ActiveGameDetector.GetRunningProcessName(knownProcessNames) : null;
                isSimRunning = detectedProcessName is not null;
            }

            // An unavailable SimHub response is not evidence that the game exited.
            if (liveState is null && _wasSimRunning && !isSimRunning)
            {
                ProfileStatusText.Text = "SimHub is unreachable; waiting before saving the active car profile.";
                return;
            }

            var detectedIdentity = liveState is { GameRunning: true }
                ? ProfileIdentity.FromDetection(liveState.GameName, liveState.CarModel)
                : null;
            if (detectedIdentity is not null)
            {
                if (_activeCarIdentity is not null && !_activeCarIdentity.Matches(detectedIdentity) && _autoSaveProfileOnSimExit)
                    AutoSaveCurrentProfileForCar(_activeCarIdentity);
                _activeCarIdentity = detectedIdentity;
                ProfileGameComboBox.Text = detectedIdentity.Game;
                ProfileCarTextBox.Text = detectedIdentity.Car;
            }

            // Detect a new game session starting (wasn't running on the
            // previous tick, is now) and log it alongside the native layer's
            // log so the exact detection time can be correlated with when
            // the native OpenXR layer negotiates/creates its instance and
            // IPC pipe - useful for diagnosing connection-timing issues like
            // the one seen with Assetto Corsa/LMU.
            if (!_wasSimRunning && isSimRunning)
            {
                var detectedGameName = liveState?.GameName ?? detectedProcessName ?? "unknown";
                OverlayIpcClient.AppendAppLogEntry($"New game session detected: {detectedGameName}");
            }

            // The sim was closed, or the native layer's pipe broke (e.g. a
            // new iRacing session/process): drop the stale client so the
            // overlay is reconnected automatically below instead of
            // requiring the user to toggle it manually.
            if (_ipcClient is not null && ((_wasSimRunning && !isSimRunning) || !_ipcClient.IsConnected))
            {
                OverlayIpcClient.AppendAppLogEntry("Overlay connection lost or sim closed; resetting overlay for automatic reconnect.");
                StopOverlay();
            }

            if (_ipcClient is null && Panels.Count > 0 && isSimRunning)
            {
                await StartOverlayAsync();
            }

            // Detect the simulation having just been closed (was running on
            // the previous tick, isn't anymore) and, if enabled, persist the
            // current panel configuration back into the profile for the car
            // that was active, so any tweaks made during the session aren't
            // lost.
            if (_wasSimRunning && !isSimRunning)
            {
                if (_autoSaveProfileOnSimExit)
                    AutoSaveCurrentProfileForCar(_activeCarIdentity);
                _activeCarIdentity = null;
            }
            _wasSimRunning = isSimRunning;

            if (!isSimRunning || !_autoLoadProfiles || Profiles.Count == 0 ||
                (_activeCarIdentity is not null && detectedIdentity is null))
            {
                return;
            }

            var candidateGameNames = Profiles
                .Where(p => !string.IsNullOrWhiteSpace(p.GameProcessName))
                .Select(p => p.GameProcessName!)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var runningProcessGame = ActiveGameDetector.GetRunningProcessName(candidateGameNames);

            // SimHub is the preferred source for both the active game (it
            // reports "GameRunning"/"GameName" for its currently loaded
            // reader, independent of the exact process name) and the active
            // car; falling back to the local process-name match if SimHub
            // isn't reachable or hasn't detected a game.
            var simHubState = liveState;

            var currentCar = simHubState is { GameRunning: true } && !string.IsNullOrWhiteSpace(simHubState.CarModel) ? simHubState.CarModel : null;

            string? runningGame = runningProcessGame;
            if (simHubState is { GameRunning: true } && !string.IsNullOrWhiteSpace(simHubState.GameName))
            {
                // Prefer whichever configured profile game name matches
                // SimHub's reported game name (substring match, since
                // SimHub's names, e.g. "IRacing", and process names, e.g.
                // "iRacingSim64DX11", commonly differ only in casing/suffix).
                var simHubMatch = candidateGameNames.FirstOrDefault(name =>
                    simHubState.GameName!.Contains(name, StringComparison.OrdinalIgnoreCase) ||
                    name.Contains(simHubState.GameName!, StringComparison.OrdinalIgnoreCase));
                runningGame = simHubMatch ?? runningProcessGame;
            }

            // Prefer a profile matching both game and car, then car-only,
            // then game-only, then a designated default profile as a
            // catch-all so *something* sensible always loads.
            //
            // When several profiles' CarModel values match (e.g. a generic
            // "Caterham" profile alongside variant-specific ones like
            // "Caterham Classic" and "Caterham Superlight R500"), the most
            // specific (longest) CarModel wins instead of whichever happens
            // to come first in the list, so switching between similar car
            // variants reliably picks the matching profile.
            var identity = ProfileIdentity.FromDetection(simHubState is { GameRunning: true } ? simHubState.GameName : runningGame, currentCar);
            Profile? match = identity?.FindExactProfile(Profiles);
            if (match is null && runningGame is not null && !string.IsNullOrWhiteSpace(currentCar))
            {
                match = Profiles
                    .Where(p =>
                        ProfileIdentity.GamesMatch(p.GameProcessName, runningGame) &&
                        !string.IsNullOrWhiteSpace(p.CarModel) &&
                        currentCar.Contains(p.CarModel!, StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(p => p.CarModel!.Length)
                    .FirstOrDefault();
            }

            if (match is null && !string.IsNullOrWhiteSpace(currentCar))
            {
                match = Profiles
                    .Where(p =>
                        string.IsNullOrWhiteSpace(p.GameProcessName) &&
                        !string.IsNullOrWhiteSpace(p.CarModel) &&
                        currentCar.Contains(p.CarModel!, StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(p => p.CarModel!.Length)
                    .FirstOrDefault();
            }

            if (match is null && runningGame is not null)
            {
                match = Profiles.FirstOrDefault(p =>
                    string.Equals(p.GameProcessName, runningGame, StringComparison.OrdinalIgnoreCase) &&
                    string.IsNullOrWhiteSpace(p.CarModel));
            }

            if (match is null)
            {
                match = Profiles.FirstOrDefault(p => p.IsDefault);
            }

            if (match is null || match.Id == _lastAutoLoadedProfileId)
            {
                return;
            }

            await ApplyProfileAsync(match, isAutomatic: true);
            if (detectedIdentity is not null)
            {
                ProfileGameComboBox.Text = detectedIdentity.Game;
                ProfileCarTextBox.Text = detectedIdentity.Car;
            }
        }

        private void AddPanelButton_Click(object sender, RoutedEventArgs e)
        {
            if (RegularPanelCount >= MaxPanels)
            {
                StatusText.Text = $"A maximum of {MaxPanels} panels is possible.";
                return;
            }

            var panel = new OverlayPanel { Name = $"Panel {RegularPanelCount + 1}" };
            panel.PositionX = FindAvailablePanelPositionX(panel);
            panel.PropertyChanged += Panel_PropertyChanged;
            Panels.Add(panel);
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(PanelListScrollViewer.ScrollToEnd));
            PushTransform(panel);
            if (_ipcClient is not null)
            {
                _ = StartPanelSourceAsync(panel);
            }
            SaveSettings();
        }

        private float FindAvailablePanelPositionX(OverlayPanel panel)
        {
            const float gap = 0.1f;
            var step = panel.WidthMeters + gap;

            bool Fits(float positionX) => Panels.All(existing =>
                Math.Abs(positionX - existing.PositionX) >=
                (panel.WidthMeters + existing.WidthMeters) * 0.5f + gap);

            for (var offset = 0; offset <= MaxPanels; offset++)
            {
                var positionX = offset * step;
                if (Fits(positionX))
                {
                    return positionX;
                }

                if (offset > 0 && Fits(-positionX))
                {
                    return -positionX;
                }
            }

            var rightmostEdge = Panels.Max(existing => existing.PositionX + existing.WidthMeters * 0.5f);
            return rightmostEdge + panel.WidthMeters * 0.5f + gap;
        }

        private void RemovePanelButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement { Tag: OverlayPanel panel } || panel.IsFixed)
            {
                return;
            }

            panel.PropertyChanged -= Panel_PropertyChanged;
            Panels.Remove(panel);

            if (_panelSources.TryGetValue(panel.Id, out var source))
            {
                source.Dispose();
                _panelSources.Remove(panel.Id);
            }

            _ipcClient?.RemovePanel(panel.Id);
            SaveSettings();
        }

        private void BrowseImageButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement { Tag: OverlayPanel panel })
            {
                return;
            }

            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "Image files|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tiff|All files|*.*",
                CheckFileExists = true
            };

            if (dialog.ShowDialog(this) == true)
            {
                panel.ImagePath = dialog.FileName;
            }
        }

        /// <summary>
        /// Handles the mouse-friendly +/- step buttons next to each
        /// position/rotation/scale value, as an easier alternative to
        /// dragging the (fiddly) sliders. The button's Tag encodes the
        /// target property name and the step delta as
        /// "PropertyName,Delta" (e.g. "PositionX,0.005"), and is applied to
        /// the <see cref="OverlayPanel"/> that is the button's DataContext.
        /// Holding the button (RepeatButton) repeats the step.
        /// </summary>
        private void NudgeStepButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement { Tag: string tag, DataContext: OverlayPanel panel } ||
                panel.IsLocked)
            {
                return;
            }

            var parts = tag.Split(',');
            if (parts.Length != 2 || !float.TryParse(parts[1], System.Globalization.CultureInfo.InvariantCulture, out var delta))
            {
                return;
            }

            switch (parts[0])
            {
                case nameof(OverlayPanel.PositionX): panel.PositionX += delta; break;
                case nameof(OverlayPanel.PositionY): panel.PositionY += delta; break;
                case nameof(OverlayPanel.PositionZ): panel.PositionZ += delta; break;
                case nameof(OverlayPanel.PitchDeg): panel.PitchDeg += delta; break;
                case nameof(OverlayPanel.YawDeg): panel.YawDeg += delta; break;
                case nameof(OverlayPanel.RollDeg): panel.RollDeg += delta; break;
                case nameof(OverlayPanel.Scale): panel.Scale = Math.Max(0.01f, panel.Scale + delta); break;
            }
        }

        #region Keyboard edit mode (WASD/QE + Tab + Shift/Alt, with on-screen HUD)

        private void EditModeToggle_Changed(object sender, RoutedEventArgs e)
        {
            _isEditModeActive = EditModeToggleCheckBox.IsChecked == true;
            _ipcClient?.SetEditModeActive(_isEditModeActive);

            if (_isEditModeActive)
            {
                _editModePressedKeys.Clear();
                _editModeTimer.Start();
                EditModeHudBorder.Visibility = Visibility.Visible;
                StartEditModeVrHud();
                UpdateEditModeHud();
                Keyboard.Focus(this);
            }
            else
            {
                _editModeTimer.Stop();
                _editModePressedKeys.Clear();
                EditModeHudBorder.Visibility = Visibility.Collapsed;
                StopEditModeVrHud();
            }
        }

        /// <summary>
        /// Starts a dedicated, head-locked VR overlay panel that mirrors the
        /// desktop edit-mode HUD, so the panel name/mode/values/legend are
        /// visible inside the headset while editing — without this, the
        /// user would have to take off the headset or look at the desktop
        /// window to see what edit mode is currently doing.
        /// </summary>
        private void StartEditModeVrHud()
        {
            if (_ipcClient is null || !_ipcClient.IsConnected)
            {
                return;
            }

            _editModeHudSource ??= new HudTextSource();
            if (_editModeHudSource.DevicePtr == 0)
            {
                _editModeHudSource.Start();
                _editModeHudSource.FrameArrived += (sharedHandleName, width, height) =>
                    _ipcClient?.UpdateFrame(EditModeHudPanelId, sharedHandleName, width, height);
            }

            // Placed slightly below and in front of the player, head-locked,
            // so it stays comfortably in view regardless of which direction
            // the edited panel itself is in. Kept fairly small so it doesn't
            // dominate the view — it's a status/legend readout, not a panel
            // the user needs to read from a distance.
            _ipcClient.SetPanelTransform(
                EditModeHudPanelId,
                enabled: true,
                posX: 0f, posY: -0.15f, posZ: -0.5f,
                rotX: 0f, rotY: 0f, rotZ: 0f,
                widthMeters: 0.3f, heightMeters: 0.15f,
                headLocked: true, opaqueBackground: true, nonInteractive: true);
        }

        private void StopEditModeVrHud()
        {
            _ipcClient?.RemovePanel(EditModeHudPanelId);
            _editModeHudSource?.Dispose();
            _editModeHudSource = null;

            _ipcClient?.RemovePanel(EditModeHighlightPanelId);
            _editModeHighlightSource?.Dispose();
            _editModeHighlightSource = null;
        }

        /// <summary>
        /// Draws/updates a colored frame overlay quad around the currently
        /// active edit-mode panel — red while locked, green while unlocked —
        /// matching that panel's own transform (slightly enlarged) so it
        /// reads as a highlight around it, visible inside the headset.
        /// </summary>
        private void UpdateEditModeVrHighlight(OverlayPanel? panel)
        {
            if (_ipcClient is null || !_ipcClient.IsConnected)
            {
                return;
            }

            if (panel is null || panel.SourceType == PanelSourceType.Visor)
            {
                _ipcClient.RemovePanel(EditModeHighlightPanelId);
                return;
            }

            _editModeHighlightSource ??= new Sources.PanelHighlightSource();
            if (_editModeHighlightSource.DevicePtr == 0)
            {
                _editModeHighlightSource.Start();
                _editModeHighlightSource.FrameArrived += (sharedHandleName, width, height) =>
                    _ipcClient?.UpdateFrame(EditModeHighlightPanelId, sharedHandleName, width, height);
            }

            _editModeHighlightSource.SetLocked(panel.IsLocked);

            // A small margin around the panel's own size/position so the
            // frame reads as an outline around it rather than covering it.
            const float margin = 1.08f;
            _ipcClient.SetPanelTransform(
                EditModeHighlightPanelId,
                enabled: true,
                posX: panel.PositionX, posY: panel.PositionY, posZ: panel.PositionZ,
                rotX: panel.PitchDeg, rotY: panel.YawDeg, rotZ: panel.RollDeg,
                widthMeters: panel.WidthMeters * margin,
                heightMeters: panel.HeightMeters * margin,
                headLocked: panel.HeadLocked, opaqueBackground: false, nonInteractive: true);
        }

        private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (!_isEditModeActive)
            {
                return;
            }

            // Don't hijack keystrokes while the user is typing into a text
            // field (e.g. renaming a panel, editing a URL).
            if (Keyboard.FocusedElement is System.Windows.Controls.TextBox or System.Windows.Controls.ComboBox { IsEditable: true })
            {
                return;
            }

            if (e.Key == Key.Escape)
            {
                EditModeToggleCheckBox.IsChecked = false;
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Tab)
            {
                var isVisor = ActiveNudgePanelComboBox.SelectedItem is OverlayPanel { SourceType: PanelSourceType.Visor };
                _editAxisMode = (_editAxisMode, isVisor) switch
                {
                    (PanelEditAxisMode.Move, true) => PanelEditAxisMode.Scale,
                    (PanelEditAxisMode.Scale, true) => PanelEditAxisMode.Settings,
                    (PanelEditAxisMode.Move, false) => PanelEditAxisMode.Rotate,
                    (PanelEditAxisMode.Rotate, false) => PanelEditAxisMode.Scale,
                    _ => PanelEditAxisMode.Move
                };
                UpdateEditModeHud();
                e.Handled = true;
                return;
            }

            if (_editAxisMode == PanelEditAxisMode.Settings &&
                ActiveNudgePanelComboBox.SelectedItem is OverlayPanel { SourceType: PanelSourceType.Visor, IsLocked: false } visorPanel &&
                e.Key is Key.A or Key.D or Key.W or Key.S)
            {
                // Key auto-repeat gives the step rate here.
                if (e.Key is Key.A or Key.D)
                {
                    CycleVisorSetting(e.Key == Key.D ? 1 : -1);
                }
                else
                {
                    ApplyVisorVrSetting(visorPanel, e.Key == Key.W ? 1 : -1);
                }
                UpdateEditModeHud();
                e.Handled = true;
                return;
            }

            if (e.Key == Key.C)
            {
                CycleActiveEditModePanel(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1);
                e.Handled = true;
                return;
            }

            if (e.Key == Key.L)
            {
                ToggleActiveEditModePanelLock();
                e.Handled = true;
                return;
            }

            if (IsEditModeKey(e.Key))
            {
                _editModePressedKeys.Add(e.Key);
                e.Handled = true;
            }
        }

        private void MainWindow_PreviewKeyUp(object sender, KeyEventArgs e)
        {
            if (!_isEditModeActive)
            {
                return;
            }

            if (IsEditModeKey(e.Key))
            {
                _editModePressedKeys.Remove(e.Key);
                e.Handled = true;
            }
        }

        private static bool IsEditModeKey(Key key) => key is Key.W or Key.A or Key.S or Key.D or Key.Q or Key.E or Key.C or Key.L
            or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt;

        /// <summary>Locks/unlocks the currently active panel, preventing/allowing further edit-mode or UI adjustments.</summary>
        private void ToggleActiveEditModePanelLock()
        {
            if (ActiveNudgePanelComboBox.SelectedItem is not OverlayPanel panel)
            {
                return;
            }

            panel.IsLocked = !panel.IsLocked;
            UpdateEditModeHud();
        }

        /// <summary>Switches the active panel used by edit mode / controller fine-tuning, wrapping around the panel list.</summary>
        private void CycleActiveEditModePanel(int direction)
        {
            var regularPanels = Panels.Where(p => !p.IsFixed).ToList();
            if (regularPanels.Count == 0)
            {
                return;
            }

            var currentPanel = ActiveNudgePanelComboBox.SelectedItem as OverlayPanel;
            var currentIndex = currentPanel is null ? -1 : regularPanels.IndexOf(currentPanel);
            var nextIndex = currentIndex < 0
                ? 0
                : (currentIndex + direction + regularPanels.Count) % regularPanels.Count;

            ActiveNudgePanelComboBox.SelectedItem = regularPanels[nextIndex];
            UpdateEditModeHud();
        }

        /// <summary>
        /// Applies the currently held WASD/QE keys, at a rate determined by
        /// the poll interval and whether Shift (fine) or Alt (coarse) is
        /// held, to the active, unlocked panel selected in
        /// <see cref="ActiveNudgePanelComboBox"/>.
        /// </summary>
        private void EditModeTimer_Tick()
        {
            if (!_isEditModeActive)
            {
                return;
            }

            if (ActiveNudgePanelComboBox.SelectedItem is not OverlayPanel panel || panel.IsLocked)
            {
                UpdateEditModeHud();
                return;
            }

            var isFine = _editModePressedKeys.Contains(Key.LeftShift) || _editModePressedKeys.Contains(Key.RightShift);
            var isCoarse = _editModePressedKeys.Contains(Key.LeftAlt) || _editModePressedKeys.Contains(Key.RightAlt);

            var positionStep = isFine ? 0.001f : isCoarse ? 0.02f : 0.005f;
            var rotationStep = isFine ? 0.1f : isCoarse ? 2f : 0.5f;

            var moved = false;

            if (panel.SourceType != PanelSourceType.Visor && _editAxisMode == PanelEditAxisMode.Settings)
            {
                _editAxisMode = PanelEditAxisMode.Move;
            }

            if (panel.SourceType == PanelSourceType.Visor)
            {
                if (_editAxisMode == PanelEditAxisMode.Settings)
                {
                    // Handled per key press in MainWindow_PreviewKeyDown.
                }
                else if (_editAxisMode == PanelEditAxisMode.Scale)
                {
                    if (_editModePressedKeys.Contains(Key.W) || _editModePressedKeys.Contains(Key.D)) panel.VisorSize = Math.Min(3f, panel.VisorSize + positionStep);
                    if (_editModePressedKeys.Contains(Key.S) || _editModePressedKeys.Contains(Key.A)) panel.VisorSize = Math.Max(0.3f, panel.VisorSize - positionStep);
                }
                else
                {
                    if (_editModePressedKeys.Contains(Key.W)) panel.VisorOffsetZ = Math.Max(-0.3f, panel.VisorOffsetZ - positionStep);
                    if (_editModePressedKeys.Contains(Key.S)) panel.VisorOffsetZ = Math.Min(0.3f, panel.VisorOffsetZ + positionStep);
                    if (_editModePressedKeys.Contains(Key.A)) panel.VisorOffsetX = Math.Max(-0.3f, panel.VisorOffsetX - positionStep);
                    if (_editModePressedKeys.Contains(Key.D)) panel.VisorOffsetX = Math.Min(0.3f, panel.VisorOffsetX + positionStep);
                    if (_editModePressedKeys.Contains(Key.E)) panel.VisorOffsetY = Math.Min(0.3f, panel.VisorOffsetY + positionStep);
                    if (_editModePressedKeys.Contains(Key.Q)) panel.VisorOffsetY = Math.Max(-0.3f, panel.VisorOffsetY - positionStep);
                }
                UpdateEditModeHud(isFine, isCoarse);
                return;
            }

            if (_editAxisMode == PanelEditAxisMode.Move)
            {
                if (_editModePressedKeys.Contains(Key.W)) { panel.PositionZ -= positionStep; moved = true; }
                if (_editModePressedKeys.Contains(Key.S)) { panel.PositionZ += positionStep; moved = true; }
                if (_editModePressedKeys.Contains(Key.A)) { panel.PositionX -= positionStep; moved = true; }
                if (_editModePressedKeys.Contains(Key.D)) { panel.PositionX += positionStep; moved = true; }
                if (_editModePressedKeys.Contains(Key.E)) { panel.PositionY += positionStep; moved = true; }
                if (_editModePressedKeys.Contains(Key.Q)) { panel.PositionY -= positionStep; moved = true; }
            }
            else if (_editAxisMode == PanelEditAxisMode.Rotate)
            {
                if (_editModePressedKeys.Contains(Key.W)) { panel.PitchDeg += rotationStep; moved = true; }
                if (_editModePressedKeys.Contains(Key.S)) { panel.PitchDeg -= rotationStep; moved = true; }
                if (_editModePressedKeys.Contains(Key.A)) { panel.YawDeg -= rotationStep; moved = true; }
                if (_editModePressedKeys.Contains(Key.D)) { panel.YawDeg += rotationStep; moved = true; }
                if (_editModePressedKeys.Contains(Key.E)) { panel.RollDeg += rotationStep; moved = true; }
                if (_editModePressedKeys.Contains(Key.Q)) { panel.RollDeg -= rotationStep; moved = true; }
            }
            else
            {
                var scaleStep = isFine ? 0.001f : isCoarse ? 0.02f : 0.005f;
                if (_editModePressedKeys.Contains(Key.W) || _editModePressedKeys.Contains(Key.D)) { panel.Scale += scaleStep; moved = true; }
                if (_editModePressedKeys.Contains(Key.S) || _editModePressedKeys.Contains(Key.A)) { panel.Scale = Math.Max(0.01f, panel.Scale - scaleStep); moved = true; }
            }

            UpdateEditModeHud(isFine, isCoarse);

            _ = moved;
        }

        /// <summary>Refreshes the on-screen HUD with the active panel, current axis mode, step size and live values.</summary>
        private void UpdateEditModeHud(bool isFine = false, bool isCoarse = false)
        {
            if (!_isEditModeActive)
            {
                return;
            }

            var panel = ActiveNudgePanelComboBox.SelectedItem as OverlayPanel;

            EditModeHudPanelNameText.Text = panel is null
                ? Localization.T("EditMode.NoPanelSelected")
                : panel.IsLocked ? $"{panel.Name} ({Localization.T("EditMode.LockedSuffix")})" : panel.Name;

            EditModeHudModeText.Text = EditModeText();
            EditModeHudSpeedText.Text = isFine ? Localization.T("EditMode.Speed.Fine") : isCoarse ? Localization.T("EditMode.Speed.Coarse") : Localization.T("EditMode.Speed.Normal");

            EditModeHudValuesText.Text = panel is null
                ? string.Empty
                : $"X {panel.PositionX:0.000}  Y {panel.PositionY:0.000}  Z {panel.PositionZ:0.000}   " +
                  $"{Localization.T("EditMode.Values.Pitch")} {panel.PitchDeg:0.0}°  {Localization.T("EditMode.Values.Yaw")} {panel.YawDeg:0.0}°  {Localization.T("EditMode.Values.Roll")} {panel.RollDeg:0.0}°   " +
                  $"{Localization.T("EditMode.Values.Scale")} {panel.Scale:0.000}";

            _editModeHudSource?.UpdateText(BuildEditModeVrHudText(panel, isFine, isCoarse));
            UpdateEditModeVrHighlight(panel);
        }

        /// <summary>Builds the text shown on the in-headset edit-mode HUD panel.</summary>
        private string BuildEditModeVrHudText(OverlayPanel? panel, bool isFine, bool isCoarse)
        {
            if (panel is { SourceType: PanelSourceType.Visor })
            {
                return BuildVisorVrHudText(panel, isFine, isCoarse);
            }

            var panelName = panel is null
                ? Localization.T("EditMode.NoPanelSelected")
                : panel.IsLocked ? $"{panel.Name} ({Localization.T("EditMode.LockedSuffix")})" : panel.Name;
            var mode = EditModeText();
            var speed = isFine ? Localization.T("EditMode.Speed.Fine") : isCoarse ? Localization.T("EditMode.Speed.Coarse") : Localization.T("EditMode.Speed.Normal");
            var values = panel is null
                ? string.Empty
                : $"X {panel.PositionX:0.000}  Y {panel.PositionY:0.000}  Z {panel.PositionZ:0.000}\n" +
                  $"{Localization.T("EditMode.Values.Pitch")} {panel.PitchDeg:0.0}°  {Localization.T("EditMode.Values.Yaw")} {panel.YawDeg:0.0}°  {Localization.T("EditMode.Values.Roll")} {panel.RollDeg:0.0}°\n" +
                  $"{Localization.T("EditMode.Values.Scale")} {panel.Scale:0.000}";

            var panelLine = string.Format(Localization.T("EditMode.Vr.PanelLine"), panelName);
            var modeSpeedLine = string.Format(Localization.T("EditMode.Vr.ModeSpeedLine"), mode, speed);

            return $"{Localization.T("EditMode.Vr.Title")}\n{panelLine}\n{modeSpeedLine}\n{values}\n\n" +
                   Localization.T("EditMode.Vr.Legend");
        }

        #endregion

        private void ApplyVisorVrSetting(OverlayPanel panel, int direction)
        {
            var fine = _nudgeStepIndex == 0;
            var coarse = _nudgeStepIndex == 2;
            var unit = fine ? 0.01f : coarse ? 0.1f : 0.05f;
            var offset = (fine ? 0.002f : coarse ? 0.02f : 0.01f) * direction;
            var amount = unit * direction;
            switch (_visorVrSetting)
            {
                case VisorVrSetting.Size: panel.VisorSize = Math.Clamp(panel.VisorSize + amount, 0.3f, 3f); break;
                case VisorVrSetting.OffsetX: panel.VisorOffsetX = Math.Clamp(panel.VisorOffsetX + offset, -0.3f, 0.3f); break;
                case VisorVrSetting.OffsetY: panel.VisorOffsetY = Math.Clamp(panel.VisorOffsetY + offset, -0.3f, 0.3f); break;
                case VisorVrSetting.OffsetZ: panel.VisorOffsetZ = Math.Clamp(panel.VisorOffsetZ - offset, -0.3f, 0.3f); break;
                case VisorVrSetting.SunOpacity: panel.VisorOpacity = Math.Clamp(panel.VisorOpacity + amount, 0f, 1f); break;
                case VisorVrSetting.TintOpacity: panel.VisorEndOpacity = Math.Clamp(panel.VisorEndOpacity + amount, 0f, 1f); break;
                case VisorVrSetting.StripHeight: panel.VisorCoverage = Math.Clamp(panel.VisorCoverage + amount, 0f, 1f); break;
                case VisorVrSetting.StripCurve: panel.VisorCurve = Math.Clamp(panel.VisorCurve + amount, 0f, 1f); break;
                case VisorVrSetting.Scratches: panel.VisorScratches = Math.Clamp(panel.VisorScratches + amount, 0f, 1f); break;
                case VisorVrSetting.Dirt: panel.VisorDirt = Math.Clamp(panel.VisorDirt + amount, 0f, 1f); break;
                case VisorVrSetting.Bubbles: panel.VisorBubbles = Math.Clamp(panel.VisorBubbles + amount, 0f, 1f); break;
                case VisorVrSetting.Seed: panel.VisorSeed += direction; break;
            }
        }

        private static string VisorVrSettingText(OverlayPanel panel, VisorVrSetting setting) => setting switch
        {
            VisorVrSetting.Size => $"Size {panel.VisorSize:0.00}",
            VisorVrSetting.OffsetX => $"Offset X {panel.VisorOffsetX * 100:0.0} cm",
            VisorVrSetting.OffsetY => $"Offset Y {panel.VisorOffsetY * 100:0.0} cm",
            VisorVrSetting.OffsetZ => $"Offset Z {-panel.VisorOffsetZ * 100:0.0} cm",
            VisorVrSetting.SunOpacity => $"Sun strip {panel.VisorOpacity:P0}",
            VisorVrSetting.TintOpacity => $"Glass tint {panel.VisorEndOpacity:P0}",
            VisorVrSetting.StripHeight => $"Strip height {panel.VisorCoverage:P0}",
            VisorVrSetting.StripCurve => $"Strip curve {panel.VisorCurve:P0}",
            VisorVrSetting.Scratches => $"Scratches {panel.VisorScratches:P0}",
            VisorVrSetting.Dirt => $"Dirt {panel.VisorDirt:P0}",
            VisorVrSetting.Bubbles => $"Bubbles {panel.VisorBubbles:P0}",
            _ => $"Pattern #{panel.VisorSeed}"
        };

        private string EditModeText() => _editAxisMode switch
        {
            PanelEditAxisMode.Move => Localization.T("EditMode.Mode.Move"),
            PanelEditAxisMode.Rotate => Localization.T("EditMode.Mode.Rotate"),
            PanelEditAxisMode.Settings => Localization.T("EditMode.Mode.Settings"),
            _ => Localization.T("EditMode.Mode.Scale")
        };

        private void CycleVisorSetting(int direction)
        {
            var count = Enum.GetValues<VisorVrSetting>().Length;
            _visorVrSetting = (VisorVrSetting)((((int)_visorVrSetting + direction) % count + count) % count);
        }

        private string BuildVisorVrHudText(OverlayPanel panel, bool isFine, bool isCoarse)
        {
            var panelName = panel.IsLocked ? $"{panel.Name} ({Localization.T("EditMode.LockedSuffix")})" : panel.Name;
            var speed = isFine ? Localization.T("EditMode.Speed.Fine") : isCoarse ? Localization.T("EditMode.Speed.Coarse") : Localization.T("EditMode.Speed.Normal");
            var sb = new System.Text.StringBuilder();
            sb.AppendLine(Localization.T("EditMode.Vr.Title"));
            sb.AppendLine(string.Format(Localization.T("EditMode.Vr.PanelLine"), panelName));
            sb.AppendLine(string.Format(Localization.T("EditMode.Vr.ModeSpeedLine"), EditModeText(), speed));
            if (_editAxisMode == PanelEditAxisMode.Settings)
            {
                foreach (var setting in Enum.GetValues<VisorVrSetting>())
                {
                    sb.AppendLine((setting == _visorVrSetting ? "> " : "   ") + VisorVrSettingText(panel, setting));
                }
                sb.Append(Localization.T("EditMode.Vr.VisorSettingsLegend"));
            }
            else
            {
                sb.AppendLine($"X {panel.VisorOffsetX:0.000}  Y {panel.VisorOffsetY:0.000}  Z {panel.VisorOffsetZ:0.000}");
                sb.AppendLine($"{Localization.T("EditMode.Values.Scale")} {panel.VisorSize:0.00}");
                sb.AppendLine();
                sb.Append(Localization.T("EditMode.Vr.Legend"));
            }
            return sb.ToString();
        }

        private static Shared.SetVisorParamsMessage BuildVisorParams(OverlayPanel panel)
        {
            var sun = ParseHexColor(panel.VisorColor);
            var tint = ParseHexColor(panel.VisorEndColor);
            var textColor = ParseHexColor(panel.VisorTextColor);
            return new Shared.SetVisorParamsMessage
            {
                PanelId = panel.Id,
                SunR = sun.R / 255f, SunG = sun.G / 255f, SunB = sun.B / 255f,
                SunOpacity = Math.Clamp(panel.VisorOpacity, 0f, 1f),
                TintR = tint.R / 255f, TintG = tint.G / 255f, TintB = tint.B / 255f,
                TintOpacity = Math.Clamp(panel.VisorEndOpacity, 0f, 1f),
                StripHeight = Math.Clamp(panel.VisorCoverage, 0f, 1f),
                StripCurve = Math.Clamp(panel.VisorCurve, 0f, 1f),
                Scratches = Math.Clamp(panel.VisorScratches, 0f, 1f),
                Dirt = Math.Clamp(panel.VisorDirt, 0f, 1f),
                Bubbles = Math.Clamp(panel.VisorBubbles, 0f, 1f),
                Seed = unchecked((uint)panel.VisorSeed),
                OffsetX = Math.Clamp(panel.VisorOffsetX, -0.3f, 0.3f),
                OffsetY = Math.Clamp(panel.VisorOffsetY, -0.3f, 0.3f),
                OffsetZ = Math.Clamp(panel.VisorOffsetZ, -0.3f, 0.3f),
                Size = Math.Clamp(panel.VisorSize, 0.3f, 3f),
                TextR = textColor.R / 255f, TextG = textColor.G / 255f, TextB = textColor.B / 255f,
                TextOpacity = Math.Clamp(panel.VisorTextOpacity, 0f, 1f),
                TextSize = Math.Clamp(panel.VisorTextSize, 0f, 1f),
                TextBlur = Math.Clamp(panel.VisorTextBlur, 0f, 1f),
                OpenAngleDeg = Math.Clamp(panel.VisorOpenAngle, 10f, 120f),
                EdgeCurve = Math.Clamp(panel.VisorEdgeCurve, 0f, 1.5f),
                Text = (panel.VisorText ?? string.Empty).Length > 63 ? panel.VisorText![..63] : panel.VisorText ?? string.Empty,
                FontName = (panel.VisorTextFont ?? "Arial").Length > 31 ? panel.VisorTextFont![..31] : panel.VisorTextFont ?? "Arial",
                Bold = panel.VisorTextBold,
                Italic = panel.VisorTextItalic,
            };
        }

        private static System.Drawing.Color ParseHexColor(string? hex)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(hex))
                {
                    return System.Drawing.ColorTranslator.FromHtml(hex.StartsWith('#') ? hex : "#" + hex);
                }
            }
            catch
            {
                // Fall through to black for unparsable values.
            }

            return System.Drawing.Color.Black;
        }

        private void NewVisorSeedButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement { Tag: OverlayPanel panel })
            {
                return;
            }

            panel.VisorSeed = Random.Shared.Next(1, 65536);
        }

        /// <summary>
        /// Opens the native color picker to edit either the visor's start
        /// (top) or end (bottom) tint color. Which one is determined by the
        /// button's CommandParameter ("Start" or "End"), while Tag carries
        /// the panel as usual.
        /// </summary>
        private void PickVisorColorButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement { Tag: OverlayPanel panel } element)
            {
                return;
            }

            var target = element.GetValue(System.Windows.Controls.Primitives.ButtonBase.CommandParameterProperty) as string;
            var isEndColor = string.Equals(target, "End", StringComparison.Ordinal);
            var isTextColor = string.Equals(target, "Text", StringComparison.Ordinal);
            var currentHex = isTextColor ? panel.VisorTextColor : isEndColor ? panel.VisorEndColor : panel.VisorColor;

            using var dialog = new System.Windows.Forms.ColorDialog
            {
                FullOpen = true,
                AnyColor = true
            };

            try
            {
                var current = System.Drawing.ColorTranslator.FromHtml(
                    currentHex.StartsWith('#') ? currentHex : "#" + currentHex);
                dialog.Color = current;
            }
            catch
            {
                // Keep the dialog's own default if the current value can't be parsed.
            }

            if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                var c = dialog.Color;
                var hex = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
                if (isTextColor)
                {
                    panel.VisorTextColor = hex;
                }
                else if (isEndColor)
                {
                    panel.VisorEndColor = hex;
                }
                else
                {
                    panel.VisorColor = hex;
                }
            }
        }

        private void BrowseHousingLogoButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement { Tag: OverlayPanel panel })
            {
                return;
            }

            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "Logo images|*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff|All files|*.*",
                CheckFileExists = true
            };

            if (dialog.ShowDialog(this) == true)
            {
                panel.HousingLogoPath = dialog.FileName;
            }
        }

        private void PickHousingColorButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement { Tag: OverlayPanel panel })
            {
                return;
            }

            using var dialog = new System.Windows.Forms.ColorDialog
            {
                FullOpen = true,
                AnyColor = true,
                Color = ParseHexColor(panel.HousingColor)
            };

            if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                var c = dialog.Color;
                panel.HousingColor = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
            }
        }

        private void Panel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (sender is not OverlayPanel panel)
            {
                return;
            }

            switch (e.PropertyName)
            {
                case nameof(OverlayPanel.PositionX):
                case nameof(OverlayPanel.PositionY):
                case nameof(OverlayPanel.PositionZ):
                case nameof(OverlayPanel.PitchDeg):
                case nameof(OverlayPanel.YawDeg):
                case nameof(OverlayPanel.RollDeg):
                case nameof(OverlayPanel.WidthMeters):
                case nameof(OverlayPanel.HeightMeters):
                case nameof(OverlayPanel.OnlyShowInCar):
                    RefreshCockpitVisibility();
                    PushTransform(panel);
                    SaveSettings();
                    break;
                case nameof(OverlayPanel.IsEnabled):
                case nameof(OverlayPanel.HeadLocked):
                case nameof(OverlayPanel.OpaqueBackground):
                    PushTransform(panel);
                    SaveSettings();
                    break;
                case nameof(OverlayPanel.SourceType):
                    if (panel.SourceType == PanelSourceType.Visor)
                    {
                        if (Panels.Any(p => p != panel && p.SourceType == PanelSourceType.Visor))
                        {
                            // Only one helmet/visor per profile.
                            StatusText.Text = Localization.Instance["Helmet.OnlyOne"];
                            panel.SourceType = PanelSourceType.TestPattern;
                            return;
                        }

                        // A visor always moves with the head.
                        panel.HeadLocked = true;
                    }
                    // Clear the native panel state (e.g. the visor flag)
                    // before the new source starts.
                    _ipcClient?.RemovePanel(panel.Id);
                    PushTransform(panel);
                    goto case nameof(OverlayPanel.ImagePath);
                case nameof(OverlayPanel.WindowHandle):
                case nameof(OverlayPanel.Url):
                case nameof(OverlayPanel.ImagePath):
                case nameof(OverlayPanel.SystemShowFrameTiming):
                case nameof(OverlayPanel.VisorColor):
                case nameof(OverlayPanel.VisorOpacity):
                case nameof(OverlayPanel.VisorEndColor):
                case nameof(OverlayPanel.VisorEndOpacity):
                case nameof(OverlayPanel.VisorCoverage):
                case nameof(OverlayPanel.VisorCurve):
                case nameof(OverlayPanel.VisorScratches):
                case nameof(OverlayPanel.VisorDirt):
                case nameof(OverlayPanel.VisorBubbles):
                case nameof(OverlayPanel.VisorSeed):
                case nameof(OverlayPanel.VisorOffsetX):
                case nameof(OverlayPanel.VisorOffsetY):
                case nameof(OverlayPanel.VisorOffsetZ):
                case nameof(OverlayPanel.VisorSize):
                case nameof(OverlayPanel.VisorText):
                case nameof(OverlayPanel.VisorTextColor):
                case nameof(OverlayPanel.VisorTextOpacity):
                case nameof(OverlayPanel.VisorTextSize):
                case nameof(OverlayPanel.VisorTextBlur):
                case nameof(OverlayPanel.VisorOpenAngle):
                case nameof(OverlayPanel.VisorEdgeCurve):
                case nameof(OverlayPanel.VisorTextFont):
                case nameof(OverlayPanel.VisorTextBold):
                case nameof(OverlayPanel.VisorTextItalic):
                    if (panel.SourceType == PanelSourceType.Visor && e.PropertyName != nameof(OverlayPanel.SourceType))
                    {
                        // Parameter tweaks only need a params update, no source restart.
                        _ipcClient?.SetVisorParams(BuildVisorParams(panel));
                        UpdateEditModeHud();
                        SaveSettings();
                        break;
                    }
                    if (_ipcClient is not null)
                    {
                        _ = RestartPanelSourceAsync(panel);
                    }
                    SaveSettings();
                    break;
                case nameof(OverlayPanel.Name):
                    SaveSettings();
                    break;
                case nameof(OverlayPanel.HousingEnabled):
                case nameof(OverlayPanel.HousingBezelWidthMm):
                case nameof(OverlayPanel.HousingBezelTopMm):
                case nameof(OverlayPanel.HousingBezelBottomMm):
                case nameof(OverlayPanel.HousingBezelLeftMm):
                case nameof(OverlayPanel.HousingBezelRightMm):
                case nameof(OverlayPanel.HousingLogoPath):
                case nameof(OverlayPanel.HousingLogoPosition):
                case nameof(OverlayPanel.HousingLogoWidthMm):
                case nameof(OverlayPanel.HousingDepthMm):
                case nameof(OverlayPanel.HousingDisplayRecessMm):
                case nameof(OverlayPanel.HousingColor):
                case nameof(OverlayPanel.HousingRoughness):
                case nameof(OverlayPanel.HousingMetallic):
                case nameof(OverlayPanel.HousingCornerRadiusMm):
                case nameof(OverlayPanel.HousingRenderMode):
                case nameof(OverlayPanel.HousingRenderScale):
                case nameof(OverlayPanel.HousingMotionEnabled):
                case nameof(OverlayPanel.HousingMotionStrength):
                case nameof(OverlayPanel.HousingLedsEnabled):
                case nameof(OverlayPanel.HousingLedShape):
                case nameof(OverlayPanel.HousingLedSize):
                case nameof(OverlayPanel.HousingLedCount):
                case nameof(OverlayPanel.HousingLedStart):
                case nameof(OverlayPanel.HousingLedBrightness):
                case nameof(OverlayPanel.HousingLedWidth):
                case nameof(OverlayPanel.HousingLedReverse):
                case nameof(OverlayPanel.HousingLedTopEnabled):
                case nameof(OverlayPanel.HousingLedBottomEnabled):
                case nameof(OverlayPanel.HousingLedBottomCount):
                case nameof(OverlayPanel.HousingLedBottomStart):
                case nameof(OverlayPanel.HousingLedBottomReverse):
                case nameof(OverlayPanel.HousingLedLeftEnabled):
                case nameof(OverlayPanel.HousingLedLeftCount):
                case nameof(OverlayPanel.HousingLedLeftStart):
                case nameof(OverlayPanel.HousingLedLeftReverse):
                case nameof(OverlayPanel.HousingLedRightEnabled):
                case nameof(OverlayPanel.HousingLedRightCount):
                case nameof(OverlayPanel.HousingLedRightStart):
                case nameof(OverlayPanel.HousingLedRightReverse):
                    _ipcClient?.SetHousingParams(BuildHousingParams(panel));
                    PushHousingLeds(panel);
                    SaveSettings();
                    break;
                case nameof(OverlayPanel.HousingProfileName):
                    _ipcClient?.SetHousingProfile(panel.Id, HousingProfile.Find(panel.HousingProfileName));
                    SaveSettings();
                    break;
            }
        }

        private void RefreshCockpitVisibility()
        {
            if (!Panels.Any(p => p.SourceType != PanelSourceType.Visor && p.OnlyShowInCar))
            {
                _cockpitMonitor.Reset();
                return;
            }
            if (!_cockpitMonitor.Poll(OverlayIpcClient.AppendAppLogEntry)) return;
            foreach (var panel in Panels.Where(p => p.SourceType != PanelSourceType.Visor && p.OnlyShowInCar))
                PushTransform(panel);
        }

        private void PushTransform(OverlayPanel panel)
        {
            _ipcClient?.SetPanelTransform(
                panel.Id,
                panel.IsEnabled && (panel.SourceType == PanelSourceType.Visor || !panel.OnlyShowInCar || _cockpitMonitor.IsInCar),
                panel.PositionX, panel.PositionY, panel.PositionZ,
                panel.PitchDeg, panel.YawDeg, panel.RollDeg,
                panel.WidthMeters,
                panel.HeightMeters,
                panel.HeadLocked,
                panel.OpaqueBackground,
                nonInteractive: panel.SourceType == PanelSourceType.Visor);
            _ipcClient?.SetHousingProfile(panel.Id, HousingProfile.Find(panel.HousingProfileName));
            _ipcClient?.SetHousingParams(BuildHousingParams(panel));
            PushHousingLeds(panel);
        }

        private void PushHousingLeds(OverlayPanel panel)
        {
            bool leds = panel.HousingLedsEnabled && panel.SourceType != PanelSourceType.Visor;
            static Shared.HousingLedEdge Edge(bool active, int count, int start, bool reverse) => new()
            {
                Enabled = active,
                Count = (byte)Math.Clamp(Math.Min(count, 257 - start), 0, 64),
                FirstIndex = (ushort)(start - 1),
                Reverse = reverse
            };
            _ipcClient?.SetHousingLeds(new Shared.SetHousingLedsMessage
            {
                PanelId = panel.Id,
                Top = Edge(leds && panel.HousingLedTopEnabled, panel.HousingLedCount, panel.HousingLedStart, panel.HousingLedReverse),
                Bottom = Edge(leds && panel.HousingLedBottomEnabled, panel.HousingLedBottomCount, panel.HousingLedBottomStart, panel.HousingLedBottomReverse),
                Left = Edge(leds && panel.HousingLedLeftEnabled, panel.HousingLedLeftCount, panel.HousingLedLeftStart, panel.HousingLedLeftReverse),
                Right = Edge(leds && panel.HousingLedRightEnabled, panel.HousingLedRightCount, panel.HousingLedRightStart, panel.HousingLedRightReverse),
                Brightness = panel.HousingLedBrightness,
                Width = panel.HousingLedWidth,
                Shape = (byte)panel.HousingLedShape,
                Size = panel.HousingLedSize
            });
            }

        private static Shared.SetHousingParamsMessage BuildHousingParams(OverlayPanel panel)
        {
            var color = ParseHexColor(panel.HousingColor);
            return new Shared.SetHousingParamsMessage
            {
                PanelId = panel.Id,
                Enabled = panel.HousingEnabled && panel.SourceType != PanelSourceType.Visor,
                Style = 0,
                BezelWidthMm = Math.Clamp(panel.HousingBezelWidthMm, 1f, 100f),
                DepthMm = Math.Clamp(panel.HousingDepthMm, 2f, 200f),
                DisplayRecessMm = Math.Clamp(panel.HousingDisplayRecessMm, 0f, 20f),
                ColorR = color.R / 255f, ColorG = color.G / 255f, ColorB = color.B / 255f,
                Roughness = Math.Clamp(panel.HousingRoughness, 0.05f, 1f),
                Metallic = Math.Clamp(panel.HousingMetallic, 0f, 1f),
                CornerRadiusMm = Math.Clamp(panel.HousingCornerRadiusMm, 0f, 50f),
                BezelTopMm = panel.HousingBezelTopMm,
                BezelBottomMm = panel.HousingBezelBottomMm,
                BezelLeftMm = panel.HousingBezelLeftMm,
                BezelRightMm = panel.HousingBezelRightMm,
                LogoPosition = (byte)panel.HousingLogoPosition,
                LogoWidthMm = panel.HousingLogoWidthMm,
                LogoPath = panel.HousingLogoPath.Length < Shared.SetHousingParamsMessage.LogoPathLength
                    ? panel.HousingLogoPath : panel.HousingLogoPath[..(Shared.SetHousingParamsMessage.LogoPathLength - 1)],
                RenderMode = (byte)((panel.HousingLedsEnabled ||
                    (panel.HousingLogoPosition != Models.HousingLogoPosition.None && !string.IsNullOrWhiteSpace(panel.HousingLogoPath))) &&
                    panel.HousingRenderMode == HousingRenderMode.Quads
                    ? HousingRenderMode.Mesh : panel.HousingRenderMode),
                RenderScale = Math.Clamp(panel.HousingRenderScale, 0.5f, 1f),
                MotionEnabled = panel.HousingMotionEnabled,
                MotionStrength = panel.HousingMotionStrength,
            };
        }

        private async Task RestartPanelSourceAsync(OverlayPanel panel)
        {
            if (_panelSources.TryGetValue(panel.Id, out var existingSource))
            {
                existingSource.Dispose();
                _panelSources.Remove(panel.Id);
            }

            await StartPanelSourceAsync(panel);
        }

        private async Task StartPanelSourceAsync(OverlayPanel panel)
        {
            if (_ipcClient is null)
            {
                return;
            }

            IOverlaySource source;
            if (panel.SourceType == PanelSourceType.TestPattern)
            {
                var testSource = new TestPatternSource();
                testSource.Start();
                source = testSource;
            }
            else if (panel.SourceType == PanelSourceType.WebDashboard)
            {
                if (string.IsNullOrWhiteSpace(panel.Url))
                {
                    return;
                }

                // Render at a resolution matching the panel's physical
                // aspect ratio (WidthMeters/HeightMeters) instead of a fixed
                // square, otherwise the dashboard is stretched to fit the
                // quad and no longer matches the source's real proportions.
                var (renderWidth, renderHeight) = ComputeDashboardRenderResolution(panel);

                var webSource = new WebDashboardSource();
                await webSource.StartAsync(panel.Url, renderWidth, renderHeight);
                source = webSource;
            }
            else if (panel.SourceType == PanelSourceType.Image)
            {
                if (string.IsNullOrWhiteSpace(panel.ImagePath) || !File.Exists(panel.ImagePath))
                {
                    return;
                }

                // Unlike WindowCapture/WebDashboard (which keep pushing
                // frames on an ongoing capture/render loop), the image
                // source renders its single frame synchronously inside
                // Start(). Subscribe to FrameArrived *before* calling Start()
                // here, otherwise that one-and-only frame fires with no
                // listener attached yet and is silently lost, so the native
                // layer never receives a texture and nothing is drawn in VR.
                var imageSource = new ImageOverlaySource();
                imageSource.FrameArrived += (sharedHandleName, width, height) => _ipcClient?.UpdateFrame(panel.Id, sharedHandleName, width, height);
                imageSource.Start(panel.ImagePath);
                source = imageSource;
                _panelSources[panel.Id] = source;
                return;
            }
            else if (panel.SourceType == PanelSourceType.System)
            {
                var systemSource = new SystemOverlaySource(panel, () => _ipcClient);
                systemSource.FrameArrived += (sharedHandleName, width, height) => _ipcClient?.UpdateFrame(panel.Id, sharedHandleName, width, height);
                try
                {
                    systemSource.Start();
                }
                catch
                {
                    systemSource.Dispose();
                    throw;
                }
                _panelSources[panel.Id] = systemSource;
                return;
            }
            else if (panel.SourceType == PanelSourceType.Visor)
            {
                // Rendered natively per eye (NativeLayer/VisorRenderer.cpp);
                // only the look is sent, no texture source is needed.
                try
                {
                    _ipcClient.SetVisorParams(BuildVisorParams(panel));
                    OverlayIpcClient.AppendAppLogEntry($"Visor params sent (enabled={panel.IsEnabled}, sun={panel.VisorOpacity:0.00}, text='{panel.VisorText}').");
                }
                catch (Exception ex)
                {
                    OverlayIpcClient.AppendAppLogEntry($"Sending visor params failed: {ex}");
                }
                return;
            }
            else
            {
                if (panel.WindowHandle == IntPtr.Zero)
                {
                    return;
                }

                var windowSource = new WindowCapture();
                windowSource.Start(panel.WindowHandle);
                source = windowSource;
            }

            source.FrameArrived += (sharedHandleName, width, height) => _ipcClient?.UpdateFrame(panel.Id, sharedHandleName, width, height);
            _panelSources[panel.Id] = source;
        }

        /// <summary>
        /// Picks a CEF off-screen render resolution matching the panel's
        /// physical aspect ratio (<see cref="OverlayPanel.WidthMeters"/> /
        /// <see cref="OverlayPanel.HeightMeters"/>), capping the longer edge
        /// at 1024px so the browser doesn't render an unnecessarily large
        /// (VRAM/perf-costly) surface. Without this, a fixed 1024x1024
        /// render target gets stretched non-uniformly onto the panel's quad
        /// whenever its aspect ratio isn't 1:1, distorting the dashboard.
        /// </summary>
        private static (int Width, int Height) ComputeDashboardRenderResolution(OverlayPanel panel)
        {
            const int maxEdge = 1024;

            var aspect = panel.HeightMeters > 0
                ? panel.WidthMeters / panel.HeightMeters
                : 1f;

            if (aspect <= 0 || float.IsNaN(aspect) || float.IsInfinity(aspect))
            {
                aspect = 1f;
            }

            int width, height;
            if (aspect >= 1f)
            {
                width = maxEdge;
                height = Math.Max(1, (int)Math.Round(maxEdge / aspect));
            }
            else
            {
                height = maxEdge;
                width = Math.Max(1, (int)Math.Round(maxEdge * aspect));
            }

            return (width, height);
        }

        private void LearnResetButton_Click(object sender, RoutedEventArgs e)
        {
            if (_resetButtonBinding.IsLearning)
            {
                _resetButtonBinding.CancelLearning();
                LearnResetButton.Content = "Assign button…";
                ResetBindingStatusText.Text = "Assignment cancelled.";
                return;
            }

            ResetBindingStatusText.Text = "Please press the desired button now…";
            LearnResetButton.Content = "Abbrechen";
            _resetButtonBinding.StartLearning();
        }

        private void RemoveResetBindingButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button { Tag: ResetBindingRow row })
            {
                _resetButtonBinding.RemoveBinding(row.Index);
                RefreshResetBindingRows();
                SaveSettings();
            }
        }

        /// <summary>Opens/closes the helmet visor (toggles all visor panels), e.g. from a wheel button.</summary>
        private void ToggleVisor()
        {
            var visors = Panels.Where(p => p.SourceType == PanelSourceType.Visor).ToList();
            if (visors.Count == 0)
            {
                return;
            }

            var open = visors.Any(p => p.IsEnabled);
            foreach (var visor in visors)
            {
                visor.IsEnabled = !open;
            }
        }

        private void LearnVisorToggleButton_Click(object sender, RoutedEventArgs e)
        {
            if (_visorToggleBinding.IsLearning)
            {
                _visorToggleBinding.CancelLearning();
                LearnVisorToggleButton.Content = Localization.T("Global.VrReset.Learn");
                RefreshVisorToggleBindingRows();
                return;
            }

            VisorToggleBindingStatusText.Text = "Please press the desired button now…";
            VisorToggleBindingStatusText.Visibility = Visibility.Visible;
            LearnVisorToggleButton.Content = "Cancel";
            _visorToggleBinding.StartLearning();
        }

        private void RemoveVisorToggleBindingButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button { Tag: ResetBindingRow row })
            {
                _visorToggleBinding.RemoveBinding(row.Index);
                RefreshVisorToggleBindingRows();
                SaveSettings();
            }
        }

        private void ManualVisorToggleButton_Click(object sender, RoutedEventArgs e) => ToggleVisor();

        private void RefreshVisorToggleBindingRows()
        {
            VisorToggleBindingRows.Clear();
            var bindings = _visorToggleBinding.Bindings;
            for (var i = 0; i < bindings.Count; i++)
            {
                VisorToggleBindingRows.Add(new ResetBindingRow(i, bindings[i].DeviceName, bindings[i].ButtonIndex));
            }

            VisorToggleBindingStatusText.Text = bindings.Count == 0 ? "No button assigned." : string.Empty;
            VisorToggleBindingStatusText.Visibility = bindings.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>Rebuilds <see cref="ResetBindingRows"/> from the current <see cref="ResetButtonBinding"/> state.</summary>
        private void RefreshResetBindingRows()
        {
            ResetBindingRows.Clear();
            var bindings = _resetButtonBinding.Bindings;
            for (var i = 0; i < bindings.Count; i++)
            {
                ResetBindingRows.Add(new ResetBindingRow(i, bindings[i].DeviceName, bindings[i].ButtonIndex));
            }

            ResetBindingStatusText.Text = bindings.Count == 0 ? "No button assigned." : string.Empty;
            ResetBindingStatusText.Visibility = bindings.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ManualResetButton_Click(object sender, RoutedEventArgs e)
        {
            _ipcClient?.Recenter();
            StatusText.Text = "VR reset.";
        }

        private static string GetNudgeActionLabel(NudgeAction action) => action switch
        {
            NudgeAction.MoveXNeg => "X -",
            NudgeAction.MoveXPos => "X +",
            NudgeAction.MoveYNeg => "Y -",
            NudgeAction.MoveYPos => "Y +",
            NudgeAction.MoveZNeg => "Z -",
            NudgeAction.MoveZPos => "Z +",
            NudgeAction.PitchNeg => "Pitch -",
            NudgeAction.PitchPos => "Pitch +",
            NudgeAction.YawNeg => "Yaw -",
            NudgeAction.YawPos => "Yaw +",
            NudgeAction.RollNeg => "Roll -",
            NudgeAction.RollPos => "Roll +",
            NudgeAction.NextPanel => "Next panel",
            NudgeAction.PrevPanel => "Previous panel",
            NudgeAction.ToggleStepSize => "Switch step size",
            NudgeAction.ScaleUp => "Zoom +",
            NudgeAction.ScaleDown => "Zoom -",
            _ => action.ToString()
        };

        private void InitializeNudgeActionRows()
        {
            NudgeActionRows.Clear();
            foreach (NudgeAction action in Enum.GetValues<NudgeAction>())
            {
                NudgeActionRows.Add(new NudgeActionRow(action, GetNudgeActionLabel(action)));
            }
        }

        private void LearnNudgeBindingButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement { Tag: NudgeAction action })
            {
                return;
            }

            if (_panelNudgeController.IsLearning)
            {
                _panelNudgeController.CancelLearning();
                NudgeStatusText.Text = "Assignment cancelled.";
                return;
            }

            NudgeStatusText.Text = $"Please press the button for \"{GetNudgeActionLabel(action)}\" now…";
            _panelNudgeController.StartLearning(action);
        }

        private void ClearNudgeBindingButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement { Tag: NudgeAction action })
            {
                return;
            }

            _panelNudgeController.Unbind(action);
            var row = NudgeActionRows.FirstOrDefault(r => r.Action == action);
            if (row is not null)
            {
                row.StatusText = "No button assigned.";
            }

            SaveSettings();
        }

        /// <summary>
        /// Forwards a VR controller thumbstick nudge (see
        /// NativeLayer/ControllerInput.cpp) to the same ApplyNudgeAction
        /// pipeline used for DirectInput wheel/gamepad bindings. Raised on
        /// the IPC read thread, so marshal to the UI thread.
        /// </summary>
        private void OnControllerNudgeActionReceived(NudgeAction action)
        {
            Dispatcher.Invoke(() => ApplyNudgeAction(action));
        }

        /// <summary>
        /// Auto-activates edit mode as soon as a VR controller grabs a
        /// panel, and selects that panel as the active nudge target.
        /// Without this, moving a panel via the controller while edit mode
        /// is off leaves the app looking "stuck"/unresponsive in VR, since
        /// the edit-mode HUD/highlight and nudge pipeline are normally only
        /// active once the user explicitly toggles edit mode. Raised on the
        /// IPC read thread, so marshal to the UI thread.
        /// </summary>
        private void OnControllerGrabStarted(Guid panelId)
        {
            Dispatcher.Invoke(() =>
            {
                var panel = Panels.FirstOrDefault(p => p.Id == panelId);
                if (panel is null)
                {
                    return;
                }

                // Grabbing a panel in VR is an explicit intent to move it,
                // so unlock it automatically.
                panel.IsLocked = false;

                if (!_isEditModeActive)
                {
                    EditModeToggleCheckBox.IsChecked = true;
                }

                ActiveNudgePanelComboBox.SelectedItem = panel;
                UpdateEditModeHud();
            });
        }

        /// <summary>
        /// Applies the final panel transform
        /// after a VR controller grab ended, so the corresponding
        /// <see cref="OverlayPanel"/> (and, via its bindings, the UI and
        /// eventual profile persistence) reflect the new position. Raised
        /// on the IPC read thread, so marshal to the UI thread.
        /// </summary>
        private void OnControllerPanelTransformUpdated(Guid panelId, float posX, float posY, float posZ, float rotDegX, float rotDegY, float rotDegZ)
        {
            Dispatcher.Invoke(() =>
            {
                var panel = Panels.FirstOrDefault(p => p.Id == panelId);
                if (panel is null || panel.IsLocked)
                {
                    return;
                }

                panel.PositionX = posX;
                panel.PositionY = posY;
                panel.PositionZ = posZ;
                panel.PitchDeg = rotDegX;
                panel.YawDeg = rotDegY;
                panel.RollDeg = rotDegZ;

                // The active profile is re-applied on the next session
                // (auto-load), so persist the moved panel there as well;
                // otherwise the global settings get overwritten by the
                // profile's stale panel positions.
                SaveActiveProfilePanels();
            });
        }

        /// <summary>
        /// Writes panel changes to the detected car's profile during a session,
        /// or to the loaded profile when no simulation is running.
        /// </summary>
        private void SaveActiveProfilePanels()
        {
            if (_isApplyingProfile)
            {
                return;
            }

            var target = _wasSimRunning
                ? _activeCarIdentity?.FindExactProfile(Profiles)
                : Profiles.FirstOrDefault(p => p.Id == _lastAutoLoadedProfileId);
            if (target is null)
            {
                return;
            }

            target.Panels = Panels.Select(PanelSettings.FromPanel).ToList();
            if (!ProfileStore.Save(Profiles.ToList()))
                ProfileStatusText.Text = "Could not save panel changes to the profile. Check the application log.";
        }

        /// <summary>
        /// Applies a single controller-nudge action to the currently
        /// selected, unlocked panel (or advances the panel selection /
        /// toggles the step size), giving immediate feedback in the headset
        /// without needing to look at the desktop app.
        /// </summary>
        private void ApplyNudgeAction(NudgeAction action)
        {
            if (action == NudgeAction.ToggleStepSize)
            {
                _nudgeStepIndex = (_nudgeStepIndex + 1) % NudgeStepSizes.Length;
                NudgeStepSizeText.Text = _nudgeStepIndex switch
                {
                    0 => "fein",
                    1 => "mittel",
                    _ => "grob"
                };
                return;
            }

            if (action == NudgeAction.NextPanel || action == NudgeAction.PrevPanel)
            {
                var regularPanels = Panels.Where(p => !p.IsFixed).ToList();
                if (regularPanels.Count == 0)
                {
                    return;
                }

                var currentIndex = ActiveNudgePanelComboBox.SelectedItem is OverlayPanel current
                    ? regularPanels.IndexOf(current)
                    : -1;

                var delta = action == NudgeAction.NextPanel ? 1 : -1;

                // Skip locked panels while cycling, so the user doesn't
                // accidentally land on (and then nudge) a panel they've
                // explicitly locked to protect from edits.
                for (var i = 0; i < regularPanels.Count; i++)
                {
                    currentIndex = ((currentIndex + delta) % regularPanels.Count + regularPanels.Count) % regularPanels.Count;
                    if (!regularPanels[currentIndex].IsLocked)
                    {
                        ActiveNudgePanelComboBox.SelectedItem = regularPanels[currentIndex];
                        return;
                    }
                }

                return;
            }

            if (action is NudgeAction.NextSetting or NudgeAction.PrevSetting)
            {
                if (_editAxisMode == PanelEditAxisMode.Settings &&
                    ActiveNudgePanelComboBox.SelectedItem is OverlayPanel { SourceType: PanelSourceType.Visor })
                {
                    CycleVisorSetting(action == NudgeAction.NextSetting ? 1 : -1);
                    UpdateEditModeHud();
                }
                return;
            }

            if (ActiveNudgePanelComboBox.SelectedItem is not OverlayPanel panel || panel.IsLocked)
            {
                return;
            }

            if (panel.SourceType == PanelSourceType.Visor && action is NudgeAction.ScaleUp or NudgeAction.ScaleDown)
            {
                var dir = action == NudgeAction.ScaleUp ? 1 : -1;
                if (_editAxisMode == PanelEditAxisMode.Settings)
                {
                    ApplyVisorVrSetting(panel, dir);
                }
                else
                {
                    panel.VisorSize = Math.Clamp(panel.VisorSize + dir * NudgeStepSizes[_nudgeStepIndex] * 10f, 0.3f, 3f);
                }
                return;
            }

            var positionStep = NudgeStepSizes[_nudgeStepIndex];
            var rotationStep = positionStep * 100f;

            switch (action)
            {
                case NudgeAction.MoveXNeg: panel.PositionX -= positionStep; break;
                case NudgeAction.MoveXPos: panel.PositionX += positionStep; break;
                case NudgeAction.MoveYNeg: panel.PositionY -= positionStep; break;
                case NudgeAction.MoveYPos: panel.PositionY += positionStep; break;
                case NudgeAction.MoveZNeg: panel.PositionZ -= positionStep; break;
                case NudgeAction.MoveZPos: panel.PositionZ += positionStep; break;
                case NudgeAction.PitchNeg: panel.PitchDeg -= rotationStep; break;
                case NudgeAction.PitchPos: panel.PitchDeg += rotationStep; break;
                case NudgeAction.YawNeg: panel.YawDeg -= rotationStep; break;
                case NudgeAction.YawPos: panel.YawDeg += rotationStep; break;
                case NudgeAction.RollNeg: panel.RollDeg -= rotationStep; break;
                case NudgeAction.RollPos: panel.RollDeg += rotationStep; break;
                case NudgeAction.ScaleUp: panel.Scale += positionStep * 10f; break;
                case NudgeAction.ScaleDown: panel.Scale = Math.Max(0.01f, panel.Scale - positionStep * 10f); break;
            }
        }

        private void AboutButton_Click(object sender, RoutedEventArgs e)
        {
            new Views.AboutWindow { Owner = this }.ShowDialog();
        }

        internal byte[] PreviewLedColors => _ledReceiver?.LatestColors ?? [];
        internal string PreviewLedStatus => _ledReceiverError is not null
            ? string.Format(Localization.T("Panel.Preview.LedError"), _ledReceiverError)
            : _ledReceiver is null || _ledReceiver.Completion.IsCompleted
                ? Localization.T("Panel.Preview.LedStopped")
                : Localization.T(_ledReceiver.IsReceiving ? "Panel.Preview.LiveLeds" : "Panel.Preview.NoLeds");

        private void StartLedReceiver()
        {
            if (_ledReceiver is not null && !_ledReceiver.Completion.IsCompleted) return;
            _ledReceiver?.Dispose();
            _ledReceiver = null;
            _ledReceiverError = null;
            try
            {
                var receiver = new SimHubLedReceiver(colors =>
                {
                    lock (_ledForwardLock) _ipcClient?.UpdateLedColors(colors);
                }, OverlayIpcClient.AppendAppLogEntry);
                receiver.MotionReceived += (heaveG, _) =>
                {
                    lock (_ledForwardLock) _ipcClient?.SetMotionTelemetry(heaveG);
                };
                _ledReceiver = receiver;
                OverlayIpcClient.AppendAppLogEntry($"SimHub telemetry receiver listening on localhost UDP port {SimHubLedReceiver.Port}.");
            }
            catch (System.Net.Sockets.SocketException ex)
            {
                _ledReceiverError = ex.Message;
                OverlayIpcClient.AppendAppLogEntry($"SimHub LED receiver could not start: {ex}");
            }
        }

        private void RefreshSimHubConnectionStatus()
        {
            SimHubBridgeConnectionStatusText.Text = _ledReceiverError is not null
                ? $"LED receiver unavailable: {_ledReceiverError}. Check whether another HUD instance is running, then choose Check again."
                : _ledReceiver is null || _ledReceiver.Completion.IsCompleted
                    ? "LED receiver stopped. Check the app log and choose Check again."
                    : !_ledReceiver.IsReceiving
                        ? Localization.T("SimHubBridge.NoData")
                        : _ledReceiver.MotionError is { } motionError
                            ? motionError
                        : !_ledReceiver.IsReceivingMotion
                            ? Localization.T("SimHubBridge.MotionMissing")
                            : _ledReceiver.HasActiveMotionTelemetry
                                ? Localization.T("SimHubBridge.TelemetryActive")
                                : Localization.T("SimHubBridge.WaitingForSession");
        }

        private void RefreshSimHubBridgeStatus()
        {
            try
            {
                var directory = _simHubDirectory ?? SimHubBridgeInstaller.FindInstallDirectory();
                var valid = directory is not null && SimHubBridgeInstaller.IsSimHubDirectory(directory);
                SimHubDirectoryText.Text = valid ? $"SimHub folder: {directory}" : "SimHub folder not found. Choose the folder containing SimHubWPF.exe.";
                var bundled = File.Exists(SimHubBridgeInstaller.BundledPath);
                InstallSimHubBridgeButton.IsEnabled = valid && bundled;
                if (!bundled)
                    SimHubBridgeInstallStatusText.Text = "Bridge package missing from this HUD installation. Reinstall the HUD with the bridge included.";
                else if (!valid)
                    SimHubBridgeInstallStatusText.Text = "Bridge installation cannot be checked until a valid SimHub folder is selected.";
                else if (!File.Exists(Path.Combine(directory!, SimHubBridgeInstaller.FileName)))
                    SimHubBridgeInstallStatusText.Text = "Bridge not installed. Close SimHub and select Install / update bridge.";
                else if (SimHubBridgeInstaller.IsBundledVersionInstalled(directory!))
                    SimHubBridgeInstallStatusText.Text = "Bridge installed (matches this HUD package). Enable it in SimHub Plugins.";
                else
                    SimHubBridgeInstallStatusText.Text = "A different bridge version is installed. Close SimHub and select Install / update bridge to replace it.";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException)
            {
                InstallSimHubBridgeButton.IsEnabled = false;
                SimHubBridgeInstallStatusText.Text = $"Could not check the SimHub installation: {ex.Message}";
                OverlayIpcClient.AppendAppLogEntry($"SimHub bridge status check failed: {ex}");
            }
            RefreshSimHubConnectionStatus();
        }

        private void SimHubBridgeSetupButton_Click(object sender, RoutedEventArgs e)
        {
            RefreshSimHubBridgeStatus();
            GlobalSettingsPopup.IsOpen = true;
        }

        private void SettingsToggleButton_Click(object sender, RoutedEventArgs e)
        {
            if (!GlobalSettingsPopup.IsOpen) RefreshSimHubBridgeStatus();
            GlobalSettingsPopup.IsOpen = !GlobalSettingsPopup.IsOpen;
        }

        private void RefreshSimHubBridgeButton_Click(object sender, RoutedEventArgs e)
        {
            StartLedReceiver();
            RefreshSimHubBridgeStatus();
        }

        private void BrowseSimHubButton_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Select the SimHub installation folder" };
            if (dialog.ShowDialog(this) != true) return;
            if (!SimHubBridgeInstaller.IsSimHubDirectory(dialog.FolderName))
            {
                MessageBox.Show(this, "This folder must contain SimHubWPF.exe and SimHub.Plugins.dll.", "SimHub LED bridge", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            _simHubDirectory = dialog.FolderName;
            SaveSettings();
            RefreshSimHubBridgeStatus();
            GlobalSettingsPopup.IsOpen = true;
        }

        private void InstallSimHubBridgeButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var directory = _simHubDirectory ?? SimHubBridgeInstaller.FindInstallDirectory();
                if (directory is null) throw new InvalidOperationException("Select the SimHub installation folder first.");
                SimHubBridgeInstaller.Install(directory);
                OverlayIpcClient.AppendAppLogEntry($"SimHub LED bridge installed in {directory}.");
                RefreshSimHubBridgeStatus();
                MessageBox.Show(this, "Bridge installed. Start SimHub, enable 'Donutz VR HUD LEDs' in Plugins and configure its LED effects.", "SimHub LED bridge", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (UnauthorizedAccessException ex)
            {
                OverlayIpcClient.AppendAppLogEntry($"SimHub LED bridge installation requires access: {ex}");
                if (MessageBox.Show(this, "Windows denied access to the SimHub folder. Restart the HUD as administrator and select Install / update bridge again?", "Administrator rights required", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                    RestartElevated();
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or System.Security.SecurityException or ArgumentException or Win32Exception)
            {
                OverlayIpcClient.AppendAppLogEntry($"SimHub LED bridge installation failed: {ex}");
                MessageBox.Show(this, $"Bridge installation failed: {ex.Message}", "SimHub LED bridge", MessageBoxButton.OK, MessageBoxImage.Error);
                RefreshSimHubBridgeStatus();
            }
        }

        private void NativeLogToggleButton_Click(object sender, RoutedEventArgs e)
        {
            NativeLogPopup.IsOpen = !NativeLogPopup.IsOpen;
        }

        private async void OverlayStatusButton_Click(object sender, RoutedEventArgs e)
        {
            if (_ipcClient is not null)
            {
                StopOverlay();
                StatusText.Text = Localization.Instance["Overlay.Status.StoppedMessage"];
            }
            else
            {
                await StartOverlayAsync();
            }
        }

        /// <summary>
        /// Connects to the native OpenXR layer and starts all configured
        /// panels' sources. Used both by the manual overlay status/action
        /// button and by the automatic-start check in
        /// <see cref="AutoProfileTimer_TickAsync"/> once a supported
        /// simulation is detected running.
        /// </summary>
        /// <returns>True if the overlay is now connected (or already was), false if starting failed.</returns>
        private async Task<bool> StartOverlayAsync()
        {
            if (_ipcClient is not null)
            {
                // Already connected; nothing to do.
                return true;
            }

            try
            {
                if (Panels.Count == 0)
                {
                    StatusText.Text = "Please add at least one panel.";
                    SetOverlayStatus(OverlayStatus.Error);
                    return false;
                }

                if (!OpenXrLayerRegistration.IsRegistered())
                {
                    StatusText.Text = "OpenXR API layer is not registered. Please register it first.";
                    SetOverlayStatus(OverlayStatus.Error);
                    return false;
                }

                var ipcClient = new OverlayIpcClient();
                StatusText.Text = "Connecting to native OpenXR layer (e.g. in iRacing)…";
                SetOverlayStatus(OverlayStatus.Waiting);
                if (!await ipcClient.ConnectAsync())
                {
                    ipcClient.Dispose();
                    StatusText.Text = "Connection to native layer failed. Is the VR application (e.g. iRacing) already running in VR with the layer registered? " +
                        $"Native layer diagnostic log: {OverlayIpcClient.NativeLayerLogPath} (if the file does not exist, the DLL was not loaded by iRacing).";
                    SetOverlayStatus(OverlayStatus.Error);
                    return false;
                }

                lock (_ledForwardLock) _ipcClient = ipcClient;
                ipcClient.PanelTransformUpdated += OnControllerPanelTransformUpdated;
                ipcClient.ControllerNudgeActionReceived += OnControllerNudgeActionReceived;
                ipcClient.ControllerGrabStarted += OnControllerGrabStarted;
                ipcClient.SetEditModeActive(_isEditModeActive);
                RefreshCockpitVisibility();
                RefreshSpotter();

                for (var i = 0; i < Panels.Count; i++)
                {
                    await StartPanelSourceAsync(Panels[i]);
                    PushTransform(Panels[i]);
                }

                if (_isEditModeActive)
                {
                    StartEditModeVrHud();
                }

                StatusText.Text = string.Format(Localization.Instance["Overlay.Status.Connected"], RegularPanelCount);
                SetOverlayStatus(OverlayStatus.Active);
                return true;
            }
            catch (Exception ex)
            {
                StatusText.Text = $"Error starting the overlay: {ex.Message}";
                OverlayIpcClient.AppendAppLogEntry($"Starting the overlay failed: {ex}");
                StopOverlay();
                SetOverlayStatus(OverlayStatus.Error);
                return false;
            }
        }

        private void StopOverlay()
        {
            StopSpotter();
            if (_isEditModeActive)
            {
                StopEditModeVrHud();
            }

            if (_ipcClient is not null)
            {
                foreach (var panel in Panels)
                {
                    _ipcClient.RemovePanel(panel.Id);
                }
            }
            OverlayIpcClient? client;
            lock (_ledForwardLock)
            {
                client = _ipcClient;
                _ipcClient = null;
            }
            client?.Dispose();

            foreach (var source in _panelSources.Values)
            {
                source.Dispose();
            }
            _panelSources.Clear();

            SetOverlayStatus(OverlayStatus.Stopped);
        }

        /// <summary>
        /// Updates the combined overlay status/action button's color,
        /// text and enabled state to reflect the given <see cref="OverlayStatus"/>.
        /// </summary>
        private void SetOverlayStatus(OverlayStatus status)
        {
            _overlayStatus = status;

            (Brush fill, string text) = status switch
            {
                OverlayStatus.Active => (Brushes.LimeGreen, Localization.Instance["Overlay.Status.Active"]),
                OverlayStatus.Waiting => (Brushes.Gold, Localization.Instance["Overlay.Status.Waiting"]),
                OverlayStatus.Error => (Brushes.Red, Localization.Instance["Overlay.Status.Error"]),
                _ => (Brushes.Gray, Localization.Instance["Overlay.Status.Stopped"]),
            };

            OverlayStatusIndicator.Fill = fill;
            OverlayStatusButtonText.Text = text;
            OverlayStatusButton.IsEnabled = status != OverlayStatus.Waiting;
        }

        /// <summary>
        /// Intercepts the window close request (e.g. the X button) and, if
        /// "close to tray" is enabled, hides the window and keeps the app
        /// running in the background (with a tray icon to restore/exit it)
        /// instead of actually shutting down.
        /// </summary>
        protected override void OnClosing(CancelEventArgs e)
        {
            if (_closeToTray && !_isExiting)
            {
                e.Cancel = true;
                Hide();
                return;
            }

            base.OnClosing(e);
        }

        protected override void OnClosed(EventArgs e)
        {
            _updateCheckCancellation.Cancel();
            _nativeLogTimer.Stop();
            _ledStatusTimer.Stop();
            _cockpitTimer.Stop();
            _spotterTimer.Stop();
            SaveSettings();
            StopOverlay();
            _ledReceiver?.Dispose();
            _ledReceiver = null;
            _resetButtonBinding.Dispose();
            _visorToggleBinding.Dispose();
            _panelNudgeController.Dispose();
            _trayIcon?.Dispose();
            _trayIcon = null;
            base.OnClosed(e);
        }

        /// <summary>
        /// Shows the tray icon while the application is running. Double-clicking
        /// it or using its context menu's "Open" restores the window; "Exit"
        /// performs a real shutdown of the application.
        /// </summary>
        private void ShowTrayIcon()
        {
            if (_trayIcon is null)
            {
                var contextMenu = new System.Windows.Forms.ContextMenuStrip();
                contextMenu.Items.Add("Open", null, (_, _) => RestoreFromTray());
                contextMenu.Items.Add("Exit", null, (_, _) => ExitFromTray());

                var exePath = Assembly.GetExecutingAssembly().Location;
                var icon = string.IsNullOrEmpty(exePath) ? null : System.Drawing.Icon.ExtractAssociatedIcon(exePath);

                _trayIcon = new System.Windows.Forms.NotifyIcon
                {
                    Icon = icon ?? System.Drawing.SystemIcons.Application,
                    Text = "Donutz VR HUD",
                    ContextMenuStrip = contextMenu,
                    Visible = false
                };
                _trayIcon.DoubleClick += (_, _) => RestoreFromTray();
            }

            _trayIcon.Visible = true;
        }

        private void RestoreFromTray()
        {
            Show();
            WindowState = WindowState.Normal;
            Activate();
        }

        private void ExitFromTray()
        {
            _isExiting = true;
            if (_trayIcon is not null)
            {
                _trayIcon.Visible = false;
            }

            Close();
        }

        private async void UpdateCheckButton_Click(object sender, RoutedEventArgs e)
        {
            await CheckForUpdatesAsync();
        }

        private async Task CheckForUpdatesAsync()
        {
            if (!UpdateCheckButton.IsEnabled || _updateCheckCancellation.IsCancellationRequested)
                return;

            UpdateCheckButton.IsEnabled = false;
            UpdateStatusText.Text = Localization.T("Update.Checking");
            try
            {
                var latest = await ReleaseUpdateChecker.GetLatestVersionAsync(_updateCheckCancellation.Token);
                var currentAssemblyVersion = Assembly.GetExecutingAssembly().GetName().Version!;
                var current = new Version(currentAssemblyVersion.Major, currentAssemblyVersion.Minor, currentAssemblyVersion.Build);
                var comparison = current.CompareTo(latest);
                var key = comparison < 0 ? "Update.Available" : comparison > 0 ? "Update.Newer" : "Update.Current";
                UpdateStatusText.Text = string.Format(Localization.T(key), latest);
            }
            catch (OperationCanceledException) when (_updateCheckCancellation.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or IOException)
            {
                OverlayIpcClient.AppendAppLogEntry($"GitHub update check failed: {ex}");
                UpdateStatusText.Text = Localization.T("Update.Failed");
            }
            finally
            {
                if (!_updateCheckCancellation.IsCancellationRequested)
                    UpdateCheckButton.IsEnabled = true;
            }
        }

        private void UpdateDownloadButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(ReleaseUpdateChecker.ReleasesUrl) { UseShellExecute = true });
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            {
                OverlayIpcClient.AppendAppLogEntry($"Opening the releases page failed: {ex}");
                UpdateStatusText.Text = string.Format(Localization.T("Update.OpenFailed"), ex.Message);
            }
        }

        // Returns the last-write timestamp of the running executable, which
        // reflects when it was actually built/linked (unlike an embedded
        // version number that only changes when manually bumped).
        private static DateTime GetBuildTimestamp()
        {
            try
            {
                var exePath = Assembly.GetExecutingAssembly().Location;
                return File.GetLastWriteTime(exePath);
            }
            catch
            {
                return DateTime.MinValue;
            }
        }
    }
}
