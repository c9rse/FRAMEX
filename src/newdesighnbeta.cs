using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Framex
{
    class MainWindow : Form
    {
        OverlayForm app;
        Panel content;
        Button[] nav;
        Panel[] page;
        GButton[] posB = new GButton[8];
        GButton[] layB = new GButton[2];
        GButton[] sizB = new GButton[4];
        List<GButton> fonB = new List<GButton>();
        GButton[] styB = new GButton[5];
        GButton[] linB = new GButton[4];
        GButton[] colB = new GButton[4];
        Label stat;
        Label diagText;
        GButton rtssBtn;
        TextBox sysBox;
        bool sync;
        int sel = -1;

        // --- ПАЛИТРА (ГРАФИТ) ---
        static readonly Color BG = Color.FromArgb(18, 18, 20);
        static readonly Color SIDE = Color.FromArgb(12, 12, 14);
        static readonly Color PAGE = Color.FromArgb(26, 26, 29); // Фон карточек
        static readonly Color BTN = Color.FromArgb(38, 38, 42);
        static readonly Color TXT = Color.FromArgb(245, 245, 250);
        static readonly Color DIM = Color.FromArgb(150, 150, 160);

        static readonly Font UI_FONT = new Font("Segoe UI Semibold", 10.5f);
        static readonly Font UI_FONT_SMALL = new Font("Segoe UI", 9.5f);
        static readonly Font HEADER_FONT = new Font("Segoe UI Semibold", 18f, FontStyle.Bold);
        
        // Шрифт для заголовков секций (жирнее и больше)
        static readonly Font SEC_FONT = new Font("Segoe UI", 11f, FontStyle.Bold);

        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        public MainWindow(OverlayForm a)
        {
            app = a;
            Text = "FRAMEX";
            try { Icon = OverlayForm.AppIcon(); } catch (Exception) { }
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(960, 700);
            MinimumSize = new Size(920, 660);
            BackColor = BG;
            Font = UI_FONT_SMALL;
            MinimizeBox = false;
            DoubleBuffered = true;

            BuildNav();
            BuildPages();
            SelectPage(0);
            RefreshUi();

            var tmr = new Timer();
            tmr.Interval = 500;
            tmr.Tick += delegate
            {
                if (stat != null && app != null) stat.Text = app.StatusLine();
                if (diagText != null && sel == 5) diagText.Text = string.Join("\n", OverlayForm.DiagLines());
                if (sysBox != null && sel == 6)
                {
                    string s = SysInfo.Text();
                    if (sysBox.Text != s) sysBox.Text = s;
                }
            };
            tmr.Start();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                int one = 1;
                if (DwmSetWindowAttribute(Handle, 20, ref one, 4) != 0) DwmSetWindowAttribute(Handle, 19, ref one, 4);
                int round = 2; DwmSetWindowAttribute(Handle, 33, ref round, 4);
                int backdrop = 2; DwmSetWindowAttribute(Handle, 38, ref backdrop, 4);
            }
            catch { }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); return; }
            base.OnFormClosing(e);
        }

        protected override void OnActivated(EventArgs e) { base.OnActivated(e); RefreshUi(); }

        // ---------------- МЕНЮ ----------------
        void BuildNav()
        {
            var side = new Panel();
            side.BackColor = SIDE;
            side.Location = new Point(0, 0);
            side.Size = new Size(220, ClientSize.Height);
            side.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left;

            var head = new Panel();
            head.BackColor = SIDE;
            head.Location = new Point(0, 0);
            head.Size = new Size(220, 80);
            
            var logoPic = new PictureBox();
            logoPic.SizeMode = PictureBoxSizeMode.Zoom;
            logoPic.Size = new Size(44, 44);
            logoPic.Location = new Point(24, 18);
            logoPic.BackColor = Color.Transparent;
            try { logoPic.Image = Image.FromFile("logo.png"); } catch { }
            
            head.Controls.Add(logoPic);
            side.Controls.Add(head);

            var flow = new FlowLayoutPanel();
            flow.Location = new Point(0, 80);
            flow.Size = new Size(220, ClientSize.Height - 80);
            flow.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            flow.FlowDirection = FlowDirection.TopDown;
            flow.WrapContents = false;
            flow.AutoScroll = false;
            flow.BackColor = SIDE;
            flow.Padding = new Padding(12, 12, 12, 12);
            side.Controls.Add(flow);

            string[] names = { "Позиция", "Вид панели", "Шрифт", "Стиль", "Цвет", "Диагностика", "О системе", "О программе" };
            int[] icons = { 0, 1, 3, 4, 6, 7, 8, 9 };
            nav = new Button[names.Length + 1];
            for (int i = 0; i < names.Length; i++)
            {
                int idx = i;
                var b = MakeNav(names[i], icons[i]);
                b.Click += delegate { SelectPage(idx); };
                flow.Controls.Add(b);
                nav[i] = b;
            }

            var sep = new Label();
            sep.BackColor = SIDE;
            sep.Size = new Size(196, 24);
            flow.Controls.Add(sep);

            var ex = MakeNav("Выход", 10);
            ex.ForeColor = Color.FromArgb(255, 130, 140);
            ex.Click += delegate { Application.Exit(); };
            flow.Controls.Add(ex);
            nav[names.Length] = ex;

            Controls.Add(side);

            side.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var pen = new Pen(Color.FromArgb(40, 40, 45)))
                    e.Graphics.DrawLine(pen, side.Width - 1, 0, side.Width - 1, side.Height);
            };
        }

        Button MakeNav(string text, int kind)
        {
            var b = new NavButton();
            b.Text = text;
            b.Font = UI_FONT;
            b.ForeColor = Color.FromArgb(190, 200, 210);
            b.Size = new Size(196, 42);
            b.Margin = new Padding(0, 4, 0, 4);
            b.Cursor = Cursors.Hand;
            b.Image = NavIcon(kind);
            return b;
        }

        void SelectPage(int i)
        {
            sel = i;
            for (int k = 0; k < nav.Length; k++)
            {
                bool on = (k == i);
                var nb = nav[k] as NavButton;
                if (nb != null) { nb.Active = on; nb.Invalidate(); }
                if (k == nav.Length - 1) nav[k].ForeColor = Color.FromArgb(255, 130, 140);
                else nav[k].ForeColor = on ? Color.White : Color.FromArgb(190, 200, 210);
            }
            for (int k = 0; k < page.Length; k++) page[k].Visible = (k == i);
        }

        // ---------------- СТРАНИЦЫ ----------------
        void BuildPages()
        {
            content = new Panel();
            content.BackColor = BG;
            content.Location = new Point(220, 0);
            content.Size = new Size(ClientSize.Width - 220, ClientSize.Height);
            content.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            Controls.Add(content);

            page = new Panel[8];
            page[0] = BuildPos();
            page[1] = BuildPanel();
            page[2] = BuildFont();
            page[3] = BuildStyle();
            page[4] = BuildColor();
            page[5] = BuildDiag();
            page[6] = BuildSystem();
            page[7] = BuildAbout();
            for (int i = 0; i < 8; i++) { page[i].Dock = DockStyle.Fill; page[i].Visible = false; }

            stat = new Label();
            stat.ForeColor = DIM;
            stat.BackColor = Color.Transparent;
            stat.Font = new Font("Consolas", 9.5f, FontStyle.Bold);
            stat.TextAlign = ContentAlignment.TopRight;
            stat.AutoSize = false;
            stat.Size = new Size(500, 22);
            stat.Location = new Point(content.ClientSize.Width - 530, content.ClientSize.Height - 44);
            stat.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            content.Controls.Add(stat);
            stat.BringToFront();
        }

        Panel NewPage(string title)
        {
            var p = new Panel();
            p.BackColor = BG;
            var h = new Label();
            h.Text = title;
            h.Font = HEADER_FONT;
            h.ForeColor = TXT;
            h.BackColor = BG;
            h.AutoSize = true;
            h.Location = new Point(40, 30);
            p.Controls.Add(h);
            content.Controls.Add(p);
            return p;
        }

        // Кастомный заголовок секции, который рисуется на карточке без черных квадратов
        class SecLabel : Label
        {
            public SecLabel()
            {
                AutoSize = false;
                BackColor = Color.Transparent;
                ForeColor = Color.FromArgb(200, 200, 210);
                Font = new Font("Segoe UI", 11f, FontStyle.Bold);
                SetStyle(ControlStyles.SupportsTransparentBackColor, true);
                SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                // Очищаем фон цветом родителя, чтобы не было артефактов
                e.Graphics.Clear(Parent != null ? Parent.BackColor : Color.Black);
                TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, ForeColor, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
            }
        }

        GButton MakeOption(Panel p, string text, int x, int y, int w, int h, EventHandler onClick)
        {
            var b = new GButton();
            b.Text = text;
            b.Size = new Size(w, h);
            b.Location = new Point(x, y);
            b.Font = UI_FONT;
            b.Radius = 12;
            b.Cursor = Cursors.Hand;
            if (onClick != null) b.Click += onClick;
            p.Controls.Add(b);
            return b;
        }

        // Заметка (без черного фона)
        class NoteLabel : Label
        {
            public NoteLabel()
            {
                AutoSize = false;
                BackColor = Color.Transparent;
                ForeColor = Color.FromArgb(150, 150, 160);
                Font = new Font("Segoe UI", 9.5f);
                SetStyle(ControlStyles.SupportsTransparentBackColor, true);
                SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.Clear(Parent != null ? Parent.BackColor : Color.Black);
                TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, ForeColor, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
            }
        }

        // Безопасная карточка, которая перерисовывает фон
        class CardPanel : Panel
        {
            public CardPanel()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
                BackColor = Color.Transparent;
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
                using (var path = Rounding.Rect(r, 20))
                {
                    using (var br = new LinearGradientBrush(r, Color.FromArgb(242, 35, 35, 40), Color.FromArgb(242, 22, 22, 26), 90f))
                        e.Graphics.FillPath(br, path);
                    using (var pen = new Pen(Color.FromArgb(75, 255, 255, 255), 1f))
                        e.Graphics.DrawPath(pen, path);
                }
            }
        }

        // ---------------- СТРАНИЦА 0: ПОЗИЦИЯ ----------------
        Panel BuildPos()
        {
            var p = NewPage("Позиция на экране");
            
            var card = new CardPanel();
            card.Location = new Point(24, 76);
            card.Size = new Size(520, 320);
            p.Controls.Add(card);

            int startX = 20, startY = 20, btnW = 220, btnH = 44, gapX = 20, gapY = 16;

            string[] titles = OverlayForm.PosTitles();
            for (int i = 0; i < 8; i++)
            {
                int idx = i;
                int col = i % 2, row = i / 2;
                posB[i] = MakeOption(card, titles[i], startX + col * (btnW + gapX), startY + row * (btnH + gapY), btnW, btnH,
                    delegate { if (sync) return; app.ApplyCorner(idx); app.SaveSettings(); RefreshUi(); });
            }
            
            var note = new NoteLabel();
            note.Text = "Где панель находится поверх других окон";
            note.Location = new Point(startX, startY + 4 * (btnH + gapY) + 10);
            note.Size = new Size(400, 20);
            card.Controls.Add(note);

            return p;
        }

        // ---------------- СТРАНИЦА 1: ВИД ПАНЕЛИ ----------------
        Panel BuildPanel()
        {
            var p = NewPage("Вид панели");
            
            var card = new CardPanel();
            card.Location = new Point(24, 76);
            card.Size = new Size(940, 420);
            p.Controls.Add(card);

            int startX = 30, startY = 20, btnW = 220, btnH = 44, gapX = 20, gapY = 16;

            // Раскладка
            var sec1 = new SecLabel { Text = "Раскладка", Location = new Point(startX, startY), Size = new Size(200, 24) };
            card.Controls.Add(sec1);
            string[] lays = { "В столбик", "В строку" };
            for (int i = 0; i < 2; i++)
            {
                int idx = i;
                layB[i] = MakeOption(card, lays[i], startX + i * (btnW + gapX), startY + 34, btnW, btnH,
                    delegate { if (sync) return; app.SetLayout(idx); RefreshUi(); });
            }

            // Размер
            var sec2 = new SecLabel { Text = "Размер", Location = new Point(startX, startY + 110), Size = new Size(200, 24) };
            card.Controls.Add(sec2);
            string[] sn = { "Мелкая", "Обычная", "Крупная", "Очень крупная" };
            for (int i = 0; i < 4; i++)
            {
                int idx = i;
                sizB[i] = MakeOption(card, sn[i], startX + i * (btnW + gapX), startY + 144, btnW, btnH,
                    delegate { if (sync) return; app.SetScaleIdx(idx); RefreshUi(); });
            }

            // Строки
            var sec3 = new SecLabel { Text = "Строки", Location = new Point(startX, startY + 220), Size = new Size(200, 24) };
            card.Controls.Add(sec3);
            string[] ln = { "FPS", "GPU", "CPU", "RAM" };
            for (int i = 0; i < 4; i++)
            {
                int idx = i;
                linB[i] = MakeOption(card, ln[i], startX + i * (btnW + gapX), startY + 254, btnW, btnH,
                    delegate { if (sync) return; app.SetLine(idx, !app.CfgLine(idx)); RefreshUi(); });
            }
            
            var note = new NoteLabel();
            note.Text = "Нельзя выключить все строки сразу";
            note.Location = new Point(startX, startY + 330);
            note.Size = new Size(400, 20);
            card.Controls.Add(note);

            return p;
        }

        // ---------------- СТРАНИЦА 2: ШРИФТ ----------------
        Panel BuildFont()
        {
            var p = NewPage("Шрифт");
            var avail = new List<string>();
            foreach (string f in OverlayForm.FontNames())
                if (OverlayForm.FontExists(f)) avail.Add(f);
            fonB.Clear();

            int rows = (avail.Count + 2) / 3;
            var card = new CardPanel();
            card.Location = new Point(24, 76);
            card.Size = new Size(940, rows * 64 + 60);
            p.Controls.Add(card);

            int startX = 30, startY = 20, btnW = 280, btnH = 48, gapX = 20, gapY = 16;

            for (int i = 0; i < avail.Count; i++)
            {
                string fname = avail[i];
                int col = i % 3, row = i / 3;
                var b = MakeOption(card, fname, startX + col * (btnW + gapX), startY + row * (btnH + gapY), btnW, btnH,
                    delegate { if (sync) return; app.SetFontName(fname); RefreshUi(); });
                
                b.Font = new Font(fname, 11f, FontStyle.Regular);
                b.Tag = fname;
                fonB.Add(b);
            }

            var note = new NoteLabel();
            note.Text = "Доступные моноширинные шрифты системы";
            note.Location = new Point(startX, startY + rows * (btnH + gapY) + 10);
            note.Size = new Size(400, 20);
            card.Controls.Add(note);

            return p;
        }

        // ---------------- СТРАНИЦА 3: СТИЛЬ ----------------
        Panel BuildStyle()
        {
            var p = NewPage("Стиль панели");
            var card = new CardPanel();
            card.Location = new Point(24, 76);
            card.Size = new Size(400, 380);
            p.Controls.Add(card);

            int startX = 30, startY = 20, btnW = 280, btnH = 48, gapY = 12;

            string[] st = { "По умолчанию", "Без фона", "Стекло", "Неон", "Классика" };
            for (int i = 0; i < 5; i++)
            {
                int idx = i;
                styB[i] = MakeOption(card, st[i], startX, startY + i * (btnH + gapY), btnW, btnH,
                    delegate { if (sync) return; app.SetStyle(idx); RefreshUi(); });
            }

            var note = new NoteLabel();
            note.Text = "Визуальное оформление фона и рамки";
            note.Location = new Point(startX, startY + 5 * (btnH + gapY) + 10);
            note.Size = new Size(400, 20);
            card.Controls.Add(note);

            return p;
        }

        // ---------------- СТРАНИЦА 4: ЦВЕТ ----------------
        Panel BuildColor()
        {
            var p = NewPage("Цвет каждой строки");
            var card = new CardPanel();
            card.Location = new Point(24, 76);
            card.Size = new Size(500, 280);
            p.Controls.Add(card);

            int startX = 30, startY = 20, btnW = 180, btnH = 48, gapX = 20, gapY = 16;

            string[] ln = { "FPS", "GPU", "CPU", "RAM" };
            for (int i = 0; i < 4; i++)
            {
                int idx = i;
                int col = i % 2, row = i / 2;
                colB[i] = MakeOption(card, ln[idx], startX + col * (btnW + gapX), startY + row * (btnH + gapY), btnW, btnH,
                    delegate { app.PickColor(idx); RefreshUi(); });
            }

            var reset = MakeOption(card, "Сбросить (по стилю)", startX, startY + 2 * (btnH + gapY) + 10, 240, 44,
                delegate { app.ResetColors(); RefreshUi(); });
            reset.ForeColor = Color.FromArgb(150, 150, 160);

            var note = new NoteLabel();
            note.Text = "Нажмите на кнопку, чтобы выбрать цвет";
            note.Location = new Point(startX, startY + 2 * (btnH + gapY) + 70);
            note.Size = new Size(400, 20);
            card.Controls.Add(note);

            return p;
        }

        // ---------------- СТРАНИЦА 5: ДИАГНОСТИКА ----------------
        Panel BuildDiag()
        {
            var p = NewPage("Диагностика");
            var card = new CardPanel();
            card.Location = new Point(24, 76);
            card.Size = new Size(700, 400);
            p.Controls.Add(card);

            int startX = 30, startY = 20;

            rtssBtn = MakeOption(card, "Режим RTSS (RivaTuner)", startX, startY, 280, 44,
                delegate { if (sync) return; app.SetFpsRtss(!app.CfgFpsRtss()); RefreshUi(); });

            var note = new NoteLabel();
            note.Text = "PresentMon — по умолчанию.";
            note.Location = new Point(startX, startY + 54);
            note.Size = new Size(400, 20);
            card.Controls.Add(note);

            diagText = new Label();
            diagText.ForeColor = TXT;
            diagText.BackColor = Color.Transparent;
            diagText.Font = new Font("Consolas", 10.5f);
            diagText.AutoSize = false;
            diagText.Location = new Point(startX, startY + 90);
            diagText.Size = new Size(600, 150);
            diagText.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.Clear(card.BackColor);
                TextRenderer.DrawText(e.Graphics, diagText.Text, diagText.Font, new Rectangle(0,0,diagText.Width,diagText.Height), diagText.ForeColor, TextFormatFlags.Left | TextFormatFlags.Top);
            };
            card.Controls.Add(diagText);

            int by = startY + 90 + 150 + 20;

            var bLog = MakeOption(card, "Открыть лог", startX, by, 180, 44, delegate { OverlayForm.OpenLog(); });
            var bCopy = MakeOption(card, "Копировать отчёт", startX + 200, by, 200, 44,
                delegate {
                    try {
                        Clipboard.SetText("FRAMEX — диагностика\r\n" + string.Join("\r\n", OverlayForm.DiagLines()));
                        bCopy.Text = "Скопировано!";
                    } catch { }
                });

            return p;
        }

        Panel BuildSystem()
        {
            var p = NewPage("О системе");
            var card = new CardPanel();
            card.Location = new Point(24, 76);
            card.Size = new Size(700, 240);
            p.Controls.Add(card);

            sysBox = new TextBox();
            sysBox.Multiline = true;
            sysBox.ReadOnly = true;
            sysBox.BorderStyle = BorderStyle.None;
            sysBox.BackColor = Color.FromArgb(30, 30, 34); // Темный фон под текст
            sysBox.ForeColor = TXT;
            sysBox.Font = new Font("Consolas", 11f);
            sysBox.Location = new Point(30, 20);
            sysBox.Size = new Size(640, 200);
            sysBox.Text = SysInfo.Text();
            card.Controls.Add(sysBox);

            return p;
        }

        Panel BuildAbout()
        {
            var p = NewPage("О программе");
            var card = new CardPanel();
            card.Location = new Point(24, 76);
            card.Size = new Size(700, 240);
            p.Controls.Add(card);

            var t = new Label();
            t.Text = "FRAMEX — оверлей-мониторинг поверх всех окон.\r\nFPS, GPU, CPU, RAM и температуры всегда на виду.";
            t.ForeColor = TXT; t.BackColor = Color.Transparent; t.AutoSize = false; 
            t.Location = new Point(30, 20);
            t.Size = new Size(600, 40);
            t.Font = UI_FONT;
            t.Paint += delegate(object s, PaintEventArgs e) {
                e.Graphics.Clear(card.BackColor);
                TextRenderer.DrawText(e.Graphics, t.Text, t.Font, new Rectangle(0,0,t.Width,t.Height), t.ForeColor, TextFormatFlags.Left | TextFormatFlags.Top);
            };
            card.Controls.Add(t);

            var v = new Label();
            v.Text = "Версия 1.1"; v.ForeColor = DIM; v.BackColor = Color.Transparent; v.AutoSize = false; 
            v.Location = new Point(30, 80); v.Size = new Size(200, 20);
            v.Font = UI_FONT_SMALL;
            v.Paint += delegate(object s, PaintEventArgs e) {
                e.Graphics.Clear(card.BackColor);
                TextRenderer.DrawText(e.Graphics, v.Text, v.Font, new Rectangle(0,0,v.Width,v.Height), v.ForeColor, TextFormatFlags.Left | TextFormatFlags.Top);
            };
            card.Controls.Add(v);

            var link = new LinkLabel();
            link.Text = "github.com/c9rse/FRAMEX";
            link.BackColor = Color.Transparent; link.ForeColor = Color.FromArgb(200,200,200); link.LinkColor = Color.FromArgb(200,200,200);
            link.VisitedLinkColor = Color.FromArgb(200,200,200); link.ActiveLinkColor = Color.White;
            link.AutoSize = false; link.Location = new Point(30, 120);
            link.Size = new Size(300, 20);
            link.Font = UI_FONT_SMALL;
            link.LinkArea = new LinkArea(0, link.Text.Length);
            link.Paint += delegate(object s, PaintEventArgs e) {
                e.Graphics.Clear(card.BackColor);
                TextRenderer.DrawText(e.Graphics, link.Text, link.Font, new Rectangle(0,0,link.Width,link.Height), link.ForeColor, TextFormatFlags.Left | TextFormatFlags.Top);
            };
            link.LinkClicked += delegate { try { Process.Start("https://github.com/c9rse/FRAMEX"); } catch { } };
            card.Controls.Add(link);

            return p;
        }

        public void RefreshUi()
        {
            if (app == null || page == null) return;
            sync = true;
            try
            {
                for (int i = 0; i < 8; i++) posB[i].Active = (app.CfgCorner() == i);
                for (int i = 0; i < 2; i++) layB[i].Active = ((app.CfgHorizontal() ? 1 : 0) == i);
                for (int i = 0; i < 4; i++) sizB[i].Active = (app.CfgScale() == i);
                for (int i = 0; i < fonB.Count; i++) fonB[i].Active = ((fonB[i].Tag as string) == app.CfgFont());
                for (int i = 0; i < 5; i++) styB[i].Active = (app.CfgStyle() == i);
                for (int i = 0; i < 4; i++) linB[i].Active = app.CfgLine(i);
                for (int i = 0; i < 4; i++)
                {
                    Color c = app.CfgColorPicked(i) ? app.CfgLineColor(i) : app.CfgTextColor(i);
                    colB[i].BackColor = c;
                    double lum = 0.299 * c.R + 0.587 * c.G + 0.114 * c.B;
                    colB[i].ForeColor = lum > 140 ? Color.Black : Color.White;
                }
                if (rtssBtn != null) rtssBtn.Active = app.CfgFpsRtss();

                for (int i = 0; i < 8; i++) posB[i].Invalidate();
                for (int i = 0; i < 2; i++) layB[i].Invalidate();
                for (int i = 0; i < 4; i++) sizB[i].Invalidate();
                for (int i = 0; i < fonB.Count; i++) fonB[i].Invalidate();
                for (int i = 0; i < 5; i++) styB[i].Invalidate();
                for (int i = 0; i < 4; i++) linB[i].Invalidate();
                if (rtssBtn != null) rtssBtn.Invalidate();
            }
            finally { sync = false; }
        }

        static Bitmap NavIcon(int kind)
        {
            var bmp = new Bitmap(16, 16);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Color c = Color.FromArgb(210, 210, 215);
                using (var pen = new Pen(c, 1.4f))
                using (var brush = new SolidBrush(c))
                {
                    switch (kind)
                    {
                        case 0: g.DrawRectangle(pen, 1.5f, 1.5f, 13, 13); g.FillRectangle(brush, 3, 3, 5, 5); break;
                        case 1: g.FillRectangle(brush, 2, 3, 12, 4); g.FillRectangle(brush, 2, 9, 12, 4); break;
                        case 2: g.DrawRectangle(pen, 1.5f, 6.5f, 6, 6); g.DrawRectangle(pen, 7.5f, 1.5f, 7, 7); break;
                        case 3: using (var f = new Font("Segoe UI", 9f, FontStyle.Bold)) g.DrawString("A", f, brush, 2, 0); break;
                        case 4: g.DrawEllipse(pen, 2, 2, 11, 11); g.FillPie(brush, 2, 2, 11, 11, -90, 180); break;
                        case 5: g.FillRectangle(brush, 2, 3, 12, 2); g.FillRectangle(brush, 2, 7, 12, 2); g.FillRectangle(brush, 2, 11, 12, 2); break;
                        case 6: g.FillEllipse(brush, 3, 3, 10, 10); break;
                        case 7: case 9: g.DrawEllipse(pen, 1.5f, 1.5f, 13, 13); using (var f = new Font("Segoe UI", 8f, FontStyle.Bold)) g.DrawString("i", f, brush, 5, 0); break;
                        case 8: g.DrawRectangle(pen, 1.5f, 2.5f, 13, 9); g.FillRectangle(brush, 6, 12.5f, 4, 2); g.FillRectangle(brush, 4.5f, 14f, 7, 1.5f); break;
                        default: g.DrawLine(pen, 2, 8, 12, 8); g.DrawLine(pen, 8, 4, 12, 8); g.DrawLine(pen, 8, 12, 12, 8); break;
                    }
                }
            }
            return bmp;
        }
    }

    // ------------------------------------------------------------------
    //  Кнопка меню
    // ------------------------------------------------------------------
    class NavButton : Button
    {
        public bool Active;
        bool over, down;
        static readonly Color BASE = Color.FromArgb(12, 12, 14);
        static readonly Color HOVER = Color.FromArgb(30, 30, 35);
        static readonly Color DOWN = Color.FromArgb(22, 22, 26);
        static readonly Color A1 = Color.FromArgb(65, 65, 75);
        static readonly Color A2 = Color.FromArgb(45, 45, 55);
        static readonly Color BORDER = Color.FromArgb(100, 100, 110);

        public NavButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = BASE;
        }

        protected override void OnMouseEnter(EventArgs e) { over = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { over = false; down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            
            using (var back = new SolidBrush(BASE)) g.FillRectangle(back, 0, 0, Width, Height);
                
            using (var path = Rounding.Rect(r, 12))
            {
                if (Active)
                {
                    using (var br = new LinearGradientBrush(r, A1, A2, 20f)) g.FillPath(br, path);
                    using (var pen = new Pen(BORDER)) g.DrawPath(pen, path);
                    using (var accent = new LinearGradientBrush(new Rectangle(1, 8, 3, Height - 16), Color.FromArgb(255, 255, 255), Color.FromArgb(150, 255, 255, 255), 90f))
                        g.FillRectangle(accent, 1, 9, 3, Height - 18);
                }
                else
                {
                    Color fill = down ? DOWN : (over ? HOVER : BASE);
                    using (var br = new SolidBrush(fill)) g.FillPath(br, path);
                }
            }
            if (Image != null) g.DrawImage(Image, 12, (Height - 16) / 2, 16, 16);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(38, 0, Width - 44, Height), ForeColor, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix);
        }
    }

    // ------------------------------------------------------------------
    //  Кнопка выбора (идеальный вид, без артефактов)
    // ------------------------------------------------------------------
    class GButton : Button
    {
        public int Radius = 12;
        private bool _active;
        public bool Active
        {
            get { return _active; }
            set { if (_active != value) { _active = value; Invalidate(); } }
        }

        bool over, down;
        
        static readonly Color FILL = Color.FromArgb(38, 38, 42);
        static readonly Color EDGE = Color.FromArgb(70, 70, 75);
        static readonly Color LABEL = Color.FromArgb(240, 240, 245);
        
        static readonly Color ACT_FILL = Color.FromArgb(80, 80, 88);
        static readonly Color ACT_EDGE = Color.FromArgb(180, 180, 185);

        public GButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat;
            BackColor = FILL;
            ForeColor = LABEL;
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e) { over = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { over = false; down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }

        static Color Shift(Color c, int d)
        {
            int r = Math.Max(0, Math.Min(255, c.R + d));
            int g = Math.Max(0, Math.Min(255, c.G + d));
            int b = Math.Max(0, Math.Min(255, c.B + d));
            return Color.FromArgb(r, g, b);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            
            // КЛЮЧЕВОЙ МОМЕНТ: Заливаем фон родительским цветом, чтобы убрать черные углы
            Color parentColor = Parent != null ? Parent.BackColor : Color.FromArgb(26,26,29);
            using (var back = new SolidBrush(parentColor))
                g.FillRectangle(back, 0, 0, Width, Height);

            Color baseFill = Active ? ACT_FILL : (BackColor == FILL ? FILL : BackColor);
            Color baseEdge = Active ? ACT_EDGE : EDGE;
            
            Color fill = Shift(baseFill, down ? -5 : (over ? 12 : 0));
            
            using (var path = Rounding.Rect(r, Radius))
            {
                using (var br = new LinearGradientBrush(r, Shift(fill, 6), Shift(fill, -4), 90f))
                    g.FillPath(br, path);
                
                using (var pen = new Pen(Shift(baseEdge, over ? 15 : 0)))
                    g.DrawPath(pen, path);
            }
            
            TextRenderer.DrawText(g, Text, Font, r, ForeColor, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }

    static class Rounding
    {
        public static GraphicsPath Rect(Rectangle r, int radius)
        {
            var p = new GraphicsPath();
            if (radius <= 0) { p.AddRectangle(r); return p; }
            int d = radius * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }
}