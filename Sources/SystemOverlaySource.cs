using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Donutz_VR_HUD.OpenXR;
using Donutz_VR_HUD.Services;
using NAudio.CoreAudioApi;

namespace Donutz_VR_HUD.Sources
{
    internal sealed class SystemOverlaySource : IOverlaySource
    {
        private enum MicrophoneState { Unknown, Open, Muted }

        private readonly ImageOverlaySource _image = new();
        private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
        private readonly bool _showFrameTiming;
        private readonly Func<OverlayIpcClient?>? _client;
        private readonly IRacingPerformanceMonitor _performance = new();
        private MicrophoneState? _state;
        private string? _lastError;

        public nint DevicePtr => _image.DevicePtr;
        public nint ContextPtr => _image.ContextPtr;
        public event Action<string, int, int>? FrameArrived;

        public SystemOverlaySource(bool showFrameTiming = false, Func<OverlayIpcClient?>? client = null)
        {
            _showFrameTiming = showFrameTiming;
            _client = client;
            _image.FrameArrived += ForwardFrame;
            _timer.Tick += OnTick;
        }

        public void Start()
        {
            var state = ReadMicrophoneState();
            using var bitmap = DrawPanel(state, null, null);
            _image.Start(bitmap);
            _state = state;
            _timer.Start();
        }

        private void ForwardFrame(string handleName, int width, int height) => FrameArrived?.Invoke(handleName, width, height);

        private void OnTick(object? sender, EventArgs e)
        {
            var state = ReadMicrophoneState();
            var client = _showFrameTiming ? _client?.Invoke() : null;
            var timing = client?.LatestFrameTiming;
            if (client?.IsConnected == true) client.RequestFrameTiming();
            if (!_showFrameTiming && state == _state) return;
            var performance = _showFrameTiming ? _performance.Poll(OverlayIpcClient.AppendAppLogEntry) : null;
            using var bitmap = DrawPanel(state, timing, performance);
            _image.Update(bitmap);
            _state = state;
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

        internal static string FormatPerformance(IRacingPerformanceMonitor.Sample? sample)
        {
            if (sample is not { } value) return "iR CPU FG spare --  GPU --\niR highest --";
            var highest = Math.Max(value.Foreground, Math.Max(value.Background, value.Gpu));
            var names = new List<string>();
            if (highest - value.Foreground < 0.03f) names.Add("FG");
            if (highest - value.Background < 0.03f) names.Add("BG");
            if (highest - value.Gpu < 0.03f) names.Add("GPU");
            return string.Format(CultureInfo.InvariantCulture, "iR spare FG {0:0}% GPU {1:0}%\niR highest {2} {3:0}%",
                (1 - value.Foreground) * 100, (1 - value.Gpu) * 100, string.Join("/", names), highest * 100);
        }

        private Bitmap DrawPanel(MicrophoneState state, (float IntervalMs, float LayerMs)? timing, IRacingPerformanceMonitor.Sample? performance)
        {
            var indicator = DrawIndicator(state);
            if (!_showFrameTiming) return indicator;
            using (indicator)
            {
                var bitmap = new Bitmap(768, 256, PixelFormat.Format32bppPArgb);
                using var graphics = Graphics.FromImage(bitmap);
                graphics.Clear(Color.Transparent);
                graphics.DrawImage(indicator, 0, 0, 256, 256);
                graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                using var font = new Font("Consolas", 21, FontStyle.Bold, GraphicsUnit.Pixel);
                using var foreground = new SolidBrush(Color.White);
                using var shadow = new SolidBrush(Color.FromArgb(220, 0, 0, 0));
                var text = timing is { } value
                    ? string.Format(CultureInfo.InvariantCulture, "XR gap {0:0.0} ms  {1:0}/s\nHUD time {2:0.00} ms", value.IntervalMs, 1000 / value.IntervalMs, value.LayerMs)
                    : "XR gap -- ms  --/s\nHUD time -- ms";
                text += "\n" + FormatPerformance(performance);
                graphics.DrawString(text, font, shadow, 265, 50);
                graphics.DrawString(text, font, foreground, 263, 48);
                return bitmap;
            }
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
            _performance.Dispose();
            _image.Dispose();
        }
    }
}
