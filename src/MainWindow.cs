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

        // --- ПАЛИТРА: тёмная «графит» / светлая (переключатель в левом меню) ---
        static bool Light;                          // true = светлая тема
        static Color BG, SIDE, SIDE_H, PAGE, BTN, BTN_H, BTN_P, TXT, DIM, SILVER;
        static Color NAV_TEXT, NAV_OFF, EXIT_C, SIDE_LINE, ICON_C;
        static Color CARD_T, CARD_B, CARD_EDGE, CARD_SHINE;

        static void ApplyPalette()
        {
            if (Light)
            {
                BG = Color.FromArgb(244, 245, 247);
                SIDE = Color.FromArgb(233, 235, 239);
                SIDE_H = Color.FromArgb(222, 225, 231);
                PAGE = Color.FromArgb(252, 252, 254);
                BTN = Color.FromArgb(255, 255, 255);
                BTN_H = Color.FromArgb(240, 242, 246);
                BTN_P = Color.FromArgb(229, 232, 238);
                TXT = Color.FromArgb(32, 34, 40);
                DIM = Color.FromArgb(108, 112, 122);
                SILVER = Color.FromArgb(52, 96, 138);          // ссылки
                NAV_TEXT = Color.FromArgb(55, 60, 70);
                NAV_OFF = Color.FromArgb(116, 121, 132);
                EXIT_C = Color.FromArgb(200, 52, 64);
                SIDE_LINE = Color.FromArgb(206, 209, 215);
                ICON_C = Color.FromArgb(72, 77, 88);
                CARD_T = Color.FromArgb(252, 255, 255, 255);    // карточка сверху
                CARD_B = Color.FromArgb(252, 243, 244, 247);    // снизу
                CARD_EDGE = Color.FromArgb(45, 20, 24, 34);
                CARD_SHINE = Color.FromArgb(35, 255, 255, 255);
            }
            else
            {
                BG = Color.FromArgb(18, 18, 20);
                SIDE = Color.FromArgb(12, 12, 14);
                SIDE_H = Color.FromArgb(30, 30, 33);
                PAGE = Color.FromArgb(26, 26, 29);
                BTN = Color.FromArgb(35, 35, 38);
                BTN_H = Color.FromArgb(50, 50, 55);
                BTN_P = Color.FromArgb(28, 28, 30);
                TXT = Color.FromArgb(240, 240, 245);
                DIM = Color.FromArgb(140, 140, 150);
                SILVER = Color.FromArgb(200, 200, 200);
                NAV_TEXT = Color.FromArgb(198, 213, 229);
                NAV_OFF = Color.FromArgb(153, 174, 193);
                EXIT_C = Color.FromArgb(255, 145, 155);
                SIDE_LINE = Color.FromArgb(35, 35, 38);
                ICON_C = Color.FromArgb(210, 210, 215);
                CARD_T = Color.FromArgb(242, 35, 35, 38);
                CARD_B = Color.FromArgb(242, 22, 22, 24);
                CARD_EDGE = Color.FromArgb(80, 255, 255, 255);
                CARD_SHINE = Color.FromArgb(30, 255, 255, 255);
            }
            NavButton.SetPalette(Light);
            GButton.SetPalette(Light);
        }

        // выбор темы хранится в реестре рядом с остальными настройками
        static bool LoadTheme()
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey("Software\\FRAMEX"))
                {
                    object v = (k != null) ? k.GetValue("uiwhite") : null;
                    if (v is int) return ((int)v) != 0;
                }
            }
            catch (Exception) { }
            return false;
        }

        static void SaveTheme()
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey("Software\\FRAMEX"))
                    if (k != null)
                        k.SetValue("uiwhite", Light ? 1 : 0, Microsoft.Win32.RegistryValueKind.DWord);
            }
            catch (Exception) { }
        }

        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        public MainWindow(OverlayForm a)
        {
            app = a;
            Light = LoadTheme();
            ApplyPalette();                     // палитра до построения контролов
            Text = "FRAMEX";
            try { Icon = OverlayForm.AppIcon(); } catch (Exception) { }
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(900, 640);
            MinimumSize = new Size(820, 580);
            BackColor = BG;
            Font = new Font("Segoe UI", 9.5f);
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
                if (diagText != null && sel == 5)
                    diagText.Text = string.Join("\n", OverlayForm.DiagLines());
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
                if (DwmSetWindowAttribute(Handle, 20, ref one, 4) != 0)
                    DwmSetWindowAttribute(Handle, 19, ref one, 4);
                int round = 2;   
                DwmSetWindowAttribute(Handle, 33, ref round, 4);
                int backdrop = 2; 
                DwmSetWindowAttribute(Handle, 38, ref backdrop, 4);
            }
            catch (Exception) { }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                return;
            }
            base.OnFormClosing(e);
        }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            RefreshUi();
        }

        // ---------------- переключение темы ----------------
        void ToggleTheme()
        {
            Light = !Light;
            ApplyPalette();
            SaveTheme();

            // окно пересобирается целиком — так все контролы гарантированно
            // получают новую палитру (те же цвета, другая тема)
            int keep = (sel < 0) ? 0 : sel;
            foreach (Control c in Controls) c.Dispose();
            Controls.Clear();
            BackColor = BG;
            BuildNav();
            BuildPages();
            SelectPage(keep);
            RefreshUi();
        }

        // ---------------- ЛЕВОЕ МЕНЮ ----------------
        void BuildNav()
        {
            var side = new Panel();
            side.BackColor = SIDE;
            side.Location = new Point(0, 0);
            side.Size = new Size(212, ClientSize.Height);
            side.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left;

            var head = new Panel();
            head.BackColor = SIDE;
            head.Location = new Point(0, 0);
            head.Size = new Size(212, 68);
            
            var logoPic = new PictureBox();
            logoPic.SizeMode = PictureBoxSizeMode.Zoom;
            logoPic.Size = new Size(40, 40);
            logoPic.Location = new Point(20, 14);
            logoPic.BackColor = Color.Transparent;
            // логотип: рядом с exe (logo\new.png), иначе logo.png, иначе — ничего
            try
            {
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                foreach (string cand in new string[] {
                    System.IO.Path.Combine(baseDir, "logo", "new.png"),
                    System.IO.Path.Combine(baseDir, "logo.png"),
                    "logo.png" })
                {
                    if (System.IO.File.Exists(cand)) { logoPic.Image = Image.FromFile(cand); break; }
                }
            }
            catch (Exception) { }
            
            head.Controls.Add(logoPic);
            side.Controls.Add(head);

            var flow = new FlowLayoutPanel();
            flow.Location = new Point(0, 68);
            flow.Size = new Size(212, ClientSize.Height - 68);
            flow.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            flow.FlowDirection = FlowDirection.TopDown;
            flow.WrapContents = false;
            flow.AutoScroll = false;
            flow.BackColor = SIDE;
            flow.Padding = new Padding(10, 10, 10, 10);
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
            sep.Size = new Size(192, 18);
            flow.Controls.Add(sep);

            // переключатель темы
            var th = MakeNav(Light ? "Тёмная тема" : "Светлая тема", 4);
            th.Click += delegate { ToggleTheme(); };
            flow.Controls.Add(th);

            var ex = MakeNav("Выход", 10);
            ex.ForeColor = EXIT_C;
            ex.Click += delegate { Application.Exit(); };
            flow.Controls.Add(ex);
            nav[names.Length] = ex;

            Controls.Add(side);

            side.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var pen = new Pen(SIDE_LINE))
                    e.Graphics.DrawLine(pen, side.Width - 1, 0, side.Width - 1, side.Height);
            };
        }

        Button MakeNav(string text, int kind)
        {
            var b = new NavButton();
            b.Text = text;
            b.Font = new Font("Segoe UI", 10f);
            b.ForeColor = NAV_TEXT;
            b.Size = new Size(192, 40);
            b.Margin = new Padding(0, 3, 0, 3);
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
                if (k == nav.Length - 1) nav[k].ForeColor = EXIT_C;
                else nav[k].ForeColor = on ? TXT : NAV_OFF;
            }
            for (int k = 0; k < page.Length; k++) page[k].Visible = (k == i);
        }

        // ---------------- СТРАНИЦЫ ----------------
        void BuildPages()
        {
            content = new Panel();
            content.BackColor = BG;
            content.Location = new Point(212, 0);
            content.Size = new Size(ClientSize.Width - 212, ClientSize.Height);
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
            for (int i = 0; i < 8; i++)
            {
                page[i].Dock = DockStyle.Fill;
                page[i].Visible = false;
            }

            stat = new Label();
            stat.ForeColor = DIM;
            stat.BackColor = Color.Transparent;
            stat.Font = new Font("Consolas", 9.5f, FontStyle.Bold);
            stat.TextAlign = ContentAlignment.TopRight;
            stat.AutoSize = false;
            stat.Size = new Size(500, 22);
            stat.Location = new Point(content.ClientSize.Width - 516, content.ClientSize.Height - 44);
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
            h.Font = new Font("Segoe UI Semibold", 18f, FontStyle.Bold);
            h.ForeColor = TXT;
            h.BackColor = BG;
            h.AutoSize = true;
            h.Location = new Point(30, 24);
            p.Controls.Add(h);
            content.Controls.Add(p);
            return p;
        }

        // Создание кастомной кнопки выбора (скругленная)
        GButton MakeOption(Panel p, string text, int x, int y, int w, int h, EventHandler onClick)
        {
            var b = new GButton();
            b.Text = text;
            b.Size = new Size(w, h);
            b.Location = new Point(x, y);
            b.Font = new Font("Segoe UI Semibold", 10f);
            b.Radius = 10;
            b.Cursor = Cursors.Hand;
            if (onClick != null) b.Click += onClick;
            p.Controls.Add(b);
            return b;
        }

        Label Note(Panel p, string text, int y)
        {
            var l = new Label();
            l.Text = text;
            l.ForeColor = DIM;
            l.BackColor = PAGE;
            l.AutoSize = true;
            l.Location = new Point(28, y);
            p.Controls.Add(l);
            return l;
        }

        Label Sec(Panel p, string text, int y)
        {
            var l = new Label();
            l.Text = text;
            l.ForeColor = DIM;
            l.BackColor = PAGE;
            l.Font = new Font("Segoe UI Semibold", 10f, FontStyle.Bold);
            l.AutoSize = true;
            l.Location = new Point(28, y);
            p.Controls.Add(l);
            return l;
        }

        static void AddCard(Panel p, int x, int y, int w, int h)
        {
            p.Paint += delegate(object s, PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Rectangle r = new Rectangle(x, y, w - 1, h - 1);
                using (var path = Rounding.Rect(r, 16))
                {
                    using (var br = new LinearGradientBrush(r, CARD_T, CARD_B, 90f))
                        g.FillPath(br, path);
                    using (var pen = new Pen(CARD_EDGE, 1f))
                        g.DrawPath(pen, path);
                    using (var shine = new Pen(CARD_SHINE, 1f))
                        g.DrawLine(shine, x + 17, y + 1, x + w - 18, y + 1);
                }
            };
        }

        Panel BuildPos()
        {
            var p = NewPage("Позиция на экране");
            for (int i = 0; i < 8; i++)
            {
                int idx = i;
                int col = i / 4, row = i % 4;
                posB[i] = MakeOption(p, OverlayForm.PosTitles()[i], 32 + col * 250, 82 + row * 38, 210, 32,
                    delegate { if (sync) return; app.ApplyCorner(idx); app.SaveSettings(); RefreshUi(); });
            }
            Note(p, "Где панель находится поверх других окон", 82 + 4 * 38 + 10);
            AddCard(p, 18, 62, 650, 204);
            return p;
        }

        Panel BuildPanel()
        {
            var p = NewPage("Вид панели");

            Sec(p, "Раскладка", 76);
            string[] lays = { "В столбик", "В строку" };
            for (int i = 0; i < 2; i++)
            {
                int idx = i;
                layB[i] = MakeOption(p, lays[i], 32, 108 + i * 36, 210, 32,
                    delegate { if (sync) return; app.SetLayout(idx); RefreshUi(); });
            }

            Sec(p, "Размер", 178);
            string[] sn = { "Мелкая", "Обычная", "Крупная", "Очень крупная" };
            for (int i = 0; i < 4; i++)
            {
                int idx = i;
                sizB[i] = MakeOption(p, sn[i], 32 + i * 145, 214, 135, 32,
                    delegate { if (sync) return; app.SetScaleIdx(idx); RefreshUi(); });
            }

            Sec(p, "Строки", 254);
            string[] ln = { "FPS", "GPU", "CPU", "RAM" };
            for (int i = 0; i < 4; i++)
            {
                int idx = i;
                linB[i] = MakeOption(p, ln[i], 32 + i * 100, 294, 85, 32,
                    delegate { if (sync) return; app.SetLine(idx, !app.CfgLine(idx)); RefreshUi(); });
            }

            Note(p, "Нельзя выключить все строки сразу", 334);
            AddCard(p, 18, 62, 650, 300);
            return p;
        }

        Panel BuildFont()
        {
            var p = NewPage("Шрифт");
            var avail = new List<string>();
            foreach (string f in OverlayForm.FontNames())
                if (OverlayForm.FontExists(f)) avail.Add(f);
            fonB.Clear();
            for (int i = 0; i < avail.Count; i++)
            {
                string fname = avail[i];
                int col = i % 2, row = i / 2;
                var b = MakeOption(p, fname, 28 + col * 260, 76 + row * 36, 230, 32,
                    delegate { if (sync) return; app.SetFontName(fname); RefreshUi(); });
                b.Font = new Font(fname, 10f, FontStyle.Bold);
                b.Tag = fname;
                fonB.Add(b);
            }
            Note(p, "Доступные моноширинные шрифты системы", 76 + ((avail.Count + 1) / 2) * 36 + 8);
            AddCard(p, 18, 62, 650, ((avail.Count + 1) / 2) * 38 + 82);
            return p;
        }

        Panel BuildStyle()
        {
            var p = NewPage("Стиль панели");
            string[] st = { "По умолчанию", "Без фона", "Стекло", "Неон", "Классика" };
            for (int i = 0; i < 5; i++)
            {
                int idx = i;
                styB[i] = MakeOption(p, st[i], 28, 76 + i * 40, 230, 32,
                    delegate { if (sync) return; app.SetStyle(idx); RefreshUi(); });
            }
            Note(p, "Визуальное оформление фона и рамки", 76 + 5 * 40 + 8);
            AddCard(p, 18, 62, 650, 260);
            return p;
        }

        Panel BuildColor()
        {
            var p = NewPage("Цвет каждой строки");
            string[] ln = { "FPS", "GPU", "CPU", "RAM" };
            for (int i = 0; i < 4; i++)
            {
                int idx = i;
                int col = i % 2, row = i / 2;
                colB[i] = MakeOption(p, ln[idx], 28 + col * 175, 76 + row * 52, 150, 38,
                    delegate { app.PickColor(idx); RefreshUi(); });
            }

            var reset = MakeOption(p, "Сбросить (по стилю)", 28, 76 + 2 * 52 + 14, 180, 34,
                delegate { app.ResetColors(); RefreshUi(); });
            reset.ForeColor = DIM;

            AddCard(p, 18, 62, 650, 194);
            return p;
        }

        Panel BuildDiag()
        {
            var p = NewPage("Диагностика");

            rtssBtn = MakeOption(p, "Режим RTSS (RivaTuner)", 28, 68, 230, 32,
                delegate { if (sync) return; app.SetFpsRtss(!app.CfgFpsRtss()); RefreshUi(); });
            
            Note(p, "PresentMon — по умолчанию.", 108);
            
            diagText = new Label();
            diagText.ForeColor = TXT;
            diagText.BackColor = PAGE;
            diagText.Font = new Font("Consolas", 10.5f, FontStyle.Bold);
            diagText.AutoSize = false;
            diagText.Location = new Point(28, 136);
            diagText.Size = new Size(520, 130);
            p.Controls.Add(diagText);

            int by = 136 + 130 + 16;

            var bLog = MakeOption(p, "Открыть лог", 28, by, 150, 36,
                delegate { OverlayForm.OpenLog(); });

            GButton bCopy = null;
            bCopy = MakeOption(p, "Копировать отчёт", 196, by, 180, 36,
                delegate {
                    try {
                        Clipboard.SetText("FRAMEX — диагностика\r\n" + string.Join("\r\n", OverlayForm.DiagLines()));
                        bCopy.Text = "Скопировано";
                    } catch (Exception) { }
                });

            AddCard(p, 18, 58, 650, 288);
            return p;
        }

        Panel BuildSystem()
        {
            var p = NewPage("О системе");
            sysBox = new TextBox();
            sysBox.Multiline = true;
            sysBox.ReadOnly = true;
            sysBox.BorderStyle = BorderStyle.None;
            sysBox.BackColor = PAGE;
            sysBox.ForeColor = TXT;
            sysBox.Font = new Font("Consolas", 11f);
            sysBox.Location = new Point(28, 76);
            sysBox.Size = new Size(540, 126);
            sysBox.Text = SysInfo.Text();
            p.Controls.Add(sysBox);
            AddCard(p, 18, 64, 650, 172);
            return p;
        }

        Panel BuildAbout()
        {
            var p = NewPage("О программе");
            var t = new Label();
            t.Text = "FRAMEX — оверлей-мониторинг поверх всех окон.\r\nFPS, GPU, CPU, RAM и температуры всегда на виду.";
            t.ForeColor = TXT; t.BackColor = PAGE; t.AutoSize = true; t.Location = new Point(28, 76);
            p.Controls.Add(t);

            var v = new Label();
            v.Text = "Версия 1.1"; v.ForeColor = DIM; v.BackColor = PAGE; v.AutoSize = true; v.Location = new Point(28, 130);
            p.Controls.Add(v);

            var link = new LinkLabel();
            link.Text = "github.com/c9rse/FRAMEX";
            link.BackColor = PAGE; link.ForeColor = SILVER; link.LinkColor = SILVER;
            link.VisitedLinkColor = SILVER; link.ActiveLinkColor = TXT;
            link.AutoSize = true; link.Location = new Point(28, 164);
            link.LinkArea = new LinkArea(0, link.Text.Length);
            link.LinkClicked += delegate { try { Process.Start("https://github.com/c9rse/FRAMEX"); } catch { } };
            p.Controls.Add(link);

            AddCard(p, 18, 62, 650, 160);
            return p;
        }

        public void RefreshUi()
        {
            if (app == null || page == null) return;
            sync = true;
            try
            {
                // Обновление активных состояний для кастомных кнопок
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

                // Перерисовываем все кнопки, чтобы обновился их вид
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
                Color c = ICON_C;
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
    //  Кнопка меню (без артефактов)
    // ------------------------------------------------------------------
    class NavButton : Button
    {
        public bool Active;
        bool over, down;
        // цвета темы (задаются MainWindow.ApplyPalette)
        public static Color BASE, HOVER, DOWN, A1, A2, BORDER, ACC1, ACC2;

        public static void SetPalette(bool light)
        {
            if (light)
            {
                BASE = Color.FromArgb(233, 235, 239);
                HOVER = Color.FromArgb(221, 224, 230);
                DOWN = Color.FromArgb(213, 217, 224);
                A1 = Color.FromArgb(255, 255, 255);
                A2 = Color.FromArgb(237, 240, 245);
                BORDER = Color.FromArgb(150, 155, 165);
                ACC1 = Color.FromArgb(120, 150, 190);
                ACC2 = Color.FromArgb(70, 105, 145);
            }
            else
            {
                BASE = Color.FromArgb(12, 12, 14);
                HOVER = Color.FromArgb(30, 30, 33);
                DOWN = Color.FromArgb(22, 22, 24);
                A1 = Color.FromArgb(65, 65, 70);
                A2 = Color.FromArgb(45, 45, 50);
                BORDER = Color.FromArgb(100, 100, 105);
                ACC1 = Color.FromArgb(255, 255, 255);
                ACC2 = Color.FromArgb(150, 255, 255, 255);
            }
        }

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
            
            using (var back = new SolidBrush(BASE))
                g.FillRectangle(back, 0, 0, Width, Height);
                
            using (var path = Rounding.Rect(r, 10))
            {
                if (Active)
                {
                    using (var br = new LinearGradientBrush(r, A1, A2, 20f)) g.FillPath(br, path);
                    using (var pen = new Pen(BORDER)) g.DrawPath(pen, path);
                    using (var accent = new LinearGradientBrush(new Rectangle(1, 7, 3, Height - 14), ACC1, ACC2, 90f))
                        g.FillRectangle(accent, 1, 8, 3, Height - 16);
                }
                else
                {
                    Color fill = down ? DOWN : (over ? HOVER : BASE);
                    using (var br = new SolidBrush(fill)) g.FillPath(br, path);
                }
            }
            if (Image != null) g.DrawImage(Image, 10, (Height - 16) / 2, 16, 16);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(34, 0, Width - 40, Height), ForeColor, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix);
        }
    }

    // ------------------------------------------------------------------
    //  Универсальная скругленная кнопка (без артефактов)
    // ------------------------------------------------------------------
    class GButton : Button
    {
        public int Radius = 10;
        private bool _active;
        public bool Active
        {
            get { return _active; }
            set { if (_active != value) { _active = value; Invalidate(); } }
        }

        bool over, down;
        
        // цвета темы (задаются MainWindow.ApplyPalette)
        public static Color FILL, EDGE, LABEL, ACT_FILL, ACT_EDGE;

        public static void SetPalette(bool light)
        {
            if (light)
            {
                FILL = Color.FromArgb(252, 252, 254);
                EDGE = Color.FromArgb(198, 202, 210);
                LABEL = Color.FromArgb(38, 42, 50);
                ACT_FILL = Color.FromArgb(226, 232, 244);
                ACT_EDGE = Color.FromArgb(140, 155, 185);
            }
            else
            {
                FILL = Color.FromArgb(35, 35, 38);
                EDGE = Color.FromArgb(80, 80, 85);
                LABEL = Color.FromArgb(240, 240, 245);
                ACT_FILL = Color.FromArgb(80, 80, 85);
                ACT_EDGE = Color.FromArgb(160, 160, 165);
            }
        }

        public GButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            FlatStyle = FlatStyle.Flat;
            BackColor = Color.Transparent;   // углы прозрачны — карточка видна сквозь них (без «квадратов»)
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

            // Фон НЕ заливаем: углы прозрачны, сквозь них видна карточка/фон страницы
            // (иначе по краям остаются «квадраты» родительского цвета)
            Color custom = BackColor;
            Color baseFill = Active ? ACT_FILL : (custom.A == 0 ? FILL : custom);
            Color baseEdge = Active ? ACT_EDGE : EDGE;

            Color fill = Shift(baseFill, down ? -7 : (over ? 10 : 0));
            
            using (var path = Rounding.Rect(r, Radius))
            {
                // Заливка
                using (var br = new LinearGradientBrush(r, Shift(fill, 5), Shift(fill, -3), 90f))
                    g.FillPath(br, path);
                
                // Рамка
                using (var pen = new Pen(Shift(baseEdge, over ? 10 : 0)))
                    g.DrawPath(pen, path);
            }
            
            // Текст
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