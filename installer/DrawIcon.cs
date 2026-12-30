// Draws the program's icon in the sizes of a .ico, one PNG each: compiled with the sources, run once.
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

namespace Highlate
{
    static class DrawIcon
    {
        static void Main(string[] a)
        {
            foreach (int size in new[] { 16, 20, 24, 32, 40, 48, 64, 128, 256 })
                using (Bitmap b = TrayIcon.Draw(size, true, Color.Empty)) b.Save(Path.Combine(a[0], size + ".png"), ImageFormat.Png);
        }
    }
}
