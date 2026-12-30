using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Automation.Text;

namespace Highlate
{
    // The text before and after a selection, read from the program it was made in through UI Automation,
    // the interface of screen readers. It is read only when a question is about to be asked: a browser
    // needs a moment to answer the first time, so the search starts while the question is being typed.
    //
    // Web pages and editors tell what is selected. The browsers' PDF viewer does not: there the copied
    // words are looked for around the point where the mouse ended, or in the whole document if they
    // appear in it only once. A wrong place would be worse than none, so without a sure one there is none.
    class Surroundings
    {
        const int Span = 1500;                              // characters read on each side, before choosing the sentences
        const int NothingMs = 3000, LongestMs = 12 * 1000;  // for a program that gives no text, and for one still loading it
        static readonly Condition Texts = new AndCondition(
            new PropertyCondition(AutomationElement.IsTextPatternAvailableProperty, true),
            new OrCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit)));

        readonly Passage passage;
        readonly Func<bool> stale;
        readonly ManualResetEvent ended = new ManualResetEvent(false);
        volatile string found;
        int longest;        // of the documents seen in the last round, to know when loading is over

        public Surroundings(Passage passage, Func<bool> stale)
        {
            this.passage = passage;
            this.stale = stale;
            Thread thread = new Thread(Search);
            thread.SetApartmentState(ApartmentState.MTA);
            thread.IsBackground = true;
            thread.Start();
        }

        // The sentences around the selection, which is between Prose.Open and Prose.Close; null when
        // they could not be read in time.
        public string Wait(int ms, Func<bool> stale)
        {
            Stopwatch clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < ms && !stale() && !ended.WaitOne(0)) Selection.Pause(15);
            return found;
        }

        void Search()
        {
            Stopwatch clock = Stopwatch.StartNew();
            while (!stale() && passage.Window != IntPtr.Zero)
            {
                try { found = Look(); }
                catch (ElementNotAvailableException) { }     // the window is changing under us
                catch (InvalidOperationException) { }
                catch (ArgumentException) { }
                catch (System.Runtime.InteropServices.COMException) { }
                if (found != null || clock.ElapsedMilliseconds > (longest == 0 ? NothingMs : LongestMs)) break;
                Thread.Sleep(250);
            }
            ended.Set();
        }

        string Look()
        {
            int before = longest;
            string whole = "";
            foreach (AutomationElement element in AutomationElement.FromHandle(passage.Window).FindAll(TreeScope.Descendants | TreeScope.Element, Texts))
            {
                try
                {
                    TextPattern text = (TextPattern)element.GetCurrentPattern(TextPattern.Pattern);
                    string around = AtSelection(text) ?? AtPoint(text, element.Current.BoundingRectangle);
                    if (around != null) return around;
                    string all = text.DocumentRange.GetText(-1);
                    if (all.Length > whole.Length) whole = all;
                }
                catch (InvalidOperationException) { }        // says it has text, then does not give it
                catch (ArgumentException) { }
            }
            longest = whole.Length;
            int from, to;
            if (longest == 0 || longest != before || !Prose.Locate(whole, passage.Selected, -1, out from, out to)) return null;
            return Prose.Around(whole.Substring(Math.Max(0, from - Span), Math.Min(from, Span)), whole.Substring(from, to - from),
                whole.Substring(to, Math.Min(Span, whole.Length - to)));
        }

        string AtSelection(TextPattern text)
        {
            if (text.SupportedTextSelection == SupportedTextSelection.None) return null;
            foreach (TextPatternRange range in text.GetSelection())
            {
                string selected = range.GetText(2 * Prose.Limit);
                if (selected.Trim().Length > 0 && Prose.SameWords(selected, passage.Selected))
                    return Prose.Around(Before(range), selected, After(range));
            }
            return null;
        }

        string AtPoint(TextPattern text, System.Windows.Rect place)
        {
            System.Windows.Point at = new System.Windows.Point(passage.At.X, passage.At.Y);
            if (!place.Contains(at)) return null;
            TextPatternRange range;
            try { range = text.RangeFromPoint(at); }
            catch (ArgumentException) { return null; }       // on the margin of the page
            string before = Before(range, Span + passage.Selected.Length), all = before + After(range, Span + passage.Selected.Length);
            int from, to;
            if (!Prose.Locate(all, passage.Selected, before.Length, out from, out to)) return null;
            return Prose.Around(all.Substring(0, from), all.Substring(from, to - from), all.Substring(to));
        }

        static string Before(TextPatternRange range, int span = Span)
        {
            TextPatternRange side = range.Clone();
            side.MoveEndpointByRange(TextPatternRangeEndpoint.End, range, TextPatternRangeEndpoint.Start);
            side.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, -span);
            return side.GetText(-1);
        }

        static string After(TextPatternRange range, int span = Span)
        {
            TextPatternRange side = range.Clone();
            side.MoveEndpointByRange(TextPatternRangeEndpoint.Start, range, TextPatternRangeEndpoint.End);
            side.MoveEndpointByUnit(TextPatternRangeEndpoint.End, TextUnit.Character, span);
            return side.GetText(-1);
        }
    }
}
