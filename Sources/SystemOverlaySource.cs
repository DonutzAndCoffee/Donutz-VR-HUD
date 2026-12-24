using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Donutz_VR_HUD.Models;
using Donutz_VR_HUD.OpenXR;
using NAudio.CoreAudioApi;

namespace Donutz_VR_HUD.Sources
{
    internal sealed class SystemOverlaySource : IOverlaySource
    {
        private enum MicrophoneState { Unknown, Open, Muted }

        private readonly ImageOverlaySource _image = new();
        private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
        private readonly bool _showHeadroom;
        private readonly OverlayPanel _panel;
        private readonly Func<OverlayIpcClient?>? _client;
        private MicrophoneState? _state;
        private double _lastAspect;
        private string? _lastError;

        public nint DevicePtr => _image.DevicePtr;
        public nint ContextPtr => _image.ContextPtr;
        public event Action<string, int, int>? FrameArrived;

        public SystemOverlaySource(OverlayPanel panel, Func<OverlayIpcClient?>? client = null)
        {
            _panel = panel;
            _client = client;
            _showHeadroom = panel.SystemShowFrameTiming;
            _image.FrameArrived += ForwardFrame;
            _timer.Tick += OnTick;
        }

        public void Start()
        {
            var state = ReadMicrophoneState();
            var aspect = GetPanelAspect();
            using var bitmap = DrawPanel(state, null, aspect);
            _image.Start(bitmap);
            _state = state;
            _lastAspect = aspect;
            _timer.Start();
        }

        private void ForwardFrame(string handleName, int width, int height) => FrameArrived?.Invoke(handleName, width, height);

        private void OnTick(object? sender, EventArgs e)
        {
            var state = ReadMicrophoneState();
            var aspect = GetPanelAspect();
            if (!_showHeadroom && state == _state && aspect == _lastAspect) return;
            var client = _showHeadroom ? _client?.Invoke() : null;
            var performance = client?.LatestPerformance;
            if (client?.IsConnected == true) client.RequestPerformance();
            using var bitmap = DrawPanel(state, performance, aspect);
            _image.Update(bitmap);
            _state = state;
            _lastAspect = aspect;
        }

        private MicrophoneState ReadMicrophoneState()
        {
            try
            {
                using var enumerator = new MMDeviceEnumerator();
                using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Multimedia);
                var muted = device.AudioEndpointVolume.Mute;
                if (_lastError is not null)
                    OverlayIpcClient.AppendAppLogEntry("Default microphone status is available again.");
                _lastError = null;
                return muted ? MicrophoneState.Muted : MicrophoneState.Open;
            }
            catch (COMException ex)
            {
                var error = $"0x{ex.HResult:X8}: {ex.Message}";
                if (_lastError != error)
                    OverlayIpcClient.AppendAppLogEntry($"Default microphone status unavailable: {error}");
                _lastError = error;
                return MicrophoneState.Unknown;
            }
        }

        private double GetPanelAspect()
        {
            double width = _panel.WidthMeters;
            double height = _panel.HeightMeters;
            return double.IsFinite(width) && double.IsFinite(height) && width > 0 && height > 0
                ? width / height : 1;
        }

        internal static RectangleF GetContentBounds(double panelAspect, bool showHeadroom)
        {
            const float textureWidth = 768;
            const float textureHeight = 256;
            var contentAspect = showHeadroom ? 3.0 : 1.0;
            var pixelAspect = contentAspect * textureWidth / (textureHeight * panelAspect);
            var width = (float)Math.Min(textureWidth, textureHeight * pixelAspect);
            var height = (float)Math.Min(textureHeight, textureWidth / pixelAspect);
            return new RectangleF((textureWidth - width) / 2, (textureHeight - height) / 2, width, height);
        }

        internal static Color HeadroomColor(float? usage)
        {
            if (!usage.HasValue) return Color.FromArgb(180, 180, 180);
            var percent = Math.Round((1.0 - usage.Value) * 100, MidpointRounding.AwayFromZero);
            return percent >= 20 ? Color.FromArgb(85, 230, 150)
                : percent >= 10 ? Color.FromArgb(255, 190, 65)
                : Color.FromArgb(255, 85, 85);
        }

        private Bitmap DrawPanel(MicrophoneState state, (float CpuMs, float GpuMs, float BudgetMs)? performance, double panelAspect)
        {
            var bitmap = new Bitmap(768, 256, PixelFormat.Format32bppPArgb);
            using var graphics = Graphics.FromImage(bitmap);
            graphics.Clear(Color.Transparent);
            var bounds = GetContentBounds(panelAspect, _showHeadroom);
            graphics.TranslateTransform(bounds.X, bounds.Y);
            graphics.ScaleTransform(bounds.Width / (_showHeadroom ? 768 : 256), bounds.Height / 256);
            using var indicator = DrawIndicator(state);
            graphics.DrawImage(indicator, 0, 0, 256, 256);
            if (_showHeadroom)
            {
                graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                using var font = new Font("Consolas", 36, FontStyle.Bold, GraphicsUnit.Pixel);
                using var shadow = new SolidBrush(Color.FromArgb(220, 0, 0, 0));
                DrawHeadroom(graphics, font, shadow, "CPU", Usage(performance?.CpuMs, performance?.BudgetMs), 48);
                DrawHeadroom(graphics, font, shadow, "GPU", Usage(performance?.GpuMs, performance?.BudgetMs), 135);
            }
            return bitmap;
        }

        internal static float? Usage(float? timeMs, float? budgetMs) =>
            timeMs is >= 0 && budgetMs is > 0 && float.IsFinite(timeMs.Value) && float.IsFinite(budgetMs.Value)
                ? timeMs.Value / budgetMs.Value : null;

        private static void DrawHeadroom(Graphics graphics, Font font, Brush shadow, string label, float? usage, float y)
        {
            var percent = usage.HasValue ? Math.Round((1.0 - usage.Value) * 100, MidpointRounding.AwayFromZero) : 0;
            var number = !usage.HasValue ? "--" : percent < -999 ? "<-999%" : percent.ToString("0", CultureInfo.InvariantCulture) + "%";
            var text = $"{label} FREE {number}";
            using var foreground = new SolidBrush(HeadroomColor(usage));
            graphics.DrawString(text, font, shadow, 267, y + 2);
            graphics.DrawString(text, font, foreground, 264, y);
        }

        private static Bitmap DrawIndicator(MicrophoneState state)
        {
            var bitmap = new Bitmap(256, 256, PixelFormat.Format32bppPArgb);
            using var graphics = Graphics.FromImage(bitmap);
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.Clear(Color.Transparent);
            var color = state switch
            {
                MicrophoneState.Open => Color.FromArgb(85, 230, 150),
                MicrophoneState.Muted => Color.FromArgb(255, 85, 85),
                _ => Color.FromArgb(255, 190, 65)
            };
            using var outline = new Pen(Color.FromArgb(220, 12, 16, 20), 22) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            using var foreground = new Pen(color, 12) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            using var path = new GraphicsPath();
            if (state == MicrophoneState.Unknown)
            {
                path.AddArc(88, 42, 80, 78, 195, 220);
                path.AddLine(128, 119, 128, 148);
                path.StartFigure();
                path.AddLine(128, 180, 128, 181);
            }
            else
            {
                path.AddArc(98, 36, 60, 60, 180, 180);
                path.AddLine(158, 66, 158, 123);
                path.AddArc(98, 93, 60, 60, 0, 180);
                path.CloseFigure();
                path.StartFigure();
                path.AddArc(75, 76, 106, 105, 0, 180);
                path.StartFigure();
                path.AddLine(128, 181, 128, 211);
                path.StartFigure();
                path.AddLine(100, 211, 156, 211);
                if (state == MicrophoneState.Muted)
                {
                    path.StartFigure();
                    path.AddLine(54, 48, 202, 205);
                }
            }
            graphics.DrawPath(outline, path);
            graphics.DrawPath(foreground, path);
            return bitmap;
        }

        public void Dispose()
        {
            _timer.Stop();
            _timer.Tick -= OnTick;
            _image.FrameArrived -= ForwardFrame;
            _image.Dispose();
        }
    }
}
