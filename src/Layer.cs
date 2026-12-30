using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Highlate
{
    // A drawing for a window with real transparency. It is a native Windows surface and not a Bitmap,
    // because on a Bitmap GDI+ blends the edges of the text with black instead of with what is below.
    class Surface : IDisposable
    {
        public readonly int Width, Height;
        public readonly Graphics Graphics;
        readonly IntPtr dc, image, old, bits;

        public Surface(int width, int height)
        {
            Width = width;
            Height = height;
            Header header = new Header { Size = 40, Width = width, Height = -height, Planes = 1, Depth = 32 };
            dc = CreateCompatibleDC(IntPtr.Zero);
            image = CreateDIBSection(dc, ref header, 0, out bits, IntPtr.Zero, 0);
            old = SelectObject(dc, image);
            Graphics = Graphics.FromHdc(dc);
        }

        public void Dispose()
        {
            Graphics.Dispose();
            SelectObject(dc, old);
            DeleteObject(image);
            DeleteDC(dc);
        }

        // Premultiplied ARGB, row by row.
        public void Edit(Action<int[]> change)
        {
            Graphics.Flush(FlushIntention.Sync);
            int[] px = new int[Width * Height];
            Marshal.Copy(bits, px, 0, px.Length);
            change(px);
            Marshal.Copy(px, 0, bits, px.Length);
        }

        public void DrawOn(Graphics g, int x, int y)
        {
            using (Bitmap view = new Bitmap(Width, Height, Width * 4, PixelFormat.Format32bppPArgb, bits)) g.DrawImageUnscaled(view, x, y);
        }

        // Makes this the whole content of a layered window.
        public void Show(Form window, Point at, double opacity)
        {
            Size size = new Size(Width, Height);
            Point source = Point.Empty;
            Blend blend = new Blend { Alpha = (byte)Math.Round(255 * opacity), Format = 1 };
            UpdateLayeredWindow(window.Handle, IntPtr.Zero, ref at, ref size, dc, ref source, 0, ref blend, 2);
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        struct Blend { public byte Op, Flags, Alpha, Format; }

        [StructLayout(LayoutKind.Sequential)]
        struct Header { public int Size, Width, Height; public short Planes, Depth; public int Compression, Bytes, X, Y, Used, Important; }

        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr item);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr item);
        [DllImport("gdi32.dll")]
        static extern IntPtr CreateDIBSection(IntPtr dc, ref Header header, uint usage, out IntPtr bits, IntPtr section, uint offset);
        [DllImport("user32.dll")]
        static extern bool UpdateLayeredWindow(IntPtr window, IntPtr screen, ref Point at, ref Size size, IntPtr dc,
            ref Point source, int key, ref Blend blend, int flags);
    }

    // Smooth corners and a soft shadow. Windows 10 gives a plain window neither: a clipped region has
    // jagged corners and the system shadow is square.
    static class Card
    {
        // Rounds the corners of a finished drawing, and makes the rest opaque: GDI text leaves holes.
        public static void Round(Surface card, float radius)
        {
            int w = card.Width, h = card.Height;
            card.Edit(delegate(int[] px)
            {
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        int i = y * w + x, a = 255;
                        if ((x < radius || x >= w - radius) && (y < radius || y >= h - radius))
                            a = (int)(255 * Math.Max(0, Math.Min(1, 0.5f - Distance(x + 0.5f, y + 0.5f, w, h, radius))));
                        px[i] = Premultiplied(px[i], a);
                    }
            });
        }

        // The shadow of a card of the given size, with "blur" pixels of margin all around.
        public static Surface Shadow(Size card, float radius, int blur, Color color, int strength)
        {
            int w = card.Width + 2 * blur, h = card.Height + 2 * blur, rgb = color.ToArgb();
            Surface shadow = new Surface(w, h);
            shadow.Edit(delegate(int[] px)
            {
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        float d = Distance(x + 0.5f - blur, y + 0.5f - blur, card.Width, card.Height, radius);
                        float t = Math.Max(0, Math.Min(1, 0.5f - d / (2f * blur)));   // 1 deep inside, 0 at the margin
                        px[y * w + x] = Premultiplied(rgb, (int)(strength * t * t * (3 - 2 * t)));
                    }
            });
            return shadow;
        }

        // Signed distance from the edge of a rounded rectangle at the origin: negative inside.
        static float Distance(float x, float y, float w, float h, float radius)
        {
            float qx = Math.Abs(x - w / 2) - w / 2 + radius, qy = Math.Abs(y - h / 2) - h / 2 + radius;
            float ox = Math.Max(qx, 0), oy = Math.Max(qy, 0);
            return (float)Math.Sqrt(ox * ox + oy * oy) + Math.Min(Math.Max(qx, qy), 0) - radius;
        }

        static int Premultiplied(int rgb, int a)
        {
            int r = ((rgb >> 16) & 255) * a / 255, g = ((rgb >> 8) & 255) * a / 255, b = (rgb & 255) * a / 255;
            return (a << 24) | (r << 16) | (g << 8) | b;
        }
    }

    // A window that floats over everything and never takes the focus.
    class FloatingForm : Form
    {
        readonly int extraStyle;

        public FloatingForm(bool clickThrough)
        {
            extraStyle = 0x08000000 | 0x80000 | 0x80 | 0x8 | (clickThrough ? 0x20 : 0);   // no activation, layered, no taskbar button, on top
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= extraStyle;
                return cp;
            }
        }

        // Asked of Windows, because Bounds keeps the old size when a drawing of another size is shown.
        // Any thread may call it.
        public bool Holds(Point at)
        {
            Edges r;
            return Visible && GetWindowRect(Handle, out r) && at.X >= r.Left && at.X < r.Right && at.Y >= r.Top && at.Y < r.Bottom;
        }

        public void PutBelow(Form other)
        {
            SetWindowPos(Handle, other.Handle, 0, 0, 0, 0, 0x1 | 0x2 | 0x10);   // same size and place, no activation
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Edges { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")]
        static extern bool GetWindowRect(IntPtr window, out Edges r);
        [DllImport("user32.dll")]
        static extern bool SetWindowPos(IntPtr window, IntPtr above, int x, int y, int w, int h, uint flags);

        protected override void WndProc(ref System.Windows.Forms.Message m)
        {
            if (m.Msg == 0x21) { m.Result = (IntPtr)3; return; }   // WM_MOUSEACTIVATE: MA_NOACTIVATE
            base.WndProc(ref m);
        }
    }
}
