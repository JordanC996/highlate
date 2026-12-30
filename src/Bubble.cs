using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace Highlate
{
    // A pale tint of the icon's blue: it sits quietly on the light pages one reads, and still stands
    // out from white and from a dark editor.
    static class Palette
    {
        public static Color Background = Color.FromArgb(232, 240, 254);
        public static Color Border = Color.FromArgb(186, 206, 244);
        public static Color Text = Color.FromArgb(24, 39, 75);
        public static Color Muted = Color.FromArgb(80, 98, 140);
        public static Color Accent = Color.FromArgb(37, 99, 235);
        public static Color Bar = Color.FromArgb(207, 221, 249);       // a line of text still to come
        public static Color Hover = Color.FromArgb(210, 224, 251);
        public static Color Thumb = Color.FromArgb(150, 176, 226);
        public static Color Shadow = Color.FromArgb(20, 38, 84);
        public static Color Field = Color.FromArgb(252, 253, 255);     // where one types
        public static Color Question = Color.FromArgb(29, 78, 216);
    }

    // The translation next to the pointer: one thin row, or a paragraph, with two buttons always at the
    // right end of the first line: ask about the text, and copy. While the engine works the same card
    // shows bars in place of the text and a turning ring in place of the buttons, so nothing moves when
    // the text arrives. "Ask" makes the card grow downwards: the questions and answers, then the field
    // for the next question, which is a window of its own (Field).
    class Bubble : FloatingForm
    {
        enum Kind { Working, Translation, Notice }
        enum Spot { None, Ask, Copy, Send }

        const int AppearMs = 120, RevealMs = 140, TurnMs = 800;
        const int LoaderAfterMs = 40, LoaderAtLeastMs = 160;   // no flash for a word, no flicker for a paragraph
        const string AskGlyph = "\uE8BD", CopyGlyph = "\uE8C8", DoneGlyph = "\uE73E", SendGlyph = "\uE724";
        const string ReadyQuestion = "Perché si dice così?";

        readonly float scale;
        readonly Font body = Typeface.At(10.5f);
        readonly Font small = Typeface.At(9f);
        readonly Font icons;
        readonly FloatingForm shade = new FloatingForm(true);
        readonly Timer frames = new Timer { Interval = 15 };
        readonly Timer later = new Timer();
        readonly Stopwatch shown = new Stopwatch(), revealed = new Stopwatch(), answered = new Stopwatch();
        readonly Talk talk;
        readonly Field field;
        Action afterwards;          // what "later" does

        Kind kind;
        string text = "", note;
        TextLines lines;
        bool? light;                // a notice about the switch carries the icon in that state
        bool noteInline, copied, asking, above;
        Spot over;
        int textHeight, lineHeight, contentHeight, scroll, screenHeight, row;
        Size card;
        Rectangle view, copyButton, askButton, talkView, box, sendButton;
        Point pointer, anchor;
        Surface shadow;

        // Read by the mouse thread: something is on screen or about to be.
        public volatile bool Active;
        public Action Dismissed = delegate { };
        public Func<bool> MayAsk = delegate { return true; };             // the first button was pressed
        public Action Asking = delegate { };                            // a question is about to be typed
        public Action<Exchange, List<Exchange>> Asked = delegate { };   // a question, and those already answered
        public Action Escaped = delegate { };                              // Esc

        public Bubble() : base(false)
        {
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96f;
            icons = new Font("Segoe MDL2 Assets", P(14), GraphicsUnit.Pixel);
            talk = new Talk(body, small);
            field = new Field(body);
            field.Sent = Send;
            field.Escaped = delegate { Escaped(); };
            field.Grown = Reshape;
            frames.Tick += delegate { Frame(); };
            later.Tick += delegate
            {
                later.Stop();
                Action next = afterwards;
                afterwards = null;
                if (next != null) next();
            };
        }

        int P(float v) { return (int)Math.Round(v * scale); }

        // Over a translation already on screen the loader takes its place at once.
        public void ShowWorking(string source, Point at)
        {
            if (Visible)
            {
                Open(Kind.Working, source, null, null, at);
                return;
            }
            Clear();
            Active = true;
            After(LoaderAfterMs, delegate { Open(Kind.Working, source, null, null, at); });
        }

        public void ShowTranslation(string translation, string note, Point at)
        {
            long wait = Visible && kind == Kind.Working ? LoaderAtLeastMs - shown.ElapsedMilliseconds : 0;
            if (wait > 0) After((int)wait, delegate { Open(Kind.Translation, translation, note, null, at); });
            else Open(Kind.Translation, translation, note, null, at);
        }

        public void ShowNotice(string words, bool? light, int ms, Point at)
        {
            Clear();
            Open(Kind.Notice, words, null, light, at);
            After(ms, Dismiss);
        }

        public void Dismiss()
        {
            Clear();
            Dismissed();
        }

        void Clear()
        {
            Active = false;
            later.Stop();
            frames.Stop();
            afterwards = null;
            field.Close(this);
            if (!Visible) return;
            Hide();
            shade.Hide();
        }

        void After(int ms, Action next)
        {
            later.Stop();
            afterwards = next;
            later.Interval = Math.Max(1, ms);
            later.Start();
        }

        void Open(Kind kind, string words, string note, bool? light, Point at)
        {
            later.Stop();
            afterwards = null;
            Active = true;
            field.Close(this);
            Arrange(kind.ToString(), words, note, light, Screen.FromPoint(at).WorkingArea.Height);
            pointer = at;
            above = at.Y + P(18) + card.Height > Screen.FromPoint(at).WorkingArea.Bottom;
            Place();
            if (!Visible) shown.Restart();
            revealed.Restart();
            Frame();
            if (!Visible)
            {
                shade.Show();
                Show();
                shade.PutBelow(this);
            }
            frames.Start();
        }

        // Lays the content out. Public, with the kind by name, for the snapshot.
        public void Arrange(string kindName, string words, string note, bool? light, int screenHeight)
        {
            kind = (Kind)Enum.Parse(typeof(Kind), kindName);
            text = words;
            this.note = note;
            this.light = light;
            this.screenHeight = screenHeight;
            copied = asking = false;
            over = Spot.None;
            scroll = 0;
            talk.Clear();
            LayOut();
        }

        void LayOut()
        {
            int tile = P(24), left = P(12), widest = P(kind == Kind.Notice ? 340 : 480);
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
            {
                lineHeight = Math.Max(P(20), body.Height);
                lines = new TextLines(g, text, body, widest);
                textHeight = lines.Items.Count * lineHeight;
                bool single = lines.Items.Count == 1;
                int width = lines.Widest + P(1);
                contentHeight = textHeight;
                noteInline = note != null && single && width + P(10) + NoteWidth(g) <= widest;
                if (noteInline) width += P(10) + NoteWidth(g);
                else if (note != null)
                {
                    contentHeight += P(6) + lineHeight;
                    width = Math.Max(width, NoteWidth(g));
                }
                if (light.HasValue) left += P(16 + 8);
                // One row is as thin as its button allows; a paragraph needs air above and below.
                int first = single && contentHeight == textHeight ? P(5) + (tile - lineHeight) / 2 : P(11);
                int lift = P(0.7f);   // letters sit low in their line: text up and symbol down by a hair share one axis
                int most = asking ? 6 * lineHeight : screenHeight * 6 / 10 / lineHeight * lineHeight;   // no line cut in half
                int height = Math.Min(contentHeight, most);
                view = new Rectangle(left, first - lift, width, height);
                int right = kind == Kind.Notice ? P(14) : P(8) + 2 * tile + P(2) + P(6);
                card = new Size(view.Right + right, height + 2 * first);
                if (asking) card.Width = Math.Max(card.Width, P(460));
                copyButton = kind == Kind.Notice ? Rectangle.Empty
                    : new Rectangle(card.Width - P(6) - tile, first + (lineHeight - tile) / 2, tile, tile);
                askButton = copyButton;
                askButton.Offset(-tile - P(2), 0);
                scroll = Math.Max(0, Math.Min(scroll, contentHeight - height));
                if (asking) LayOutQuestions(g, tile);
            }
        }

        // Under the translation, at its same left edge: what was said, if anything, and the field.
        void LayOutQuestions(Graphics g, int tile)
        {
            row = card.Height;
            int left = P(12), width = card.Width - 2 * left, inside = P(10), air = P(7);
            int tall = field.Fit(width - inside - P(8) - tile) + 2 * air, y = row;
            talk.LayOut(g, width, lineHeight, scale);
            talkView = Rectangle.Empty;
            if (!talk.Empty)
            {
                int room = Math.Max(5 * lineHeight, screenHeight * 6 / 10 - row - tall);
                talkView = new Rectangle(left, row + P(10), width, Math.Min(talk.Height, room));
                y = talkView.Bottom + P(12);
            }
            box = new Rectangle(left, y, width, tall);
            sendButton = new Rectangle(box.Right - P(4) - tile, box.Bottom - (Math.Min(tall, tile + P(10)) + tile) / 2, tile, tile);
            card.Height = box.Bottom + left;
        }

        int NoteWidth(Graphics g) { return TextLines.Measure(g, note, small); }

        // Below the pointer, or above it when it opened there: a card that grows stays on its side.
        void Place()
        {
            Rectangle area = Screen.FromPoint(pointer).WorkingArea;
            int gap = P(18), y = above ? pointer.Y - gap - card.Height : pointer.Y + gap;
            int x = Math.Max(area.Left, Math.Min(pointer.X - P(24), area.Right - card.Width));
            anchor = new Point(x, Math.Max(area.Top, Math.Min(y, area.Bottom - card.Height)));
            if (shadow != null && shadow.Width == card.Width + 2 * Blur && shadow.Height == card.Height + 2 * Blur) return;
            if (shadow != null) shadow.Dispose();
            shadow = NewShadow();
        }

        int Blur { get { return P(16); } }
        int Drop { get { return P(4); } }
        float Corner { get { return P(8); } }

        // The same card with something more, or less, under the translation.
        void Reshape()
        {
            if (!Visible) return;
            LayOut();
            Place();
            if (asking)
            {
                int tall = box.Height - 2 * P(7);
                field.PutAt(new Rectangle(anchor.X + box.X + P(10), anchor.Y + box.Y + P(7), sendButton.X - box.X - P(14), tall));
            }
            Frame();
            frames.Start();
        }

        void SwitchAsking()
        {
            if (!asking && !MayAsk()) return;
            asking = !asking;
            if (!asking)
            {
                field.Close(this);
                Reshape();
                return;
            }
            if (talk.Empty) field.Write(ReadyQuestion, true);
            Reshape();
            field.Open(this);
            Asking();
        }

        void Send()
        {
            string question = field.Words;
            if (question.Length == 0 || talk.Waiting) return;
            List<Exchange> earlier = talk.Answered();
            Exchange exchange = talk.Add(question);
            field.Write("", false);
            Reshape();
            talk.ShowNewest(talkView.Height);
            Frame();
            Asked(exchange, earlier);
        }

        // The exchange has got its answer or its problem. A question that failed goes back in the
        // field, unless another one is being typed there, so that Enter asks it again.
        public void ShowAnswer(Exchange exchange)
        {
            if (exchange.Problem != null && field.Words.Length == 0) field.Write(exchange.Question, false);
            answered.Restart();
            Reshape();
            talk.ShowNewest(talkView.Height);
            Redraw();
        }

        public Surface NewShadow() { return Card.Shadow(card, Corner, Blur, Palette.Shadow, 54); }

        // One picture on screen; the timer goes on only while something is still moving.
        void Frame()
        {
            double appear = Ease(shown.ElapsedMilliseconds / (double)AppearMs), reveal = Ease(revealed.ElapsedMilliseconds / (double)RevealMs);
            Point at = new Point(anchor.X, anchor.Y + (int)Math.Round(P(4) * (1 - appear)));
            using (Surface picture = Render(reveal, revealed.ElapsedMilliseconds % TurnMs / (float)TurnMs))
                picture.Show(this, at, appear);
            shadow.Show(shade, new Point(at.X - Blur, at.Y - Blur + Drop), appear);
            bool turning = kind == Kind.Working || (asking && talk.Waiting);
            if (!turning && appear >= 1 && reveal >= 1 && Answer() >= 1) frames.Stop();
        }

        double Answer() { return answered.IsRunning ? Ease(answered.ElapsedMilliseconds / (double)RevealMs) : 1; }

        static double Ease(double t) { return t >= 1 ? 1 : 1 - Math.Pow(1 - Math.Max(0, t), 4); }

        void Redraw() { if (Visible && !frames.Enabled) Frame(); }

        public Surface Render(double reveal, float turn)
        {
            Surface picture = new Surface(card.Width, card.Height);
            Draw(picture.Graphics, reveal, turn);
            Card.Round(picture, Corner);
            return picture;
        }

        void Draw(Graphics g, double reveal, float turn)
        {
            g.Clear(Palette.Background);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath edge = Rounded(new RectangleF(0.5f, 0.5f, card.Width - 1, card.Height - 1), Corner - 0.5f))
            using (Pen pen = new Pen(Palette.Border)) g.DrawPath(pen, edge);
            if (kind == Kind.Working)
            {
                DrawBars(g);
                DrawRing(g, copyButton, turn);
                return;
            }
            DrawText(g, reveal);
            if (kind == Kind.Translation)
            {
                DrawButton(g, askButton, AskGlyph, over == Spot.Ask, asking, reveal);
                DrawButton(g, copyButton, copied ? DoneGlyph : CopyGlyph, over == Spot.Copy, copied, reveal);
            }
            if (asking) DrawQuestions(g, turn);
            if (light.HasValue)
                using (Bitmap icon = TrayIcon.Draw(P(16), light.Value, Palette.Muted))
                    g.DrawImageUnscaled(icon, P(12), view.Y + (lineHeight - icon.Height) / 2 + P(1));
        }

        void DrawText(Graphics g, double reveal)
        {
            g.SetClip(view);
            Color ink = Mix(Palette.Background, Palette.Text, reveal), soft = Mix(Palette.Background, Palette.Muted, reveal);
            for (int i = scroll / lineHeight; i < lines.Items.Count && i * lineHeight - scroll < view.Height; i++)
                TextRenderer.DrawText(g, lines.Items[i], body, new Rectangle(view.X, view.Y - scroll + i * lineHeight, view.Width, lineHeight),
                    ink, TextLines.Flags | TextFormatFlags.VerticalCenter);
            if (note != null)
            {
                TextFormatFlags at = TextLines.Flags | TextFormatFlags.VerticalCenter | (noteInline ? TextFormatFlags.Right : TextFormatFlags.Left);
                int y = view.Y - scroll + (noteInline ? 0 : textHeight + P(6));
                TextRenderer.DrawText(g, note, small, new Rectangle(view.X, y, view.Width, lineHeight), soft, at);
            }
            g.ResetClip();
            DrawThumb(g, copyButton.Bottom + P(6), (asking ? row : card.Height) - P(8), view.Height, contentHeight, scroll);
        }

        void DrawThumb(Graphics g, int top, int bottom, int seen, int all, int at)
        {
            if (all <= seen) return;
            int room = bottom - top, tall = Math.Max(P(20), room * seen / all);
            Fill(g, Palette.Thumb, new RectangleF(card.Width - P(8), top + (room - tall) * at / (all - seen), P(3), tall), P(3) / 2f);
        }

        void DrawQuestions(Graphics g, float turn)
        {
            if (!talk.Empty)
            {
                using (Pen pen = new Pen(Palette.Border)) g.DrawLine(pen, box.X, row, box.Right - 1, row);
                talk.Draw(g, talkView, Answer(), P(8));
                DrawThumb(g, talkView.Y, talkView.Bottom, talkView.Height, talk.Height, talk.Scroll);
            }
            Fill(g, Palette.Field, box, P(6));
            using (GraphicsPath edge = Rounded(new RectangleF(box.X + 0.5f, box.Y + 0.5f, box.Width - 1, box.Height - 1), P(6)))
            using (Pen pen = new Pen(Palette.Thumb)) g.DrawPath(pen, edge);
            if (talk.Waiting) DrawRing(g, sendButton, turn);
            else DrawButton(g, sendButton, SendGlyph, over == Spot.Send, field.Words.Length > 0, 1);
        }

        // A bar for each line of the text being translated: Italian takes about the same room.
        void DrawBars(Graphics g)
        {
            int tall = P(8);
            for (int i = 0; i < lines.Items.Count && i * lineHeight < view.Height; i++)
                if (lines.Widths[i] > 0)
                    Fill(g, Palette.Bar, new RectangleF(view.X, view.Y + i * lineHeight + (lineHeight - tall) / 2f + P(1), Math.Max(tall, lines.Widths[i]), tall), tall / 2f);
        }

        void DrawRing(Graphics g, Rectangle place, float turn)
        {
            float side = P(14), x = place.X + (place.Width - side) / 2f, y = place.Y + (place.Height - side) / 2f + P(0.7f);
            using (Pen track = new Pen(Palette.Bar, 1.75f * scale)) g.DrawEllipse(track, x, y, side, side);
            using (Pen arc = new Pen(Palette.Accent, 1.75f * scale) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawArc(arc, x, y, side, side, turn * 360 - 90, 100);
        }

        void DrawButton(Graphics g, Rectangle place, string glyph, bool under, bool lit, double reveal)
        {
            if (under) Fill(g, Palette.Hover, place, P(5));
            Color ink = Mix(Palette.Background, lit || under ? Palette.Accent : Palette.Muted, reveal);
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            using (SolidBrush brush = new SolidBrush(ink))
            using (StringFormat center = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(glyph, icons, brush, new RectangleF(place.X, place.Y + P(1.4f), place.Width, place.Height), center);
        }

        public static void Fill(Graphics g, Color color, RectangleF r, float radius)
        {
            using (GraphicsPath path = Rounded(r, radius))
            using (SolidBrush brush = new SolidBrush(color)) g.FillPath(brush, path);
        }

        static GraphicsPath Rounded(RectangleF r, float radius)
        {
            float d = Math.Min(2 * radius, Math.Min(r.Width, r.Height));
            GraphicsPath path = new GraphicsPath();
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static Color Mix(Color a, Color b, double t)
        {
            return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            int by = -e.Delta * 3 * lineHeight / 120, before = scroll;
            if (asking && e.Y >= row)
            {
                if (talk.ScrollBy(by, talkView.Height)) Redraw();
                return;
            }
            scroll = Math.Max(0, Math.Min(contentHeight - view.Height, scroll + by));
            if (scroll != before) Redraw();
        }

        // The whole right end of the row answers, not only the drawn squares.
        Spot At(Point p)
        {
            if (kind != Kind.Translation) return Spot.None;
            if (p.X >= askButton.X - P(4) && p.Y <= askButton.Bottom + P(6)) return p.X < copyButton.X - P(1) ? Spot.Ask : Spot.Copy;
            return asking && !talk.Waiting && p.X >= sendButton.X - P(4) && box.Contains(p) ? Spot.Send : Spot.None;
        }

        protected override void OnMouseMove(MouseEventArgs e) { Hovering(At(e.Location)); }

        protected override void OnMouseLeave(EventArgs e) { Hovering(Spot.None); }

        void Hovering(Spot now)
        {
            Cursor = now != Spot.None ? Cursors.Hand : Cursors.Default;
            if (now == over) return;
            over = now;
            Redraw();
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            Spot at = At(e.Location);
            if (at == Spot.Ask) SwitchAsking();
            else if (at == Spot.Send) Send();
            else if (at == Spot.Copy) Copy();
        }

        void Copy()
        {
            try { Clipboard.SetDataObject(text, true, 5, 50); }
            catch (Exception) { return; }   // another program holds the clipboard: the icon does not change
            copied = true;
            Redraw();
            After(1500, delegate { copied = false; Redraw(); });
        }
    }
}
