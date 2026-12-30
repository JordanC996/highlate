using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace Highlate
{
    // Sees the mouse gestures that select text: a drag, a double or triple click, a Shift+click, with
    // the text cursor at one of the ends. The cursor is what tells a selection from a window being
    // moved or a file being dragged. Some programs (Word, Acrobat) draw their own text cursor, so at
    // the start of the gesture any cursor that is not one of Windows' other shapes counts too. The hook has its own thread, so a busy popup never slows the mouse;
    // it exists only between Start and Stop. The events are raised on that thread.
    class MouseWatch
    {
        public Action<Point> Pressed;
        public Action<Point, int> Selected;   // where it ended, and how many ms to wait for a further click

        Thread thread;
        uint threadId;
        Hook proc;                            // kept here: the hook does not keep it alive
        Point down;
        int downAt, clicks;
        bool textAtDown;
        static readonly IntPtr TextCursor = LoadCursor(IntPtr.Zero, 32513);
        static readonly HashSet<IntPtr> OtherCursors = Others();

        public void Start()
        {
            if (thread != null) return;
            ManualResetEvent ready = new ManualResetEvent(false);
            thread = new Thread(delegate()
            {
                threadId = GetCurrentThreadId();
                proc = OnMouse;
                IntPtr hook = SetWindowsHookEx(14, proc, GetModuleHandle(null), 0);
                ready.Set();
                Application.Run();
                UnhookWindowsHookEx(hook);
            });
            thread.IsBackground = true;
            thread.Priority = ThreadPriority.Highest;
            thread.Start();
            ready.WaitOne();
        }

        public void Stop()
        {
            if (thread == null) return;
            PostThreadMessage(threadId, 0x12, IntPtr.Zero, IntPtr.Zero);
            thread.Join(1000);
            thread = null;
        }

        IntPtr OnMouse(int code, IntPtr message, IntPtr data)
        {
            if (code >= 0)
            {
                int m = (int)message;
                if (m == 0x201 || m == 0x202 || m == 0x204 || m == 0x207)
                {
                    MouseData mouse = (MouseData)Marshal.PtrToStructure(data, typeof(MouseData));
                    Point at = new Point(mouse.X, mouse.Y);
                    if (m == 0x202) OnUp(at);
                    else
                    {
                        if (m == 0x201) OnDown(at);
                        Pressed(at);
                    }
                }
            }
            return CallNextHookEx(IntPtr.Zero, code, message, data);
        }

        void OnDown(Point at)
        {
            int now = Environment.TickCount;
            clicks = now - downAt <= SystemInformation.DoubleClickTime && Near(at, down) ? clicks + 1 : 1;
            down = at;
            downAt = now;
            IntPtr cursor = CursorNow();
            textAtDown = cursor != IntPtr.Zero && !OtherCursors.Contains(cursor);
        }

        void OnUp(Point at)
        {
            if (!textAtDown && CursorNow() != TextCursor) return;
            if (!Near(at, down)) Selected(at, 30);
            else if (clicks == 2) Selected(at, 250);
            else if (clicks == 3) Selected(at, 30);
            else if (clicks == 1 && (GetAsyncKeyState(0x10) & 0x8000) != 0) Selected(at, 30);
        }

        static bool Near(Point a, Point b)
        {
            Size s = SystemInformation.DoubleClickSize;
            return Math.Abs(a.X - b.X) <= s.Width && Math.Abs(a.Y - b.Y) <= s.Height;
        }

        // Arrow, wait, cross, up arrow, the resize and move shapes, no, hand, busy, help.
        static HashSet<IntPtr> Others()
        {
            HashSet<IntPtr> all = new HashSet<IntPtr>();
            foreach (int id in new[] { 32512, 32514, 32515, 32516, 32642, 32643, 32644, 32645, 32646, 32648, 32649, 32650, 32651 })
                all.Add(LoadCursor(IntPtr.Zero, id));
            return all;
        }

        static IntPtr CursorNow()
        {
            CursorInfo info = new CursorInfo();
            info.Size = Marshal.SizeOf(typeof(CursorInfo));
            return GetCursorInfo(ref info) ? info.Cursor : IntPtr.Zero;
        }

        delegate IntPtr Hook(int code, IntPtr message, IntPtr data);

        [StructLayout(LayoutKind.Sequential)]
        struct MouseData { public int X, Y; public uint Data, Flags, Time; public IntPtr Extra; }

        [StructLayout(LayoutKind.Sequential)]
        struct CursorInfo { public int Size, Flags; public IntPtr Cursor; public int X, Y; }

        [DllImport("user32.dll", SetLastError = true)]
        static extern IntPtr SetWindowsHookEx(int id, Hook proc, IntPtr module, uint thread);
        [DllImport("user32.dll")]
        static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")]
        static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
        [DllImport("user32.dll")]
        static extern bool PostThreadMessage(uint thread, int message, IntPtr w, IntPtr l);
        [DllImport("user32.dll")]
        static extern bool GetCursorInfo(ref CursorInfo info);
        [DllImport("user32.dll")]
        static extern IntPtr LoadCursor(IntPtr instance, int name);
        [DllImport("user32.dll")]
        static extern short GetAsyncKeyState(int key);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32.dll")]
        static extern uint GetCurrentThreadId();
    }
}
