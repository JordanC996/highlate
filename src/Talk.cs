using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace Highlate
{
    // A question about the text and what came of it: an answer, or a problem.
    class Exchange
    {
        public string Question, Answer, Note, Problem;
        public bool Waiting { get { return Answer == null && Problem == null; } }
    }

    // The questions and answers under the translation, broken into lines for the width of the card.
    class Talk
    {
        enum Ink { Question, Answer, Soft, Bar }

        struct Line { public string Text; public Font Font; public Ink Ink; public int Y, Width; public bool Last; }

        readonly List<Exchange> exchanges = new List<Exchange>();
        readonly List<Line> lines = new List<Line>();
        readonly Font body, small;
        int lineHeight, lastTop;

        public int Height { get; private set; }
        public int Scroll { get; private set; }

        public Talk(Font body, Font small)
        {
            this.body = body;
            this.small = small;
        }

        public bool Empty { get { return exchanges.Count == 0; } }
        public bool Waiting { get { return !Empty && exchanges[exchanges.Count - 1].Waiting; } }

        public void Clear() { exchanges.Clear(); }

        // The answered ones, which the AI is reminded of.
        public List<Exchange> Answered() { return exchanges.FindAll(delegate(Exchange e) { return e.Answer != null; }); }

        public Exchange Add(string question)
        {
            exchanges.RemoveAll(delegate(Exchange e) { return e.Problem != null; });   // it is being asked again
            Exchange added = new Exchange { Question = question };
            exchanges.Add(added);
            return added;
        }

        public void LayOut(Graphics g, int width, int lineHeight, float scale)
        {
            this.lineHeight = lineHeight;
            lines.Clear();
            int y = 0;
            for (int i = 0; i < exchanges.Count; i++)
            {
                Exchange e = exchanges[i];
                bool last = i == exchanges.Count - 1;
                if (i > 0) y += (int)(16 * scale);
                lastTop = y;
                Write(g, e.Question, body, Ink.Question, width, last, ref y);
                y += (int)(4 * scale);
                if (e.Waiting)
                    foreach (float part in new[] { 0.94f, 1f, 0.58f })
                    {
                        lines.Add(new Line { Ink = Ink.Bar, Y = y, Width = (int)(width * part), Last = last });
                        y += lineHeight;
                    }
                else Write(g, e.Answer ?? e.Problem, body, e.Answer != null ? Ink.Answer : Ink.Soft, width, last, ref y);
                if (e.Note == null) continue;
                y += (int)(4 * scale);
                Write(g, e.Note, small, Ink.Soft, width, last, ref y);
            }
            Height = y;
        }

        void Write(Graphics g, string text, Font font, Ink ink, int width, bool last, ref int y)
        {
            foreach (string line in new TextLines(g, text, font, width).Items)
            {
                lines.Add(new Line { Text = line, Font = font, Ink = ink, Y = y, Width = width, Last = last });
                y += line.Length == 0 ? lineHeight / 2 : lineHeight;   // between two paragraphs half a line is enough
            }
        }

        // The newest question goes to the top, or as high as the end of the text allows.
        public void ShowNewest(int room) { Scroll = Math.Max(0, Math.Min(lastTop, Height - room)); }

        public bool ScrollBy(int by, int room)
        {
            int before = Scroll;
            Scroll = Math.Max(0, Math.Min(Height - room, Scroll + by));
            return Scroll != before;
        }

        // "reveal" is how far the newest exchange has come out of the background.
        public void Draw(Graphics g, Rectangle view, double reveal, int bar)
        {
            g.SetClip(view);
            foreach (Line line in lines)
            {
                int y = view.Y + line.Y - Scroll;
                if (y < view.Y || y + lineHeight > view.Bottom) continue;   // no line cut in half
                if (line.Ink == Ink.Bar)
                {
                    Bubble.Fill(g, Palette.Bar, new RectangleF(view.X, y + (lineHeight - bar) / 2f, line.Width, bar), bar / 2f);
                    continue;
                }
                Color ink = line.Ink == Ink.Answer ? Palette.Text : line.Ink == Ink.Question ? Palette.Question : Palette.Muted;
                if (line.Last && line.Ink != Ink.Question) ink = Bubble.Mix(Palette.Background, ink, reveal);
                TextRenderer.DrawText(g, line.Text, line.Font, new Rectangle(view.X, y, view.Width, lineHeight), ink,
                    TextLines.Flags | TextFormatFlags.VerticalCenter);
            }
            g.ResetClip();
        }
    }
}
