using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Highlate
{
    // Reads the text selected in the foreground window by asking it to copy, and puts the clipboard
    // back as it was. Lives on one thread and needs a window of that thread to own the clipboard.
    //
    // The copy is Ctrl+Insert, not Ctrl+C: same effect in every editor and browser, but in a terminal
    // it does not interrupt the running program. Reading the copy and restoring the old content happen
    // in one clipboard opening, so the clipboard history (Win+V) normally never sees the copy.
    class Selection
    {
        readonly IntPtr owner;
        readonly string excludedFile;
        List<KeyValuePair<uint, byte[]>> saved;
        uint savedAt;       // clipboard number right after our last restore: unchanged = "saved" still holds

        // The last Read did nothing because the program in front is one of the excluded ones.
        public bool Refused { get; private set; }

        // The window the last Read looked at.
        public IntPtr Source { get; private set; }

        const int MaxBytes = 200 * 1024 * 1024;
        static readonly uint NoHistory = RegisterClipboardFormat("CanIncludeInClipboardHistory");
        // OLE bookkeeping that has no meaning, or no plain bytes, outside the program that wrote it.
        static readonly HashSet<string> Skipped = new HashSet<string> {
            "DataObject", "Ole Private Data", "Embed Source", "Embedded Object", "Link Source", "ObjectLink",
            "OwnerLink", "Native", "Object Descriptor", "Link Source Descriptor", "CanIncludeInClipboardHistory" };

        public Selection(IntPtr owner, string excludedFile)
        {
            this.owner = owner;
            this.excludedFile = excludedFile;
        }

        // Null when there is nothing to read. "stale" turns true when the user has moved on; "patience"
        // is how many ms to wait for the keys and the button still held down.
        public string Read(Func<bool> stale, int patience, out string problem)
        {
            problem = null;
            Refused = false;
            IntPtr window = GetForegroundWindow();
            Source = window;
            if (window == IntPtr.Zero) return null;
            Refused = Excluded(window);
            if (Refused) return null;
            for (int waited = 0; KeysHeld(); waited += 10)
            {
                if (waited > patience || stale()) return null;
                Pause(10);
            }
            if (!Save(out problem) || stale() || GetForegroundWindow() != window) return null;
            uint before = GetClipboardSequenceNumber();
            SendCopy();
            Stopwatch clock = Stopwatch.StartNew();
            while (GetClipboardSequenceNumber() == before)
            {
                if (clock.ElapsedMilliseconds > 500) return null;
                ServeOthers();
                Thread.Sleep(clock.ElapsedMilliseconds < 80 ? 0 : 1);
            }
            return TakeAndRestore();
        }

        bool Excluded(IntPtr window)
        {
            StringBuilder name = new StringBuilder(64);
            GetClassName(window, name, 64);
            if (name.ToString() == "ConsoleWindowClass") return true;
            uint pid;
            GetWindowThreadProcessId(window, out pid);
            try
            {
                using (Process target = Process.GetProcessById((int)pid))
                {
                    if (target.Id == Process.GetCurrentProcess().Id) return true;
                    if (!File.Exists(excludedFile)) return false;
                    foreach (string line in File.ReadAllLines(excludedFile))
                        if (string.Equals(line.Trim(), target.ProcessName, StringComparison.OrdinalIgnoreCase)) return true;
                }
            }
            catch (Exception) { return true; }   // the window is gone, or the file is being saved
            return false;
        }

        bool Save(out string problem)
        {
            problem = null;
            if (saved != null && GetClipboardSequenceNumber() == savedAt) return true;
            saved = null;
            if (!Open()) return false;
            List<KeyValuePair<uint, byte[]>> all = new List<KeyValuePair<uint, byte[]>>();
            try
            {
                List<uint> formats = new List<uint>();
                for (uint f = EnumClipboardFormats(0); f != 0; f = EnumClipboardFormats(f)) formats.Add(f);
                long bytes = 0;
                bool image = false;
                foreach (uint f in formats)
                {
                    string name = NameOf(f);
                    if (name == "FileContents")
                    {
                        // Files copied from the other side of a remote desktop: only their source can give them again.
                        problem = "Negli appunti ci sono dei file che non saprei rimettere a posto: non traduco per non perderli.";
                        return false;
                    }
                    if (!Plain(f) || Skipped.Contains(name)) continue;
                    if ((f == 1 || f == 7) && formats.Contains(13)) continue;   // Windows derives them from the Unicode text
                    if (f == 8 || f == 17)
                    {
                        if (image) continue;                                    // and one kind of bitmap from the other
                        image = true;
                    }
                    byte[] data = Bytes(GetClipboardData(f));
                    if (data == null) continue;
                    bytes += data.Length;
                    if (bytes > MaxBytes)
                    {
                        problem = "Negli appunti c'è qualcosa di troppo grande da rimettere a posto: non traduco per non perderlo.";
                        return false;
                    }
                    all.Add(new KeyValuePair<uint, byte[]>(f, data));
                }
                if (formats.Count > 0 && all.Count == 0)
                {
                    problem = "Negli appunti c'è qualcosa che non saprei rimettere a posto: non traduco per non perderlo.";
                    return false;
                }
            }
            finally { CloseClipboard(); }
            saved = all;
            return true;
        }

        string TakeAndRestore()
        {
            if (!Open()) return null;
            string text = null;
            try
            {
                byte[] copied = Bytes(GetClipboardData(13));
                if (copied != null)
                {
                    text = Encoding.Unicode.GetString(copied);
                    int end = text.IndexOf('\0');
                    if (end >= 0) text = text.Substring(0, end);
                }
                EmptyClipboard();
                foreach (KeyValuePair<uint, byte[]> item in saved) Put(item.Key, item.Value);
                if (saved.Count > 0) Put(NoHistory, new byte[4]);
            }
            finally { CloseClipboard(); }
            savedAt = GetClipboardSequenceNumber();
            return text;
        }

        bool Open()
        {
            for (int i = 0; i < 200; i++)
            {
                if (OpenClipboard(owner)) return true;
                ServeOthers();
                Thread.Sleep(i < 40 ? 0 : 5);
            }
            return false;
        }

        // Handles to drawings and private formats are not memory blocks; Windows rebuilds the bitmap from the DIB.
        static bool Plain(uint f)
        {
            return f != 2 && f != 3 && f != 9 && f != 14 && (f < 0x80 || f >= 0xC000);
        }

        static string NameOf(uint f)
        {
            if (f < 0xC000) return "";
            StringBuilder name = new StringBuilder(256);
            GetClipboardFormatName(f, name, 256);
            return name.ToString();
        }

        static byte[] Bytes(IntPtr handle)
        {
            if (handle == IntPtr.Zero) return null;
            long size = (long)GlobalSize(handle);
            if (size <= 0 || size > MaxBytes) return null;
            IntPtr p = GlobalLock(handle);
            if (p == IntPtr.Zero) return null;
            try
            {
                byte[] data = new byte[size];
                Marshal.Copy(p, data, 0, data.Length);
                return data;
            }
            finally { GlobalUnlock(handle); }
        }

        static void Put(uint format, byte[] data)
        {
            IntPtr handle = GlobalAlloc(2, (UIntPtr)data.Length);
            if (handle == IntPtr.Zero) return;
            Marshal.Copy(data, 0, GlobalLock(handle), data.Length);
            GlobalUnlock(handle);
            if (SetClipboardData(format, handle) == IntPtr.Zero) GlobalFree(handle);
        }

        // Shift, Ctrl, Alt or a Windows key would turn the copy into another shortcut.
        static bool KeysHeld()
        {
            foreach (int key in new[] { 0x01, 0x10, 0x11, 0x12, 0x5B, 0x5C })
                if ((GetAsyncKeyState(key) & 0x8000) != 0) return true;
            return false;
        }

        static void SendCopy()
        {
            Input[] keys = { Key(0x11, 0x1D, 0), Key(0x2D, 0x52, 1), Key(0x2D, 0x52, 3), Key(0x11, 0x1D, 2) };
            SendInput((uint)keys.Length, keys, Marshal.SizeOf(typeof(Input)));
        }

        static Input Key(ushort key, ushort scan, uint flags)
        {
            Input i = new Input();
            i.Type = 1;
            i.Key = key;
            i.Scan = scan;
            i.Flags = flags;
            return i;
        }

        public static void Pause(int ms)
        {
            Stopwatch clock = Stopwatch.StartNew();
            do
            {
                ServeOthers();
                Thread.Sleep(5);
            } while (clock.ElapsedMilliseconds < ms);
        }

        // After a restore our window owns the clipboard, and a program that copies waits for its answer:
        // this handles the messages other programs send, and nothing of our own queue.
        static void ServeOthers()
        {
            Message m;
            PeekMessage(out m, IntPtr.Zero, 0, 0, 0x40 << 16);
        }

        [StructLayout(LayoutKind.Explicit, Size = 40)]
        struct Input
        {
            [FieldOffset(0)] public uint Type;
            [FieldOffset(8)] public ushort Key;
            [FieldOffset(10)] public ushort Scan;
            [FieldOffset(12)] public uint Flags;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Message { public IntPtr Window; public uint Id; public IntPtr W, L; public uint Time; public int X, Y; }

        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr window, StringBuilder name, int max);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] static extern uint SendInput(uint count, Input[] inputs, int size);
        [DllImport("user32.dll")] static extern bool PeekMessage(out Message m, IntPtr window, uint min, uint max, uint flags);
        [DllImport("user32.dll")] static extern bool OpenClipboard(IntPtr owner);
        [DllImport("user32.dll")] static extern bool CloseClipboard();
        [DllImport("user32.dll")] static extern bool EmptyClipboard();
        [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
        [DllImport("user32.dll")] static extern uint EnumClipboardFormats(uint previous);
        [DllImport("user32.dll")] static extern IntPtr GetClipboardData(uint format);
        [DllImport("user32.dll")] static extern IntPtr SetClipboardData(uint format, IntPtr data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClipboardFormatName(uint format, StringBuilder name, int max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterClipboardFormat(string name);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalAlloc(uint flags, UIntPtr size);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalFree(IntPtr handle);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr handle);
        [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr handle);
        [DllImport("kernel32.dll")] static extern UIntPtr GlobalSize(IntPtr handle);
    }
}
