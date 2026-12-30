using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace Highlate
{
    class TrayApp : ApplicationContext
    {
        readonly NotifyIcon tray = new NotifyIcon();
        readonly ToolStripMenuItem toggle = new ToolStripMenuItem("Traduci quello che seleziono");
        readonly ToolStripMenuItem every = new ToolStripMenuItem();
        readonly ToolStripMenuItem better = new ToolStripMenuItem();
        readonly Bubble bubble = new Bubble();
        readonly MouseWatch mouse = new MouseWatch();
        readonly Hotkey switchKey = new Hotkey(Keys.T), betterKey = new Hotkey(Keys.C);
        readonly Worker worker = new Worker();
        Setup setup;            // the settings, while they are open
        IntPtr iconHandle = IntPtr.Zero;
        bool on;
        Ai ai;                  // null: only this computer's translation
        volatile bool always;   // every selection goes to the AI
        volatile int gesture;   // grows at every press: a job of an older gesture has nothing left to show
        Passage passage;        // what the popup is about, for the gesture and at the point that follow
        int passageGesture = -1, asking = -1;
        Point place;
        Surroundings around;    // of the passage, once a question has been started
        Passage aroundOf;
        bool pressedInside;     // for the mouse thread: a drag that starts in the popup selects nothing outside

        public TrayApp(WaitHandle open, WaitHandle close)
        {
            IntPtr created = bubble.Handle;   // the other threads need it to reach this one
            mouse.Pressed = delegate(Point at)
            {
                pressedInside = bubble.Holds(at);
                if (pressedInside) return;
                gesture++;
                if (bubble.Active || !on) bubble.BeginInvoke(new Action(bubble.Dismiss));
            };
            mouse.Selected = delegate(Point at, int wait)
            {
                if (!on || pressedInside || bubble.Holds(at)) return;
                int mine = gesture;
                worker.Translate(wait, always ? ai : null, delegate { return mine != gesture; }, Starting(at, mine), Showing(at, mine));
            };
            bubble.Dismissed = delegate { if (!on) mouse.Stop(); };
            bubble.Escaped = delegate { gesture++; bubble.Dismiss(); };
            bubble.MayAsk = delegate
            {
                if (ai != null) return true;
                gesture++;
                bubble.Dismiss();
                OpenSetup("Per fare domande sul testo serve un'AI. Scegline una:");
                return false;
            };
            bubble.Asking = LookAround;
            bubble.Asked = Explain;

            switchKey.Pressed = delegate { Switch(!on, true); };
            if (switchKey.Register()) toggle.ShortcutKeyDisplayString = "Ctrl+Alt+T";
            betterKey.Pressed = AskAi;
            better.Enabled = false;   // a reminder of the keys: from here the selection could not be read
            better.ShortcutKeyDisplayString = betterKey.Register() ? "Ctrl+Alt+C" : "Ctrl+Alt+C è già occupata";
            toggle.Click += delegate { Switch(!on, false); };
            every.Click += delegate
            {
                Settings.Current.Always = !Settings.Current.Always;
                Settings.Current.Save();
                TakeSettings();
            };
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.Add(toggle);
            menu.Items.Add(every);
            menu.Items.Add(better);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Impostazioni…", null, delegate { OpenSetup(null); });
            menu.Items.Add("Programmi esclusi…", null, delegate { System.Diagnostics.Process.Start("notepad.exe", "\"" + Worker.ExcludedFile + "\""); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Esci", null, delegate { Quit(); });
            tray.ContextMenuStrip = menu;
            tray.MouseClick += delegate(object sender, MouseEventArgs e) { if (e.Button == MouseButtons.Left) Switch(!on, false); };
            TakeSettings();
            Switch(Settings.Current.Welcomed && Settings.Current.On, false);
            tray.Visible = true;
            ThreadPool.RegisterWaitForSingleObject(open, delegate { bubble.BeginInvoke(new Action(delegate { OpenSetup(null); })); }, null, -1, false);
            ThreadPool.RegisterWaitForSingleObject(close, delegate { bubble.BeginInvoke(new Action(Quit)); }, null, -1, true);
            if (!Settings.Current.Welcomed) OpenSetup(null);
        }

        // The settings, or the welcome of the first time: closing it in any way starts the program.
        void OpenSetup(string reason)
        {
            if (setup != null)
            {
                setup.Activate();
                return;
            }
            bool first = !Settings.Current.Welcomed;
            setup = new Setup(first, reason);
            setup.FormClosed += delegate
            {
                setup = null;
                TakeSettings();
                if (!first) return;
                Settings.Current.Welcomed = true;
                Switch(true, false);
                bubble.ShowNotice("Traduzione accesa: seleziona un testo in inglese", true, 6000, Cursor.Position);
            };
            setup.Show();
            setup.Activate();
        }

        void TakeSettings()
        {
            ai = Ai.Chosen();
            always = ai != null && Settings.Current.Always;
            string name = ai == null ? "un'AI" : ai.Name;
            every.Text = "Usa " + name + " per ogni selezione";
            every.Enabled = ai != null;
            every.Checked = always;
            better.Text = "Traduci meglio con " + name;
            Describe();
        }

        void Switch(bool value, bool say)
        {
            on = value;
            gesture++;
            bubble.Dismiss();
            if (on) mouse.Start();
            else mouse.Stop();
            toggle.Checked = on;
            Describe();
            using (Bitmap bmp = TrayIcon.Draw(SystemInformation.SmallIconSize.Width, on, Color.FromArgb(165, 165, 165)))
            {
                IntPtr handle = bmp.GetHicon();
                tray.Icon = Icon.FromHandle(handle);
                if (iconHandle != IntPtr.Zero) DestroyIcon(iconHandle);
                iconHandle = handle;
            }
            if (Settings.Current.Welcomed && Settings.Current.On != on)
            {
                Settings.Current.On = on;
                Settings.Current.Save();
            }
            if (say) bubble.ShowNotice(!on ? "Traduzione spenta" : always ? "Traduzione con " + ai.Name + " accesa" : "Traduzione accesa", on, 1200, Cursor.Position);
        }

        void Describe() { tray.Text = Program.Name + (!on ? ": spento" : always ? ": acceso, con " + ai.Name : ": acceso"); }

        // The popup's text again, or what is selected in the program in front, with the mouse or not.
        // While off, the mouse is watched only as long as the popup is there, to close it with a click.
        void AskAi()
        {
            if (ai == null)
            {
                gesture++;
                bubble.Dismiss();
                OpenSetup("Per una traduzione migliore serve un'AI. Scegline una:");
                return;
            }
            if (asking == gesture) return;
            Passage known = bubble.Active && passageGesture == gesture ? passage : null;
            Point at = known != null ? place : Cursor.Position;
            gesture++;
            int mine = asking = gesture;
            mouse.Start();
            worker.AskAi(ai, known, delegate { return mine != gesture; }, Starting(at, mine), Showing(at, mine));
        }

        // Starts while the question is being typed, so that Enter seldom has to wait for it.
        void LookAround()
        {
            if (aroundOf == passage) return;
            int mine = gesture;
            aroundOf = passage;
            around = new Surroundings(passage, delegate { return mine != gesture; });
        }

        void Explain(Exchange exchange, List<Exchange> earlier)
        {
            int mine = gesture;
            worker.Explain(ai, passage, around, earlier, exchange, delegate { return mine != gesture; }, delegate(Exchange result)
            {
                bubble.BeginInvoke(new Action(delegate
                {
                    if (mine != gesture) return;
                    exchange.Note = result.Note;
                    exchange.Problem = result.Problem;
                    exchange.Answer = result.Answer;
                    bubble.ShowAnswer(exchange);
                }));
            });
        }

        Action<Passage> Starting(Point at, int mine)
        {
            return delegate(Passage p)
            {
                bubble.BeginInvoke(new Action(delegate
                {
                    if (mine != gesture) return;
                    passage = p;
                    p.At = at;
                    passageGesture = mine;
                    place = at;
                    bubble.ShowWorking(p.Text, at);
                }));
            };
        }

        Action<Answer> Showing(Point at, int mine)
        {
            return delegate(Answer a) { bubble.BeginInvoke(new Action(delegate { Show(a, at, mine); })); };
        }

        void Show(Answer a, Point at, int mine)
        {
            if (mine != gesture) return;
            asking = -1;
            if (a == null) bubble.Dismiss();
            else if (a.Problem != null) bubble.ShowNotice(a.Problem, null, 5000, at);
            else
            {
                passage.Translation = a.Text;
                bubble.ShowTranslation(a.Text, a.Note, at);
            }
        }

        void Quit()
        {
            gesture++;
            mouse.Stop();
            switchKey.Dispose();
            betterKey.Dispose();
            tray.Visible = false;
            tray.Dispose();
            if (iconHandle != IntPtr.Zero) DestroyIcon(iconHandle);
            worker.Stop();
            ExitThread();
        }

        [DllImport("user32.dll")]
        static extern bool DestroyIcon(IntPtr handle);
    }

    // Ctrl+Alt and a letter, in any program.
    class Hotkey : NativeWindow
    {
        public Action Pressed;
        readonly Keys letter;

        public Hotkey(Keys letter) { this.letter = letter; }

        public bool Register()
        {
            CreateHandle(new CreateParams());
            return RegisterHotKey(Handle, 1, 0x4000 | 0x1 | 0x2, (int)letter);   // no repeat, Alt, Ctrl
        }

        public void Dispose()
        {
            UnregisterHotKey(Handle, 1);
            DestroyHandle();
        }

        protected override void WndProc(ref System.Windows.Forms.Message m)
        {
            if (m.Msg == 0x312) Pressed();
            base.WndProc(ref m);
        }

        [DllImport("user32.dll")]
        static extern bool RegisterHotKey(IntPtr window, int id, int modifiers, int key);
        [DllImport("user32.dll")]
        static extern bool UnregisterHotKey(IntPtr window, int id);
    }

    static class TrayIcon
    {
        // A scribble above, the same thing in plain lines below: on a blue tile when on, an outline when off.
        // Measures are on a 16-unit grid; the straight parts are moved to whole pixels, so they stay sharp in the tray.
        public static Bitmap Draw(int size, bool on, Color off)
        {
            Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            float unit = size / 16f, line = Math.Max(1f, (float)Math.Round(unit));
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                if (on) Fill(g, Color.FromArgb(37, 99, 235), new RectangleF(0, 0, size, size), 3.8f * unit);
                else
                    using (GraphicsPath tile = Round(new RectangleF(line / 2, line / 2, size - line, size - line), 3.4f * unit))
                    using (Pen pen = new Pen(off, line)) g.DrawPath(pen, tile);

                // Under 20 pixels five bends melt into a smudge: three wider ones still read as a scribble.
                bool tiny = size < 20;
                double bends = tiny ? 3 : 5, height = tiny ? 1.75 : 1.3;
                PointF[] wave = new PointF[81];
                for (int i = 0; i < wave.Length; i++)
                {
                    double along = i / (double)(wave.Length - 1);
                    wave[i] = new PointF((float)(3.2 + 9.6 * along) * unit, (float)(4.7 - height * Math.Sin(along * bends * Math.PI)) * unit);
                }
                using (Pen pen = new Pen(on ? Color.FromArgb(160, 197, 255) : Color.FromArgb(185, off), 1.4f * unit))
                {
                    pen.StartCap = pen.EndCap = LineCap.Round;
                    pen.LineJoin = LineJoin.Round;
                    g.DrawLines(pen, wave);
                }

                float left = (float)Math.Round(2.6f * unit), thick = Math.Max(2f, (float)Math.Round(1.7f * unit));
                Color ink = on ? Color.White : off;
                Fill(g, ink, new RectangleF(left, (float)Math.Round(8f * unit), size - 2 * left, thick), thick / 2);
                Fill(g, ink, new RectangleF(left, (float)Math.Round(11.6f * unit), (float)Math.Round(6.8f * unit), thick), thick / 2);
            }
            return bmp;
        }

        static void Fill(Graphics g, Color color, RectangleF box, float radius)
        {
            using (GraphicsPath path = Round(box, radius))
            using (SolidBrush brush = new SolidBrush(color)) g.FillPath(brush, path);
        }

        static GraphicsPath Round(RectangleF box, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            float d = 2 * radius;
            path.AddArc(box.X, box.Y, d, d, 180, 90);
            path.AddArc(box.Right - d, box.Y, d, d, 270, 90);
            path.AddArc(box.Right - d, box.Bottom - d, d, d, 0, 90);
            path.AddArc(box.X, box.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }
}
