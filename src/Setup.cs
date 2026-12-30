using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;
using System.Windows.Forms;

namespace Highlate
{
    // One window for the first start and for the settings after it: which AI to use, if any. Everything
    // here is optional, since the translation of this computer needs nothing: closing the window is a
    // fine answer. An AI counts as connected only after it has really translated a sentence.
    class Setup : Form
    {
        const string Trial = "It's raining cats and dogs.";
        public static int Tallest = int.MaxValue;                  // lowered only by the tests: a small screen

        readonly bool first;
        readonly float scale;
        readonly Font title = Typeface.At(17f), body = Typeface.At(10.5f), small = Typeface.At(9.5f);
        readonly Settings settings = Settings.Current;
        readonly HashSet<Control> away = new HashSet<Control>();   // the hidden ones: Visible says no for all until the window opens

        readonly Label heading, intro, question, privacy, tip, hint;
        readonly Option onlyPc, plan, key, local;
        readonly Option[] options;
        readonly Press chatGpt, claudeCode, connect, again, done;
        readonly LinkLabel usage, signOut, installClaude, whereKey, getOllama, getLmStudio;
        readonly ComboBox services = new ComboBox(), models = new ComboBox();
        readonly TextBox secret = new TextBox();
        readonly CheckBox every, autostart;
        readonly Label status, modelLabel;
        readonly Panel planButtons, planLinks, keyRow, localButtons, localLinks, modelRow, tipIcon;
        readonly List<Press> found = new List<Press>();

        Option chosen;
        Ai ai;                 // connected and tried
        string aiSecret;       // its key, still to be saved
        Service modelsOf;      // whose models are listed, and with which key
        string modelsKey;
        volatile int attempt;  // grows when a job under way is not wanted any more
        bool busy, filling;

        public Setup(bool first, string reason)
        {
            this.first = first;
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96f;
            Text = Program.Name;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Color.White;
            Font = body;
            KeyPreview = true;
            using (Bitmap tile = TrayIcon.Draw(SystemInformation.IconSize.Width, true, Color.Empty)) Icon = Icon.FromHandle(tile.GetHicon());

            heading = Words(first ? Program.Name + " è pronto" : "Impostazioni", title, Palette.Text);
            intro = Words("Seleziona un testo in inglese in qualsiasi programma: la traduzione in italiano compare accanto al mouse. "
                + "La fa questo PC, anche senza internet.", body, Palette.Text);
            question = Words(reason ?? (first ? "Vuoi aggiungere un'AI? Traduce meglio i modi di dire e risponde alle domande."
                : "Chi ti aiuta con i modi di dire e le domande sul testo:"), body, Palette.Text);

            onlyPc = new Option("Solo la traduzione di questo PC", "Gratis, e nessun testo esce dal computer.", body, small, scale);
            plan = new Option("Il mio abbonamento", "ChatGPT o Claude: usa il piano che paghi già.", body, small, scale);
            key = new Option("Una chiave API", "OpenAI, Claude, Gemini, Mistral o OpenRouter: paghi quello che usi.", body, small, scale);
            local = new Option("Un'AI su questo PC", "Ollama o LM Studio: gratis, ma servono diversi GB di memoria.", body, small, scale);
            options = new[] { onlyPc, plan, key, local };

            chatGpt = Button("Continua con ChatGPT", true, delegate { UsePlanOfChatGpt(); });
            claudeCode = Button("Usa Claude Code", true, delegate { UseClaudeCode(); });
            planButtons = Row(chatGpt, claudeCode);
            usage = Link("Gestisci l'uso", delegate { Open(Service.Find("chatgpt").Page); });
            signOut = Link("Esci da ChatGPT", delegate { LeaveChatGpt(); });
            installClaude = Link("Come si installa Claude Code", delegate { Open(Service.Find("claude-code").Page); });
            planLinks = Row(usage, signOut, installClaude);

            services.DropDownStyle = models.DropDownStyle = ComboBoxStyle.DropDownList;
            secret.BorderStyle = BorderStyle.FixedSingle;
            services.Font = models.Font = secret.Font = body;
            services.AccessibleName = "Servizio";
            models.AccessibleName = "Modello";
            secret.AccessibleName = "Chiave API";
            secret.UseSystemPasswordChar = true;
            foreach (Service s in Service.All) if (s.Access == Access.Key) services.Items.Add(s.Name);
            services.SelectedIndex = 0;
            services.Width = P(130);
            secret.Width = P(230);
            services.SelectedIndexChanged += delegate { if (!filling) TakeService(); };
            secret.TextChanged += delegate { if (!filling) Forget(null); };
            secret.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode != Keys.Enter) return;
                e.SuppressKeyPress = true;
                UseKey();
            };
            connect = Button("Collega", true, delegate { UseKey(); });
            keyRow = Row(services, secret, connect);
            whereKey = Link("", delegate { Open(KeyService.Page); });

            foreach (Service s in Service.All)
            {
                if (s.Access != Access.Local) continue;
                Service mine = s;
                Press use = Button("Usa " + s.Name, true, delegate { Connect(mine, null, null); });
                use.Tag = s;
                found.Add(use);
            }
            again = Button("Cerca di nuovo", false, delegate { LookForLocal(); });
            localButtons = Row(found[0], found[1], again);
            getOllama = Link("Scarica Ollama", delegate { Open(Service.Find("ollama").Page); });
            getLmStudio = Link("Scarica LM Studio", delegate { Open(Service.Find("lmstudio").Page); });
            localLinks = Row(getOllama, getLmStudio);

            status = Words("", small, Palette.Muted);
            modelLabel = Words("Modello", small, Palette.Muted);
            models.Width = P(290);
            models.SelectedIndexChanged += delegate { if (!filling) Connect(modelsOf, modelsKey, (string)models.SelectedItem); };
            modelRow = Row(modelLabel, models);

            plan.Add(planButtons, planLinks);
            key.Add(keyRow, whereKey);
            local.Add(localButtons, localLinks);

            every = Check("Usa l'AI per ogni selezione, non solo quando la chiedo con Ctrl+Alt+C", settings.Always);
            every.CheckedChanged += delegate { Arrange(); };
            autostart = Check("Avvia con Windows", first || Autostart.On);
            privacy = Words("", small, Palette.Muted);
            tip = Words("Lo accendi e lo spegni con questa icona, vicino all'orologio. Se non la vedi, clicca la freccetta ^ e trascinala fuori.", small, Palette.Text);
            tipIcon = new Panel { Size = new Size(P(22), P(22)), BackColor = Color.White };
            tipIcon.Paint += delegate(object sender, PaintEventArgs e)
            {
                using (Bitmap tile = TrayIcon.Draw(P(22), true, Color.Empty)) e.Graphics.DrawImageUnscaled(tile, 0, 0);
            };
            hint = Words("", small, Palette.Muted);
            done = Button(first ? "Inizia" : "Salva", true, delegate { Finish(); });

            Controls.AddRange(new Control[] { heading, intro, question });
            foreach (Option o in options)
            {
                Option mine = o;
                o.Picked = delegate { Choose(mine); };
                Controls.Add(o);
            }
            Controls.AddRange(new Control[] { every, autostart, privacy, tipIcon, tip, hint, done });
            KeyDown += delegate(object sender, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) Close(); };

            Start();
            Rectangle area = Screen.FromPoint(Cursor.Position).WorkingArea;
            Location = new Point(area.X + (area.Width - Width) / 2, Math.Max(area.Y, area.Y + (area.Height - Height) / 3));
        }

        int P(float v) { return (int)Math.Round(v * scale); }

        // As it was left: the AI in use is taken as connected, and only its models are asked for again.
        void Start()
        {
            ai = Ai.Chosen();
            chosen = ai == null ? onlyPc : ai.Service.Access == Access.Plan ? plan : ai.Service.Access == Access.Key ? key : local;
            filling = true;
            if (ai != null && ai.Service.Access == Access.Key) services.SelectedItem = ai.Service.Name;
            aiSecret = settings.Secret(KeyService.Id);
            secret.Text = aiSecret ?? "";
            filling = false;
            if (ai == null)
            {
                aiSecret = null;
                Say("", Palette.Muted);
                return;
            }
            if (ai.Service.Access != Access.Key) aiSecret = null;
            Fill(ai, aiSecret, ai.Model == null ? null : new List<string> { ai.Model });
            Say(InUse(), Palette.Muted);
            if (ai.Model == null) return;
            Ai known = ai;
            Work(null, delegate(Func<bool> stale)
            {
                List<string> all = known.Models(stale);
                return delegate
                {
                    if (all != null && all.Contains(known.Model)) Fill(known, aiSecret, all);
                    Say(InUse(), Palette.Muted);
                };
            });
        }

        string InUse()
        {
            if (ai.Service.Id == "chatgpt") return "Stai usando il tuo piano ChatGPT" + (ChatGpt.SignedInAs == null ? "." : ", come " + ChatGpt.SignedInAs + ".");
            return ai.Service.Id == "claude-code" ? "Stai usando il tuo piano Claude, con Claude Code." : "Stai usando " + ai.Name + ".";
        }

        void Choose(Option option)
        {
            if (option == chosen) return;
            chosen = option;
            Forget(null);
            if (option == key) TakeService();
            if (option == local) LookForLocal();
            else Arrange();
        }

        // What was connected is not any more, for this window: the settings change only at the end.
        void Forget(string say)
        {
            attempt++;
            busy = false;
            ai = null;
            aiSecret = null;
            Fill(null, null, null);
            Say(say ?? "", Palette.Muted);
        }

        Service KeyService
        {
            get { return Array.Find(Service.All, delegate(Service s) { return s.Access == Access.Key && s.Name.Equals(services.SelectedItem); }); }
        }

        void TakeService()
        {
            filling = true;
            secret.Text = settings.Secret(KeyService.Id) ?? "";
            filling = false;
            Forget(null);
        }

        void UseKey()
        {
            string typed = secret.Text.Trim();
            if (typed.Length == 0) Say("Incolla qui la chiave di " + KeyService.Name + ".", Palette.Muted);
            else if (System.Text.RegularExpressions.Regex.IsMatch(typed, @"[^\x21-\x7E]")) Say("La chiave non può contenere spazi: ricopiala tutta intera.", Bad);
            else Connect(KeyService, typed, null);
        }

        void UseClaudeCode()
        {
            if (ClaudeCode.Installed) Connect(Service.Find("claude-code"), null, null);
            else
            {
                Forget(null);
                Say("Claude Code non è su questo PC. Installalo, accedi con il tuo piano e poi torna qui.", Bad);
            }
        }

        void UsePlanOfChatGpt()
        {
            if (ChatGpt.SignedInAs != null)
            {
                Connect(Service.Find("chatgpt"), null, null);
                return;
            }
            Forget(null);
            Work("Completa l'accesso nel browser: ti aspetto qui.", delegate(Func<bool> stale)
            {
                if (!ChatGpt.SignIn(stale)) return null;
                return delegate
                {
                    Activate();
                    Connect(Service.Find("chatgpt"), null, null);
                };
            });
        }

        void LeaveChatGpt()
        {
            ChatGpt.SignOut();
            if (settings.Ai == "chatgpt")
            {
                settings.Ai = "";
                settings.Save();
            }
            Forget("Sei uscito da ChatGPT.");
        }

        void LookForLocal()
        {
            Forget(null);
            foreach (Press use in found) away.Add(use);
            Work("Cerco Ollama e LM Studio…", delegate(Func<bool> stale)
            {
                List<Press> here = new List<Press>();
                foreach (Press use in found)
                {
                    try { if (((Service)use.Tag).Connect(null, null).Models(stale) != null) here.Add(use); }
                    catch (Ai.Failure) { }    // not running
                }
                return delegate
                {
                    foreach (Press use in here) away.Remove(use);
                    Say(here.Count > 0 ? "Trovato. La prima risposta può richiedere qualche minuto, per caricare il modello."
                        : "Non ne trovo nessuno acceso. Apri Ollama, oppure in LM Studio accendi il server locale, poi cerca di nuovo.", Palette.Muted);
                };
            });
        }

        // Lists the models, picks one and has it translate a sentence: only then it can be used.
        void Connect(Service service, string key, string model)
        {
            ai = null;
            string wanted = model ?? settings.Model(service.Id);
            Work(service.Access == Access.Local ? "Carico il modello e faccio una prova: può richiedere qualche minuto…" : "Faccio una prova con " + service.Name + "…", delegate(Func<bool> stale)
            {
                Ai trying = service.Connect(key, null);
                List<string> all = trying.Models(stale);
                if (stale()) return null;
                if (all != null && all.Count == 0) throw new Ai.Failure(service.Name + " non ha ancora nessun modello: scaricane uno e riprova");
                if (all != null) trying.Model = wanted != null && all.Contains(wanted) ? wanted : service.Best(all);
                string said;
                try { said = trying.Translate(Trial, stale); }
                catch (Ai.Failure)
                {
                    if (all != null && !stale()) BeginInvoke(new Action(delegate { if (!stale()) Fill(trying, key, all); }));   // another one may work
                    throw;
                }
                if (said == null) return null;
                return delegate
                {
                    ai = trying;
                    aiSecret = key;
                    Fill(trying, key, all);
                    Say("Funziona. «" + Trial.TrimEnd('.') + "» → «" + said.TrimEnd('.') + "»", Good);
                };
            });
        }

        void Fill(Ai of, string key, List<string> all)
        {
            filling = true;
            modelsOf = of == null ? null : of.Service;
            modelsKey = key;
            models.Items.Clear();
            if (all != null)
            {
                models.Items.AddRange(all.ToArray());
                models.SelectedItem = of.Model;
            }
            filling = false;
        }

        // On a thread of its own; what it gives back is done here, unless the user has moved on.
        void Work(string saying, Func<Func<bool>, Action> job)
        {
            int mine = ++attempt;
            Func<bool> stale = delegate { return mine != attempt; };
            busy = saying != null;
            if (saying != null) Say(saying, Palette.Muted);
            Thread thread = new Thread(delegate()
            {
                Action then;
                try { then = job(stale); }
                catch (Ai.Failure failure) { then = delegate { Say(failure.Message + ".", Bad); }; }
                catch (Exception e) { then = delegate { Say("Non ha funzionato: " + e.Message, Bad); }; }
                if (then == null || stale()) return;
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        if (stale()) return;
                        busy = false;
                        then();
                        Arrange();
                    }));
                }
                catch (InvalidOperationException) { }   // the window has just been closed
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();
        }

        static readonly Color Good = Color.FromArgb(21, 101, 60), Bad = Color.FromArgb(170, 40, 30);

        void Say(string words, Color ink)
        {
            status.Text = words;
            status.ForeColor = ink;
            Arrange();
        }

        void Finish()
        {
            if (chosen != onlyPc && ai == null) return;
            settings.Ai = ai == null ? "" : ai.Service.Id;
            if (ai != null && ai.Model != null) settings.SetModel(ai.Service.Id, ai.Model);
            if (ai != null && aiSecret != null) settings.SetSecret(ai.Service.Id, aiSecret);
            settings.Always = ai != null && every.Checked;
            Autostart.On = autostart.Checked;
            Close();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            attempt++;
            settings.Welcomed = true;
            settings.Save();
            base.OnFormClosing(e);
        }

        // Everything in its place, top to bottom; the window is as tall as what it shows.
        void Arrange()
        {
            if (done == null) return;
            SuspendLayout();
            string service = ai == null ? null : ai.Service.Id;
            Show(planLinks, chosen == plan);
            Show(usage, service == "chatgpt");
            Show(signOut, chosen == plan && ChatGpt.SignedInAs != null);
            Show(installClaude, chosen == plan && !ClaudeCode.Installed);
            whereKey.Text = "Dove trovo la chiave di " + KeyService.Name + "?";
            Show(again, !busy);
            Show(localLinks, !busy && found.TrueForAll(delegate(Press p) { return away.Contains(p); }));
            Show(modelRow, models.Items.Count > 0);
            Show(status, status.Text.Length > 0);
            foreach (Press p in new[] { chatGpt, claudeCode, connect, found[0], found[1] }) p.Enabled = !busy;
            services.Enabled = secret.Enabled = models.Enabled = !busy;
            if (chosen != onlyPc) chosen.Keep(status, modelRow);

            bool withAi = chosen != onlyPc && ai != null, leaves = withAi && ai.Service.Access != Access.Local;
            Show(every, withAi);
            Show(intro, first);
            Show(tip, first);
            Show(tipIcon, first);
            privacy.Text = !withAi || !leaves ? "I testi che selezioni non escono da questo PC."
                : every.Checked ? "Ogni testo che selezioni va a " + ai.Name + ". Nei terminali e nei programmi di password non si attiva."
                : "Un testo va a " + ai.Name + " solo quando chiedi una traduzione migliore o fai una domanda, con le frasi vicine.";
            done.Enabled = chosen == onlyPc || ai != null;
            hint.Text = "Prima collega l'AI che hai scelto.";
            Show(hint, !done.Enabled && !busy);

            int most = Math.Min(Tallest, Screen.FromPoint(Location).WorkingArea.Height - P(40));
            int left = AutoScrollPosition.X, top = AutoScrollPosition.Y, x = left + P(28), width = P(540), y = top + P(22);
            y = Put(heading, x, y, width, P(4));
            y = Put(intro, x, y, width, P(14));
            y = Put(question, x, y, width, P(10));
            foreach (Option o in options)
            {
                o.Arrange(width, o == chosen, away);
                o.Location = new Point(x, y);
                y = o.Bottom + P(8);
            }
            y += P(6);
            y = Put(every, x, y, width, P(6));
            y = Put(autostart, x, y, width, P(10));
            y = Put(privacy, x, y, width, P(first ? 12 : 16));
            if (first)
            {
                tipIcon.Location = new Point(x, y + P(6));
                y = Put(tip, x + P(34), y, width - P(34), P(16));
            }
            done.Location = new Point(x + width - done.Width, y);
            hint.MaximumSize = new Size(width - done.Width - P(16), 0);
            hint.Location = new Point(x, y + (done.Height - hint.Height) / 2);
            int tall = done.Bottom - top + P(22);
            AutoScroll = tall > most;
            AutoScrollMargin = new Size(0, P(22));
            ClientSize = new Size(width + P(56) + (tall > most ? SystemInformation.VerticalScrollBarWidth : 0), Math.Min(tall, most));
            ResumeLayout(true);
            Invalidate(true);
        }

        void Show(Control c, bool yes)
        {
            if (yes) away.Remove(c);
            else away.Add(c);
            c.Visible = yes;
        }

        int Put(Control c, int x, int y, int width, int gap)
        {
            if (away.Contains(c)) return y;
            c.MaximumSize = new Size(width, 0);
            c.Location = new Point(c is Label ? x - P(2) : x, y);     // a label leaves a margin of its own
            return y + c.GetPreferredSize(new Size(width, 0)).Height + gap;
        }

        static Label Words(string words, Font font, Color ink)
        {
            return new Label { Text = words, Font = font, ForeColor = ink, AutoSize = true, UseMnemonic = false, Margin = Padding.Empty };
        }

        CheckBox Check(string words, bool on)
        {
            return new CheckBox { Text = words, Font = body, ForeColor = Palette.Text, AutoSize = true, Checked = on, UseMnemonic = false };
        }

        LinkLabel Link(string words, Action clicked)
        {
            LinkLabel link = new LinkLabel { Text = words, Font = small, AutoSize = true, LinkColor = Palette.Accent, ActiveLinkColor = Palette.Question,
                LinkBehavior = LinkBehavior.HoverUnderline, UseMnemonic = false };
            link.LinkClicked += delegate { clicked(); };
            return link;
        }

        Press Button(string words, bool strong, Action clicked)
        {
            Press button = new Press(words, body, strong, scale);
            button.Click += delegate { clicked(); };
            return button;
        }

        Panel Row(params Control[] items)
        {
            Panel row = new Panel { Tag = P(8) };
            row.Controls.AddRange(items);
            return row;
        }

        static void Open(string page)
        {
            try { Process.Start(page); }
            catch (System.ComponentModel.Win32Exception) { }   // no browser
        }
    }

    // One of the choices: a title with what it means, and what it needs when it is the chosen one.
    class Option : Panel
    {
        public Action Picked;
        readonly RadioButton radio;
        readonly Label about;
        readonly List<Control> needs = new List<Control>();
        readonly float scale;
        bool chosen;

        public Option(string words, string means, Font body, Font small, float scale)
        {
            this.scale = scale;
            DoubleBuffered = true;
            radio = new RadioButton { Text = words, Font = body, ForeColor = Palette.Text, AutoSize = true, AutoCheck = false, UseMnemonic = false };
            about = new Label { Text = means, Font = small, ForeColor = Palette.Muted, AutoSize = true, UseMnemonic = false, Margin = Padding.Empty };
            radio.AccessibleDescription = means;
            Controls.Add(radio);
            Controls.Add(about);
            radio.Click += delegate { Picked(); };
            about.Click += delegate { Picked(); };
            Click += delegate { Picked(); };
        }

        int P(float v) { return (int)Math.Round(v * scale); }

        public void Add(params Control[] items) { foreach (Control c in items) { needs.Add(c); Controls.Add(c); } }

        // The status and the models belong to whichever option is chosen.
        public void Keep(params Control[] items)
        {
            foreach (Control c in items)
                if (c.Parent != this)
                {
                    Option before = c.Parent as Option;
                    if (before != null) before.needs.Remove(c);
                    Add(c);
                }
        }

        public void Arrange(int width, bool chosen, HashSet<Control> away)
        {
            this.chosen = chosen;
            radio.Checked = chosen;
            BackColor = chosen ? Palette.Background : Color.White;
            int left = P(14), inside = left + P(18), y = P(10);
            radio.Location = new Point(left, y);
            y += radio.GetPreferredSize(Size.Empty).Height + P(1);
            about.MaximumSize = new Size(width - inside - left, 0);
            about.Location = new Point(inside, y);
            y += about.GetPreferredSize(about.MaximumSize).Height + P(10);
            foreach (Control c in needs)
            {
                bool seen = chosen && !away.Contains(c);
                c.Visible = seen;
                if (!seen) continue;
                int tall;
                if (c is Panel) tall = Spread((Panel)c, width - inside - left, away);
                else
                {
                    c.MaximumSize = new Size(width - inside - left, 0);
                    tall = c.GetPreferredSize(c.MaximumSize).Height;
                }
                if (tall == 0) { c.Visible = false; continue; }
                c.Location = new Point(inside, y);
                y += tall + P(9);
            }
            Size = new Size(width, y + (chosen && needs.Count > 0 ? P(3) : 0));
        }

        // Side by side, on one axis.
        static int Spread(Panel row, int width, HashSet<Control> away)
        {
            int x = 0, tall = 0;
            foreach (Control c in row.Controls)
            {
                c.Visible = !away.Contains(c);
                if (!away.Contains(c)) tall = Math.Max(tall, High(c));
            }
            foreach (Control c in row.Controls)
            {
                if (away.Contains(c)) continue;
                c.Location = new Point(x, (tall - High(c)) / 2);
                x += (c is Label ? c.GetPreferredSize(Size.Empty).Width : c.Width) + (int)row.Tag;
            }
            row.Size = new Size(width, tall);
            return tall;
        }

        static int High(Control c) { return c is Label ? c.GetPreferredSize(Size.Empty).Height : c.Height; }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Parent.BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Bubble.Fill(g, chosen ? Palette.Accent : Color.FromArgb(212, 220, 235), new RectangleF(0, 0, Width, Height), P(8));
            float line = chosen ? 1.5f * scale : scale;
            Bubble.Fill(g, BackColor, new RectangleF(line, line, Width - 2 * line, Height - 2 * line), P(8) - line);
        }
    }

    // A button in the colours of the popup.
    class Press : Button
    {
        readonly bool strong;
        readonly float scale;
        bool over;

        public Press(string words, Font font, bool strong, float scale)
        {
            this.strong = strong;
            this.scale = scale;
            Text = words;
            Font = font;
            UseMnemonic = false;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Size = new Size(TextRenderer.MeasureText(words, font).Width + (int)(26 * scale), (int)(32 * scale));
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e) { over = true; base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { over = false; base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Color under = Parent is Option || !(Parent is Panel) ? Parent.BackColor : Parent.Parent.BackColor;
            g.Clear(under);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            RectangleF all = new RectangleF(0, 0, Width, Height);
            float round = 6 * scale;
            Color fill = strong ? (over ? Palette.Question : Palette.Accent) : over ? Palette.Hover : Color.White, ink = strong ? Color.White : Palette.Accent;
            if (!Enabled)
            {
                fill = strong ? Palette.Border : Color.White;
                ink = strong ? Color.White : Palette.Muted;
            }
            Bubble.Fill(g, strong ? fill : Palette.Thumb, all, round);
            if (!strong) Bubble.Fill(g, fill, RectangleF.Inflate(all, -scale, -scale), round - scale);
            if (Focused && ShowFocusCues)
            {
                Bubble.Fill(g, strong ? Color.White : Palette.Accent, RectangleF.Inflate(all, -2 * scale, -2 * scale), round - 2 * scale);
                Bubble.Fill(g, fill, RectangleF.Inflate(all, -3.5f * scale, -3.5f * scale), round - 3 * scale);
            }
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, ink, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }
}
