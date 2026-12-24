using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using Donutz_VR_HUD.OpenXR;
using Donutz_VR_HUD.Services;
using Donutz_VR_HUD.Settings;
using Donutz_VR_HUD.Sources;

namespace Donutz_VR_HUD
{
    public partial class MainWindow
    {
        private static readonly Guid SpotterPanelId = Guid.Parse("eac32a18-65bc-4fa9-8e4d-e638d2db392a");
        private readonly DispatcherTimer _spotterTimer = new() { Interval = TimeSpan.FromMilliseconds(50) };
        private readonly IRacingSpotterMonitor _spotterMonitor = new();
        private SpotterOverlaySource? _spotterSource;
        private string _spotterColor = "#808080";
        private string? _spotterError;
        private bool _spotterControlsReady;
        private bool _spotterStopping;
        private bool _spotterRegistered;
        private bool _spotterDirty = true;
        private bool _spotterLeft;
        private bool _spotterRight;

        private void LoadSpotterSettings(AppSettings settings)
        {
            var color = settings.SpotterColor;
            if (color is null || color.Length != 7 || color[0] != '#' || !color.Skip(1).All(Uri.IsHexDigit))
            {
                OverlayIpcClient.AppendAppLogEntry("Invalid spotter color in settings; using #808080.");
                color = "#808080";
            }
            _spotterColor = color;
            SpotterColorText.Text = color;
            SpotterEnabledCheckBox.IsChecked = settings.SpotterEnabled;
            SpotterOpacitySlider.Value = double.IsFinite(settings.SpotterOpacity) ? Math.Clamp(settings.SpotterOpacity, 0.05, 0.8) : 0.35;
            SpotterWidthSlider.Value = double.IsFinite(settings.SpotterWidth) ? Math.Clamp(settings.SpotterWidth, 0.25, 0.8) : 0.55;
            SpotterFlickerCheckBox.IsChecked = settings.SpotterFlickerEnabled;
            SpotterFlickerStrengthSlider.Value = settings.SpotterFlickerFullRange && double.IsFinite(settings.SpotterFlickerStrength)
                ? Math.Clamp(settings.SpotterFlickerStrength, 0.05, 1.00) : 1.0;
            SpotterFlickerSpeedSlider.Value = double.IsFinite(settings.SpotterFlickerSpeed)
                ? Math.Clamp(settings.SpotterFlickerSpeed, 0.20, 3.00) : 0.80;
            SpotterStatusText.Text = "Start the overlay to use the spotter.";
            _spotterControlsReady = true;
        }

        private void SpotterSettings_Changed(object sender, RoutedEventArgs e)
        {
            if (!_spotterControlsReady || _spotterStopping) return;
            _spotterError = null;
            _spotterDirty = true;
            SaveSettings();
            RefreshSpotter();
        }

        private void SpotterColor_Click(object sender, RoutedEventArgs e)
        {
            using var dialog = new System.Windows.Forms.ColorDialog
            {
                FullOpen = true,
                AnyColor = true,
                Color = System.Drawing.ColorTranslator.FromHtml(_spotterColor)
            };
            if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
            _spotterColor = $"#{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}";
            SpotterColorText.Text = _spotterColor;
            _spotterDirty = true;
            SaveSettings();
            RefreshSpotter();
        }

        private void GlobalSettingsPopup_Closed(object? sender, EventArgs e)
        {
            SpotterPreviewCheckBox.IsChecked = false;
        }

        private void RefreshSpotter()
        {
            if (!_spotterControlsReady || _spotterStopping) return;
            if (SpotterEnabledCheckBox.IsChecked != true || _ipcClient is null || !_ipcClient.IsConnected)
            {
                StopSpotter();
                SpotterStatusText.Text = _spotterError ?? (SpotterEnabledCheckBox.IsChecked == true
                    ? "Start the overlay to use the spotter." : "Spotter disabled.");
                return;
            }

            try
            {
                _spotterMonitor.Poll(OverlayIpcClient.AppendAppLogEntry);
                bool preview = SpotterPreviewCheckBox.IsChecked == true;
                bool left = preview || _spotterMonitor.Left;
                bool right = preview || _spotterMonitor.Right;
                SpotterStatusText.Text = preview ? "VR preview: both sides are shown, not live traffic."
                    : _spotterMonitor.IsAvailable ? "iRacing spotter telemetry active."
                    : "iRacing spotter telemetry unavailable or off; no warning is shown.";

                _spotterRegistered = true;
                if (_spotterSource is null)
                {
                    _ipcClient.SetPanelTransform(SpotterPanelId, false, 0, 0, -4, 0, 0, 0, SpotterOverlaySource.PanelWidthMeters, 8,
                        headLocked: true, opaqueBackground: false, nonInteractive: true);
                    var source = new SpotterOverlaySource();
                    source.FrameArrived += (handle, width, height) => _ipcClient?.UpdateFrame(SpotterPanelId, handle, width, height);
                    try { source.Start(); }
                    catch
                    {
                        source.Dispose();
                        throw;
                    }
                    _spotterSource = source;
                    _spotterDirty = true;
                }

                if (_spotterDirty || left != _spotterLeft || right != _spotterRight ||
                    ((left || right) && SpotterFlickerCheckBox.IsChecked == true))
                {
                    var flickerEnabled = SpotterFlickerCheckBox.IsChecked == true;
                    var elapsed = Environment.TickCount64 / 1000.0;
                    _spotterSource.Update(left, right, System.Drawing.ColorTranslator.FromHtml(_spotterColor),
                        SpotterOpacitySlider.Value, SpotterWidthSlider.Value, flickerEnabled,
                        SpotterFlickerStrengthSlider.Value, elapsed, SpotterFlickerSpeedSlider.Value);
                    _ipcClient.SetPanelTransform(SpotterPanelId, left || right, 0, 0, -4, 0, 0, 0, SpotterOverlaySource.PanelWidthMeters, 8,
                        headLocked: true, opaqueBackground: false, nonInteractive: true);
                    _spotterLeft = left;
                    _spotterRight = right;
                    _spotterDirty = false;
                }
                _ipcClient.TransientPanelHeartbeat(SpotterPanelId);
            }
            catch (Exception ex) when (ex is IOException or ExternalException or InvalidOperationException or ArgumentException or OutOfMemoryException)
            {
                OverlayIpcClient.AppendAppLogEntry($"Peripheral spotter failed: {ex}");
                StopSpotter();
                _spotterStopping = true;
                try { SpotterEnabledCheckBox.IsChecked = false; }
                finally { _spotterStopping = false; }
                SaveSettings();
                _spotterError = $"Spotter disabled after an error: {ex.Message}";
                SpotterStatusText.Text = _spotterError;
            }
        }

        private void StopSpotter()
        {
            _spotterStopping = true;
            try
            {
                SpotterPreviewCheckBox.IsChecked = false;
                if (_spotterRegistered)
                {
                    _ipcClient?.RemovePanel(SpotterPanelId);
                    _spotterRegistered = false;
                }
                if (_spotterSource is not null)
                {
                    _spotterSource.Dispose();
                    _spotterSource = null;
                }
                _spotterMonitor.Dispose();
                _spotterLeft = false;
                _spotterRight = false;
                _spotterDirty = true;
            }
            finally { _spotterStopping = false; }
        }
    }
}
