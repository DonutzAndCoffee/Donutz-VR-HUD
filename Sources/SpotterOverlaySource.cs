using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Donutz_VR_HUD.Sources
{
    internal sealed class SpotterOverlaySource : IDisposable
    {
        private const int Width = 768;
        private const int Height = 512;
        private readonly ImageOverlaySource _image = new();

        public event Action<string, int, int>? FrameArrived;

        public SpotterOverlaySource() => _image.FrameArrived += ForwardFrame;

        public void Start()
        {
            using var bitmap = Draw(false, false, Color.Orange, 0.35, 0.55);
            _image.Start(bitmap);
        }

        public void Update(bool left, bool right, Color color, double opacity, double width)
        {
            using var bitmap = Draw(left, right, color, opacity, width);
            _image.Update(bitmap);
        }

        private void ForwardFrame(string handle, int width, int height) => FrameArrived?.Invoke(handle, width, height);

        internal static Bitmap Draw(bool left, bool right, Color color, double opacity, double width)
        {
            opacity = double.IsFinite(opacity) ? Math.Clamp(opacity, 0, 1) : 0.35;
            width = double.IsFinite(width) ? Math.Clamp(width, 0.25, 0.8) : 0.55;
            var pixels = new byte[Width * Height * 4];
            for (int y = 0; y < Height; y++)
            {
                double vertical = 1 - Math.Abs(2.0 * y / (Height - 1) - 1);
                vertical = Math.Clamp(vertical / 0.5, 0, 1);
                vertical = vertical * vertical * (3 - 2 * vertical);
                for (int x = 0; x < Width; x++)
                {
                    double horizontal = 2.0 * x / (Width - 1) - 1;
                    if (horizontal < 0 ? !left : !right) continue;
                    double fade = Math.Clamp((Math.Abs(horizontal) - (1 - width)) / width, 0, 1);
                    fade = fade * fade * (3 - 2 * fade);
                    int alpha = (int)Math.Round(255 * opacity * fade * vertical);
                    int index = (y * Width + x) * 4;
                    pixels[index] = (byte)((color.B * alpha + 127) / 255);
                    pixels[index + 1] = (byte)((color.G * alpha + 127) / 255);
                    pixels[index + 2] = (byte)((color.R * alpha + 127) / 255);
                    pixels[index + 3] = (byte)alpha;
                }
            }
            var bitmap = new Bitmap(Width, Height, PixelFormat.Format32bppPArgb);
            var data = bitmap.LockBits(new Rectangle(0, 0, Width, Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            try
            {
                for (int y = 0; y < Height; y++)
                    Marshal.Copy(pixels, y * Width * 4, IntPtr.Add(data.Scan0, y * data.Stride), Width * 4);
            }
            finally
            {
                bitmap.UnlockBits(data);
            }
            return bitmap;
        }

        public void Dispose()
        {
            _image.FrameArrived -= ForwardFrame;
            _image.Dispose();
        }
    }
}
