using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

// What is on the desktop it runs on: Watch.exe OUT.txt [picture.png] [button to press]
static class Watch
{
    static int Main(string[] a)
    {
        using (StreamWriter o = new StreamWriter(a[0], false, Encoding.UTF8))
        {
            IntPtr main = IntPtr.Zero;
            for (int i = 0; i < 60 && main == IntPtr.Zero; i++)
            {
                EnumWindows(delegate(IntPtr w, IntPtr x) { if (IsWindowVisible(w) && Text(w).Length > 0) { o.WriteLine("window: " + Text(w)); if (Text(w) == "Highlate") main = w; } return true; }, IntPtr.Zero);
                if (main == IntPtr.Zero) Thread.Sleep(100);
            }
            if (main == IntPtr.Zero) { o.WriteLine("no window"); return 1; }
            Thread.Sleep(400);
            if (a.Length > 1 && a[1] != "-")
            {
                Box r;
                GetWindowRect(main, out r);
                using (Bitmap b = new Bitmap(r.R - r.L, r.B - r.T))
                using (Graphics g = Graphics.FromImage(b)) { IntPtr dc = g.GetHdc(); PrintWindow(main, dc, 0); g.ReleaseHdc(dc); b.Save(a[1]); }
            }
            if (a.Length > 2)
                EnumChildWindows(main, delegate(IntPtr w, IntPtr x) { if (Text(w) == a[2]) { o.WriteLine("pressed: " + a[2]); SendMessage(w, 0xF5, IntPtr.Zero, IntPtr.Zero); } return true; }, IntPtr.Zero);
        }
        return 0;
    }

    static string Text(IntPtr w) { StringBuilder s = new StringBuilder(200); GetWindowText(w, s, 200); return s.ToString(); }
    delegate bool Each(IntPtr w, IntPtr x);
    [StructLayout(LayoutKind.Sequential)] struct Box { public int L, T, R, B; }
    [DllImport("user32.dll")] static extern bool EnumWindows(Each e, IntPtr x);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr of, Each e, IntPtr x);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr w);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr w, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr w, out Box r);
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr w, IntPtr dc, int f);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr w, int m, IntPtr a, IntPtr b);
}
