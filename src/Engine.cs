using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Highlate
{
    // One language direction of the local engine. It takes about 200 MB while loaded and 70 ms to
    // load, so it loads on the first translation and the caller unloads it when idle.
    // Not thread-safe: only the worker thread uses it.
    class Engine
    {
        readonly string config;
        IntPtr handle = IntPtr.Zero;

        public Engine(string modelFolder) { config = Path.Combine(modelFolder, "config.yml"); }

        public string Translate(string text)
        {
            if (handle == IntPtr.Zero) Load();
            IntPtr result = translator_translate(handle, Utf8(text), false);
            if (result == IntPtr.Zero) throw new InvalidOperationException("the engine returned nothing");
            try { return FromUtf8(result); }
            finally { Marshal.FreeCoTaskMem(result); }
        }

        public void Unload()
        {
            if (handle == IntPtr.Zero) return;
            translator_free(handle);
            handle = IntPtr.Zero;
        }

        void Load()
        {
            // The native side ends the whole process when a model file is missing: check first.
            if (!File.Exists(config)) throw new FileNotFoundException("missing model", config);
            GCHandle path = GCHandle.Alloc(Utf8(config), GCHandleType.Pinned);
            try { handle = translator_initialize(new IntPtr[] { path.AddrOfPinnedObject() }, 1); }
            finally { path.Free(); }
            if (handle == IntPtr.Zero) throw new InvalidOperationException("the engine did not start");
        }

        static byte[] Utf8(string s) { return Encoding.UTF8.GetBytes(s.Replace("\0", "") + "\0"); }

        static string FromUtf8(IntPtr p)
        {
            int n = 0;
            while (Marshal.ReadByte(p, n) != 0) n++;
            byte[] bytes = new byte[n];
            Marshal.Copy(p, bytes, 0, n);
            return Encoding.UTF8.GetString(bytes);
        }

        [DllImport("bergamot.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern IntPtr translator_initialize(IntPtr[] configPaths, int count);

        [DllImport("bergamot.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern IntPtr translator_translate(IntPtr translator, byte[] text, [MarshalAs(UnmanagedType.I1)] bool html);

        [DllImport("bergamot.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern void translator_free(IntPtr translator);
    }
}
