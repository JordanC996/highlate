using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace Highlate
{
    // What to translate of a selection, and whether the translation is worth showing.
    static class Prose
    {
        public const int Limit = 5000;
        static readonly Regex Words = new Regex(@"[\p{L}\p{N}]+");
        static readonly Regex ListItem = new Regex(@"^\s*([•·▪◦\-–*]|\d+[.)])\s");

        // Null when the selection is not text to translate: numbers, addresses, keys, encoded data.
        public static string Prepare(string selected, out bool cut)
        {
            cut = false;
            if (selected == null) return null;
            string text = selected.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
            int letters = 0, run = 0, longest = 0;
            foreach (char c in text)
            {
                if (char.IsLetter(c)) letters++;
                run = char.IsWhiteSpace(c) ? 0 : run + 1;
                longest = Math.Max(longest, run);
            }
            if (letters < 2 || longest > 300) return null;
            if (text.IndexOfAny(new[] { ' ', '\n', '\t' }) < 0 && (text.Length > 40 || text.Contains("://") || text.Contains("@"))) return null;
            text = Unwrap(text);
            if (text.Length > Limit)
            {
                cut = true;
                int end = text.LastIndexOfAny(new[] { '.', '\n', '!', '?' }, Limit - 1);
                text = text.Substring(0, end > Limit / 2 ? end + 1 : Limit);
            }
            return text;
        }

        // PDFs and e-mails break lines in the middle of a sentence; the engine would translate each
        // piece on its own. Titles, list items and paragraphs keep their line.
        static string Unwrap(string text)
        {
            string[] lines = text.Split('\n');
            StringBuilder joined = new StringBuilder(lines[0]);
            for (int i = 1; i < lines.Length; i++)
            {
                string next = lines[i].TrimStart();
                if (!Broken(lines[i - 1], lines[i])) { joined.Append('\n').Append(lines[i]); continue; }
                while (joined.Length > 0 && char.IsWhiteSpace(joined[joined.Length - 1])) joined.Length--;
                bool hyphen = joined.Length > 1 && joined[joined.Length - 1] == '-' && char.IsLetter(joined[joined.Length - 2]) && char.IsLower(next[0]);
                if (hyphen) joined.Length--;
                else joined.Append(' ');
                joined.Append(next);
            }
            return joined.ToString();
        }

        // The second line goes on with the sentence of the first.
        static bool Broken(string line, string following)
        {
            string before = line.TrimEnd(), next = following.TrimStart().TrimStart(Open);
            return before.Length > 0 && next.Length > 0 && !ListItem.IsMatch(following)
                && (char.IsLower(next[0]) || (before.Length >= 45 && ".!?:;".IndexOf(before[before.Length - 1]) < 0));
        }

        // What marks the selected words inside the text around them.
        public const char Open = '\u27E6', Close = '\u27E7';
        const int Reach = 500, Enough = 25;
        static readonly Regex SentenceEnd = new Regex("[.!?\u2026]+[\\)\\]\"'\u201D\u2019\u00BB]*(?=\\s)");
        static readonly Regex Abbreviation = new Regex(@"(^|[\s(\[])(\p{L}|e\.g|i\.e|al|cf|vs|etc|approx|Mr|Mrs|Ms|Dr|Prof|St|No|Fig|Figs|Eq|Sec|Ref|Vol|pp?)\.$");

        // The least that makes the selected words understandable: their whole sentence, the one before
        // and the one after. A piece of a few letters (a title, a wrong split) does not count as one.
        public static string Around(string before, string chosen, string after)
        {
            before = Plain(before);
            chosen = Plain(chosen);
            string all = before + chosen + Plain(after);
            int from = before.Length, to = from + chosen.Length;
            while (from < to && char.IsWhiteSpace(all[from])) from++;
            while (to > from && char.IsWhiteSpace(all[to - 1])) to--;
            List<int> ends = Ends(all);
            int start = Previous(ends, from + 1), stop = Next(ends, to - 1, all.Length);
            int first = start, last = stop;
            do first = Previous(ends, first); while (first > 0 && start - first < Enough);
            do last = Next(ends, last, all.Length); while (last < all.Length && last - stop < Enough);
            if (start - first > Reach) first = WordAt(all, start - Reach);
            if (last - stop > Reach) last = WordAt(all, stop + Reach);
            return Unwrap((all.Substring(first, from - first) + Open + all.Substring(from, to - from) + Close + all.Substring(to, last - to)).Trim());
        }

        // Pictures leave a sign of their own in the text; a PDF ends its lines with "\r\n\n".
        static string Plain(string text)
        {
            return Regex.Replace(text.Replace("\uFFFC", "").Replace('\r', '\n').Replace('\u00A0', ' '), @"\n[ \t]*(\n[ \t]*)+", "\n");
        }

        static List<int> Ends(string text)
        {
            SortedSet<int> ends = new SortedSet<int>();
            foreach (Match m in SentenceEnd.Matches(text))
            {
                int end = m.Index + m.Length, next = end;
                while (next < text.Length && char.IsWhiteSpace(text[next])) next++;
                if (next < text.Length && char.IsLower(text[next])) continue;
                int back = Math.Max(0, m.Index - 12);
                if (m.Value == "." && Abbreviation.IsMatch(text.Substring(back, end - back))) continue;
                ends.Add(end);
            }
            for (int at = text.IndexOf('\n'), line = 0; at >= 0; line = at + 1, at = text.IndexOf('\n', at + 1))
            {
                int close = text.IndexOf('\n', at + 1);
                if (!Broken(text.Substring(line, at - line), text.Substring(at + 1, (close < 0 ? text.Length : close) - at - 1))) ends.Add(at);
            }
            return new List<int>(ends);
        }

        static int Previous(List<int> ends, int before)
        {
            int found = 0;
            foreach (int end in ends) if (end < before) found = end;
            return found;
        }

        static int Next(List<int> ends, int after, int none)
        {
            foreach (int end in ends) if (end > after) return end;
            return none;
        }

        static int WordAt(string text, int at)
        {
            while (at < text.Length && !char.IsWhiteSpace(text[at])) at++;
            return at;
        }

        // Finds the copied words in a text that another program gives with other spaces and hyphens, so
        // only letters and digits count. "near" is a position they must touch, more or less; without it
        // (-1) they must be there only once.
        public static bool Locate(string text, string chosen, int near, out int from, out int to)
        {
            from = to = 0;
            List<int> places = new List<int>();
            string letters = Letters(text, places), wanted = Letters(chosen, null);
            if (wanted.Length == 0) return false;
            int best = int.MaxValue, whole = 0, any = 0;
            for (int i = letters.IndexOf(wanted, StringComparison.Ordinal); i >= 0; i = letters.IndexOf(wanted, i + 1, StringComparison.Ordinal))
            {
                int a = places[i], b = places[i + wanted.Length - 1] + 1;
                bool word = (a == 0 || !char.IsLetterOrDigit(text[a - 1])) && (b == text.Length || !char.IsLetterOrDigit(text[b]));
                any++;
                if (word) whole++;
                int rank = 2 * (near < 0 ? 0 : Math.Max(0, Math.Max(a - near, near - b))) + (word ? 0 : 1);
                if (rank >= best) continue;
                best = rank;
                from = a;
                to = b;
            }
            return near < 0 ? whole == 1 || (whole == 0 && any == 1) : best <= 2 * 60;
        }

        // The same words, whatever the spaces and the signs that the copy adds or drops.
        public static bool SameWords(string a, string b)
        {
            a = Letters(a, null);
            b = Letters(b, null);
            int head = Math.Min(20, Math.Min(a.Length, b.Length));
            return a == b || (head == 20 && string.CompareOrdinal(a, 0, b, 0, head) == 0);
        }

        static string Letters(string text, List<int> places)
        {
            StringBuilder kept = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                if (!char.IsLetterOrDigit(text[i])) continue;
                kept.Append(text[i]);
                if (places != null) places.Add(i);
            }
            return kept.ToString();
        }

        // Text already in Italian comes back almost as it was: nothing to show.
        public static bool Unchanged(string source, string translation)
        {
            Dictionary<string, int> seen = new Dictionary<string, int>();
            int total = 0, kept = 0;
            foreach (Match m in Words.Matches(source.ToLowerInvariant()))
            {
                int n;
                seen.TryGetValue(m.Value, out n);
                seen[m.Value] = n + 1;
                total++;
            }
            foreach (Match m in Words.Matches(translation.ToLowerInvariant()))
            {
                int n;
                if (!seen.TryGetValue(m.Value, out n) || n == 0) continue;
                seen[m.Value] = n - 1;
                kept++;
            }
            return kept >= total * 0.75;
        }

        // Told by the little words that only one of the two languages has. It spares a loader that would
        // turn and vanish over a text already in Italian.
        public static bool IsItalian(string text)
        {
            int italian = 0, english = 0;
            foreach (Match m in Words.Matches(text.ToLowerInvariant()))
            {
                if (Italian.Contains(m.Value)) italian++;
                else if (English.Contains(m.Value)) english++;
            }
            return italian >= 2 && italian > 2 * english;
        }

        static readonly HashSet<string> Italian = new HashSet<string>(("il lo la gli le un una uno di del della dei delle dal dalla al alla nel nella "
            + "che è e ed non per con sono si questo questa come più anche ma se ho ha hai sul sulla ci mi ti quando").Split(' '));
        static readonly HashSet<string> English = new HashSet<string>(("the of and to is are was were that this for with it as at by from on be have has had "
            + "not you we they can will would or an but if which when your our").Split(' '));

        public static bool IsShort(string text) { return Words.Matches(text).Count <= 3; }
    }
}
