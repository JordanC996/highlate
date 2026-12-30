using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Highlate
{
    // Figtree (OFL 1.1, font\OFL.txt), read from the program's folder and not installed in Windows.
    static class Typeface
    {
        static readonly PrivateFontCollection files = new PrivateFontCollection();   // must outlive the fonts made from it
        static readonly FontFamily family = Load();

        public static Font At(float points) { return new Font(family, points); }

        static FontFamily Load()
        {
            string file = Path.Combine(Program.Folder, @"font\Figtree-Regular.ttf");
            try
            {
                files.AddFontFile(file);                       // for GDI+
                AddFontResourceEx(file, 0x10, IntPtr.Zero);    // for GDI, which draws the text; this process only
                return files.Families[0];
            }
            catch (Exception) { return new FontFamily("Segoe UI"); }
        }

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        static extern int AddFontResourceEx(string file, uint flags, IntPtr reserved);
    }

    // A text broken into lines. Windows can wrap by itself, but only with the font's own line spacing,
    // which in Figtree is too tight for a paragraph.
    class TextLines
    {
        public const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix
            | TextFormatFlags.SingleLine | TextFormatFlags.PreserveGraphicsClipping;

        public readonly List<string> Items = new List<string>();
        public readonly List<int> Widths = new List<int>();
        public int Widest;

        public TextLines(Graphics g, string text, Font font, int limit)
        {
            foreach (string paragraph in text.Replace("\t", "    ").Split('\n'))
            {
                string line = "";
                foreach (string word in paragraph.Split(' '))
                {
                    string longer = line.Length == 0 ? word : line + " " + word;
                    if (Measure(g, longer, font) <= limit) { line = longer; continue; }
                    if (line.Length > 0) Add(g, line, font);
                    line = word;
                    while (Measure(g, line, font) > limit)   // a word longer than the card
                    {
                        int fits = Fitting(g, line, font, limit);
                        Add(g, line.Substring(0, fits), font);
                        line = line.Substring(fits);
                    }
                }
                Add(g, line, font);
            }
        }

        void Add(Graphics g, string line, Font font)
        {
            int width = Measure(g, line, font);
            Items.Add(line);
            Widths.Add(width);
            Widest = Math.Max(Widest, width);
        }

        static int Fitting(Graphics g, string word, Font font, int limit)
        {
            int low = 1, high = word.Length - 1;
            while (low < high)
            {
                int middle = (low + high + 1) / 2;
                if (Measure(g, word.Substring(0, middle), font) <= limit) low = middle;
                else high = middle - 1;
            }
            return low > 1 && char.IsHighSurrogate(word[low - 1]) ? low - 1 : low;
        }

        public static int Measure(Graphics g, string line, Font font)
        {
            return line.Length == 0 ? 0 : TextRenderer.MeasureText(g, line, font, Size.Empty, Flags).Width;
        }
    }
}
