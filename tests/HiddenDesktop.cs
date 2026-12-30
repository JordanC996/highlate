using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

// Runs a program on a desktop of its own, which nobody sees, and waits for it:
//   HiddenDesktop.exe NAME SECONDS program arguments...
static class HiddenDesktop
{
    static int Main(string[] a)
    {
        IntPtr desktop = CreateDesktop(a[0], IntPtr.Zero, IntPtr.Zero, 0, 0x10000000, IntPtr.Zero);
        if (desktop == IntPtr.Zero) throw new Win32Exception();
        Startup start = new Startup { Size = Marshal.SizeOf(typeof(Startup)), Desktop = a[0] };
        Started started;
        StringBuilder line = new StringBuilder();
        for (int i = 2; i < a.Length; i++) line.Append(a[i].Contains(" ") ? "\"" + a[i] + "\" " : a[i] + " ");
        if (!CreateProcess(null, line, IntPtr.Zero, IntPtr.Zero, false, 0x08000000, IntPtr.Zero, null, ref start, out started)) throw new Win32Exception();
        if (WaitForSingleObject(started.Process, uint.Parse(a[1]) * 1000) != 0)
        {
            TerminateProcess(started.Process, 8);
            Console.WriteLine("too slow, stopped");
        }
        int code;
        GetExitCodeProcess(started.Process, out code);
        CloseDesktop(desktop);
        return code;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Startup { public int Size; public string R1, Desktop, Title; public int X, Y, W, H, Cw, Ch, Fill, Flags; public short Show, R2; public IntPtr R3, In, Out, Err; }
    [StructLayout(LayoutKind.Sequential)]
    struct Started { public IntPtr Process, Thread; public int ProcessId, ThreadId; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateDesktop(string name, IntPtr a, IntPtr b, int flags, uint access, IntPtr s);
    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateProcess(string app, StringBuilder line, IntPtr pa, IntPtr ta, bool inherit, uint flags, IntPtr env, string dir, ref Startup s, out Started p);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h, uint ms);
    [DllImport("kernel32.dll")] static extern bool TerminateProcess(IntPtr h, uint code);
    [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr h, out int code);
}
