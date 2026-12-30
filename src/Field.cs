using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Highlate
{
    // Where the question is typed. The popup is a drawing that never takes the focus, so it cannot hold
    // a text box: this is a small window of its own, kept exactly over the white field drawn there. It
    // is the only part of the popup that takes the keyboard, and gives it back when it closes.
    class Field : Form
    {
        const int MostLines = 4;

        public Action Sent, Escaped, Grown;   // Enter, Esc, one line more or less
        readonly Box box = new Box();
        int lines = 1;
        IntPtr before;                     // the window that had the keyboard

        public Field(Font font)
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            TopMost = true;
            Text = "Domanda sul testo";
            BackColor = Palette.Field;
            box.Multiline = true;
            box.BorderStyle = BorderStyle.None;
            box.BackColor = Palette.Field;
            box.ForeColor = Palette.Text;
            box.Font = font;
            box.MaxLength = 1000;
            box.AccessibleName = Text;
            box.KeyDown += OnKey;
            box.TextChanged += delegate { if (Count() != lines && Grown != null) Grown(); };
            Controls.Add(box);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x80;   // not among the windows of Alt+Tab
                return cp;
            }
        }

        public string Words { get { return box.Text.Trim(); } }

        // Selected, the words are replaced by the first key and sent by Enter as they are.
        public void Write(string words, bool selected)
        {
            box.Text = words;
            if (selected) box.SelectAll();
            else box.Select(words.Length, 0);
        }

        // Breaks the text at the given width and tells the height it needs.
        public int Fit(int width)
        {
            box.Width = width;
            lines = Count();
            return lines * box.Font.Height;
        }

        int Count() { return Math.Max(1, Math.Min(MostLines, (int)SendMessage(box.Handle, 0xBA, IntPtr.Zero, IntPtr.Zero))); }   // EM_GETLINECOUNT

        public void PutAt(Rectangle place)
        {
            Bounds = place;
            box.Bounds = new Rectangle(Point.Empty, place.Size);
        }

        public void Open(Form card)
        {
            if (!Visible)
            {
                before = GetForegroundWindow();
                Show(card);
            }
            Activate();
            box.Focus();
        }

        public void Close(Form card)
        {
            if (!Visible) return;
            if (GetForegroundWindow() == Handle && before != IntPtr.Zero) SetForegroundWindow(before);
            Hide();
        }

        void OnKey(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter) Sent();
            else if (e.KeyCode == Keys.Escape) Escaped();
            else if (e.Control && e.KeyCode == Keys.A) box.SelectAll();
            else if (e.Control && e.KeyCode == Keys.Back) box.EraseWord();
            else return;
            e.SuppressKeyPress = true;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing)   // Alt+F4 closes the popup, not the program's only field
            {
                e.Cancel = true;
                Escaped();
            }
            base.OnFormClosing(e);
        }

        class Box : TextBox
        {
            const string Hint = "Chiedi altro…";

            public void EraseWord()
            {
                if (SelectionLength == 0)
                {
                    int end = SelectionStart, start = end;
                    while (start > 0 && char.IsWhiteSpace(Text[start - 1])) start--;
                    while (start > 0 && !char.IsWhiteSpace(Text[start - 1])) start--;
                    Select(start, end - start);
                }
                SelectedText = "";
            }

            protected override void WndProc(ref System.Windows.Forms.Message m)
            {
                base.WndProc(ref m);
                if (m.Msg != 0xF || TextLength > 0) return;
                int margin = (int)SendMessage(Handle, 0xD4, IntPtr.Zero, IntPtr.Zero) & 0xFFFF;   // EM_GETMARGINS: where the text starts
                using (Graphics g = Graphics.FromHwnd(Handle))
                    TextRenderer.DrawText(g, Hint, Font, new Point(margin, 0), Palette.Muted, TextLines.Flags);
            }
        }

        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    }
}
