using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace Highlate
{
    // A text ready to translate.
    class Passage
    {
        public string Text;
        public bool Cut;
        public string Selected;      // as copied, before any tidying
        public IntPtr Window;        // where it was selected,
        public Point At;             // and where the mouse was
        public string Translation;   // the one on screen
    }

    class Answer
    {
        public string Text, Note, Problem;
    }

    // The thread that reads selections and translates, one at a time.
    class Worker
    {
        public static readonly string ExcludedFile = Path.Combine(Program.Data, "excluded.txt");
        readonly Engine engine = Program.NewEngine();
        Control window;
        Selection selection;
        System.Windows.Forms.Timer idle;

        public Worker()
        {
            if (!File.Exists(ExcludedFile))   // the user's own list: an update must not touch it
            {
                Directory.CreateDirectory(Program.Data);
                File.Copy(Path.Combine(Program.Folder, "excluded.txt"), ExcludedFile);
            }
            ManualResetEvent ready = new ManualResetEvent(false);
            Thread thread = new Thread(delegate()
            {
                window = new Control();
                selection = new Selection(window.Handle, ExcludedFile);
                idle = new System.Windows.Forms.Timer();
                idle.Interval = 60 * 1000;
                idle.Tick += delegate { idle.Stop(); engine.Unload(); };
                ready.Set();
                Application.Run();
                engine.Unload();
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();
            ready.WaitOne();
        }

        public void Stop() { window.BeginInvoke(new Action(Application.ExitThread)); }

        // "started" gets the text once it is clear that there is something to translate; "done" gets
        // null when in the end there is nothing to show. Without an AI the translation is this computer's.
        public void Translate(int wait, Ai ai, Func<bool> stale, Action<Passage> started, Action<Answer> done)
        {
            Run(wait, stale, delegate { return Work(ai, stale, started); }, done);
        }

        // "known" is null when the text is still to be read from the program in front.
        public void AskAi(Ai ai, Passage known, Func<bool> stale, Action<Passage> started, Action<Answer> done)
        {
            Run(0, stale, delegate { return WorkWith(ai, known, stale, started); }, done);
        }

        // "done" gets an exchange with the answer, or with the problem.
        public void Explain(Ai ai, Passage p, Surroundings around, List<Exchange> earlier, Exchange asked, Func<bool> stale, Action<Exchange> done)
        {
            window.BeginInvoke(new Action(delegate
            {
                Exchange result = new Exchange();
                try
                {
                    string text = around.Wait(4000, stale);
                    if (stale()) return;
                    if (text == null && earlier.Count == 0) result.Note = "Basata solo sul testo selezionato: qui quello intorno non si può leggere.";
                    result.Answer = ai.Explain(text ?? Prose.Open + p.Text + Prose.Close, p.Translation, earlier, asked.Question, stale);
                }
                catch (Ai.Failure failure) { result.Problem = failure.Message + "."; }
                catch (Exception e) { result.Problem = "Risposta non riuscita: " + e.Message; }
                if (result.Problem != null) result.Note = null;
                if (!stale()) done(result);
            }));
        }

        void Run(int wait, Func<bool> stale, Func<Answer> work, Action<Answer> done)
        {
            window.BeginInvoke(new Action(delegate
            {
                Selection.Pause(wait);
                if (stale()) return;
                Answer answer;
                try { answer = work(); }
                catch (Exception e) { answer = new Answer { Problem = "Traduzione non riuscita: " + e.Message }; }
                if (!stale()) done(answer);
            }));
        }

        Answer Work(Ai ai, Func<bool> stale, Action<Passage> started)
        {
            string problem;
            Passage p = Selected(stale, 600, out problem);
            if (problem != null) return new Answer { Problem = problem };
            return p == null || stale() ? null : Unasked(p, ai, stale, started);
        }

        // For a selection that may have been made for another reason: silent when there is nothing to
        // say, and a text already in Italian is not even sent.
        Answer Unasked(Passage p, Ai ai, Func<bool> stale, Action<Passage> started)
        {
            if (Prose.IsItalian(p.Text)) return null;
            started(p);
            return ai != null ? FromAi(ai, p, stale) : Worth(p, Local(p.Text));
        }

        // Asked for with a key press, so it always answers something.
        Answer WorkWith(Ai ai, Passage p, Func<bool> stale, Action<Passage> started)
        {
            if (p == null)
            {
                string problem;
                p = Selected(stale, 3000, out problem);
                if (problem == null && p == null)
                    problem = selection.Refused ? "In questo programma il traduttore è escluso." : "Seleziona un testo, poi premi Ctrl+Alt+C.";
                if (problem != null) return new Answer { Problem = problem };
            }
            started(p);
            return FromAi(ai, p, stale) ?? new Answer { Problem = "Il testo è già in italiano." };
        }

        // When the AI cannot answer, the translation of this computer with the reason.
        Answer FromAi(Ai ai, Passage p, Func<bool> stale)
        {
            try
            {
                string better = ai.Translate(p.Text, stale);
                return better == null ? null : Worth(p, better);
            }
            catch (Ai.Failure failure)
            {
                Answer local = Worth(p, Local(p.Text));
                if (local == null) return new Answer { Problem = failure.Message + "." };
                local.Note = failure.Message + ": questa è la traduzione del PC";
                return local;
            }
        }

        Passage Selected(Func<bool> stale, int patience, out string problem)
        {
            bool cut;
            string selected = selection.Read(stale, patience, out problem), text = Prose.Prepare(selected, out cut);
            return text == null ? null : new Passage { Text = text, Cut = cut, Selected = selected, Window = selection.Source };
        }

        string Local(string text)
        {
            idle.Stop();
            string translation = engine.Translate(text).Trim();
            idle.Start();
            return translation;
        }

        // Null when the translation says nothing new.
        static Answer Worth(Passage p, string translation)
        {
            if (translation.Length == 0) return null;
            bool same = Prose.Unchanged(p.Text, translation);
            if (same && !Prose.IsShort(p.Text)) return null;
            return new Answer { Text = translation, Note = same ? "resta uguale" : p.Cut ? "Solo i primi " + Prose.Limit + " caratteri" : null };
        }
    }
}
