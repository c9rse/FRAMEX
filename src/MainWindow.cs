using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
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
        AlphaSlider[] alphaTr = new AlphaSlider[4];
        Label[] alphaVal = new Label[4];
        GButton brandBtn;
        GButton graphBtn;
        GButton[] langB = new GButton[4];

        TextBox diagText;
        GButton rtssBtn;
        GButton autoBtn;
        GButton injectBtn;
        TextBox sysBox;
        Timer uiTimer;

        bool sync;
        int sel = -1;
        const int SIDEBAR_WIDTH = 232;

        // Графитовая основа интерфейса. Светлая тема оставлена как дополнительная опция.
        static bool Light;
        static Color BG, SIDE, SIDE_H, PAGE, BTN, BTN_H, BTN_P, TXT, DIM, SILVER;
        static Color NAV_TEXT, NAV_OFF, EXIT_C, SIDE_LINE, ICON_C;
        static Color CARD_T, CARD_B, CARD_EDGE, CARD_SHINE, INPUT_BG;

        static readonly Font UI_FONT = new Font("Segoe UI Semibold", 10.5f, FontStyle.Regular);
        static readonly Font UI_FONT_SMALL = new Font("Segoe UI", 9.5f, FontStyle.Regular);
        static readonly Font HEADER_FONT = new Font("Segoe UI Semibold", 20f, FontStyle.Bold);
        static readonly Font SECTION_FONT = new Font("Segoe UI Semibold", 10.5f, FontStyle.Bold);

        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        // системные скроллбары WinForms светлые даже в тёмной теме — красим их в графит
        [System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern int SetWindowTheme(IntPtr hWnd, string pszSubAppName, string pszSubIdList);

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern int GetClassName(IntPtr hWnd, System.Text.StringBuilder lpClassName, int nMaxCount);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool EnumChildWindows(IntPtr hWnd, EnumProc lpEnumFunc, IntPtr lParam);

        delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);

        static readonly EnumProc scrollEnum = DarkScrollBar;

        const int GWL_STYLE = -16;
        const int WS_HSCROLL = 0x00100000;
        const int WS_VSCROLL = 0x00200000;
        const uint RDW_INVALIDATE = 0x0002;
        const uint RDW_ALLCHILDREN = 0x0080;
        const uint RDW_UPDATENOW = 0x0100;

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool RedrawWindow(IntPtr hWnd, IntPtr lprcUpdate, IntPtr hrgnUpdate, uint flags);

        // уже перекрашенные окна (чтобы не дёргать тему каждые 700 мс)
        static readonly System.Collections.Generic.HashSet<long> themed =
            new System.Collections.Generic.HashSet<long>();

        static bool DarkScrollBar(IntPtr hWnd, IntPtr lParam)
        {
            // скроллбар WinForms-панели — это не отдельное окно, а WS_VSCROLL
            // на самой панели (её рисует система в non-client области)
            int style = GetWindowLong(hWnd, GWL_STYLE);
            bool isScrollBarWindow = false;
            var cls = new System.Text.StringBuilder(64);
            GetClassName(hWnd, cls, 64);
            if (cls.ToString().IndexOf("ScrollBar") >= 0) isScrollBarWindow = true;

            if ((isScrollBarWindow || (style & (WS_VSCROLL | WS_HSCROLL)) != 0) &&
                !themed.Contains(hWnd.ToInt64()))
            {
                themed.Add(hWnd.ToInt64());
                try
                {
                    SetWindowTheme(hWnd, "DarkMode_Explorer", null);
                    RedrawWindow(hWnd, IntPtr.Zero, IntPtr.Zero,
                        RDW_INVALIDATE | RDW_ALLCHILDREN | RDW_UPDATENOW);
                }
                catch (Exception) { }
            }
            return true;
        }

        void DarkenScrollbars()
        {
            if (Light || !IsHandleCreated) return;
            try { EnumChildWindows(Handle, scrollEnum, IntPtr.Zero); }
            catch (Exception) { }
        }

        static void ApplyPalette()
        {
            if (Light)
            {
                BG = Color.FromArgb(244, 245, 247);
                SIDE = Color.FromArgb(233, 235, 239);
                SIDE_H = Color.FromArgb(220, 224, 231);
                PAGE = Color.FromArgb(249, 250, 252);
                BTN = Color.FromArgb(255, 255, 255);
                BTN_H = Color.FromArgb(240, 242, 246);
                BTN_P = Color.FromArgb(229, 232, 238);
                TXT = Color.FromArgb(32, 34, 40);
                DIM = Color.FromArgb(108, 112, 122);
                SILVER = Color.FromArgb(72, 101, 139);
                NAV_TEXT = Color.FromArgb(55, 60, 70);
                NAV_OFF = Color.FromArgb(116, 121, 132);
                EXIT_C = Color.FromArgb(190, 60, 70);
                SIDE_LINE = Color.FromArgb(206, 209, 215);
                ICON_C = Color.FromArgb(72, 77, 88);
                CARD_T = Color.FromArgb(252, 255, 255, 255);
                CARD_B = Color.FromArgb(250, 241, 243, 247);
                CARD_EDGE = Color.FromArgb(48, 20, 24, 34);
                CARD_SHINE = Color.FromArgb(75, 255, 255, 255);
                INPUT_BG = Color.FromArgb(239, 241, 245);
            }
            else
            {
                BG = Color.FromArgb(18, 18, 20);
                SIDE = Color.FromArgb(12, 12, 14);
                SIDE_H = Color.FromArgb(29, 29, 33);
                PAGE = Color.FromArgb(26, 26, 29);
                BTN = Color.FromArgb(39, 39, 43);
                BTN_H = Color.FromArgb(53, 53, 59);
                BTN_P = Color.FromArgb(30, 30, 34);
                TXT = Color.FromArgb(244, 244, 248);
                DIM = Color.FromArgb(151, 151, 162);
                SILVER = Color.FromArgb(190, 199, 213);
                NAV_TEXT = Color.FromArgb(220, 223, 231);
                NAV_OFF = Color.FromArgb(151, 154, 165);
                EXIT_C = Color.FromArgb(244, 132, 145);
                SIDE_LINE = Color.FromArgb(39, 39, 44);
                ICON_C = Color.FromArgb(198, 202, 212);
                CARD_T = Color.FromArgb(247, 37, 37, 41);
                CARD_B = Color.FromArgb(247, 24, 24, 28);
                CARD_EDGE = Color.FromArgb(62, 255, 255, 255);
                CARD_SHINE = Color.FromArgb(28, 255, 255, 255);
                INPUT_BG = Color.FromArgb(21, 21, 24);
            }

            MainWindowPalette.CardTop = CARD_T;
            MainWindowPalette.CardBottom = CARD_B;
            MainWindowPalette.CardBorder = CARD_EDGE;
            MainWindowPalette.SliderTrack = SILVER;
            MainWindowPalette.CardHighlight = CARD_SHINE;
            NavButton.SetPalette(Light);
            GButton.SetPalette(Light);
        }

        static bool LoadTheme()
        {
            try
            {
                using (Microsoft.Win32.RegistryKey key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey("Software\\FRAMEX"))
                {
                    object value = key != null ? key.GetValue("uiwhite") : null;
                    if (value is int) return ((int)value) != 0;
                }
            }
            catch (Exception) { }
            return false;
        }

        static void SaveTheme()
        {
            try
            {
                using (Microsoft.Win32.RegistryKey key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey("Software\\FRAMEX"))
                {
                    if (key != null)
                        key.SetValue("uiwhite", Light ? 1 : 0, Microsoft.Win32.RegistryValueKind.DWord);
                }
            }
            catch (Exception) { }
        }

        public MainWindow(OverlayForm a)
        {
            app = a;
            Light = LoadTheme();
            ApplyPalette();

            Text = "FRAMEX — настройки";
            try { Icon = OverlayForm.AppIcon(); } catch (Exception) { }
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(1180, 880);
            MinimumSize = new Size(1000, 680);
            BackColor = BG;
            Font = UI_FONT_SMALL;
            MinimizeBox = true;
            MaximizeBox = true;
            AutoScaleMode = AutoScaleMode.Dpi;
            DoubleBuffered = true;
            KeyPreview = true;

            BuildNav();
            BuildPages();
            SelectPage(0);
            RefreshUi();

            uiTimer = new Timer();
            uiTimer.Interval = 700;
            uiTimer.Tick += delegate
            {
                if (IsDisposed || !Visible || app == null) return;
                DarkenScrollbars();   // скроллбары могли появиться позже — перекрашиваем
                if (diagText != null && sel == 3)
                    diagText.Text = string.Join(Environment.NewLine, OverlayForm.DiagLines());
                if (sysBox != null && sel == 4)
                {
                    string text = SysInfo.Text();
                    if (sysBox.Text != text) sysBox.Text = text;
                }
            };
            uiTimer.Start();

            VisibleChanged += delegate
            {
                if (uiTimer != null) uiTimer.Enabled = Visible;
                if (Visible) RefreshUi();
            };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && uiTimer != null)
            {
                uiTimer.Stop();
                uiTimer.Dispose();
                uiTimer = null;
            }
            base.Dispose(disposing);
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

        // ---------------- ТЕМА И ЯЗЫК ----------------
        void RebuildInterface(int keepPage)
        {
            SuspendLayout();
            for (int i = Controls.Count - 1; i >= 0; i--)
                Controls[i].Dispose();
            Controls.Clear();

            BackColor = BG;
            BuildNav();
            BuildPages();
            SelectPage(keepPage);
            RefreshUi();
            ResumeLayout(true);
        }

        void ToggleTheme()
        {
            Light = !Light;
            ApplyPalette();
            SaveTheme();
            RebuildInterface(sel < 0 ? 0 : sel);
        }

        void SetLang(string code)
        {
            if (code == Loc.Lang) return;
            Loc.Set(code);
            try { SysInfo.Reset(); } catch (Exception) { }
            try { app.RebuildTray(); } catch (Exception) { }
            RebuildInterface(sel < 0 ? 0 : sel);
        }

        // ---------------- ЛЕВОЕ МЕНЮ ----------------
        void BuildNav()
        {
            Panel side = new Panel();
            side.BackColor = SIDE;
            side.Location = new Point(0, 0);
            side.Size = new Size(SIDEBAR_WIDTH, ClientSize.Height);
            side.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left;

            Panel head = new Panel();
            head.BackColor = SIDE;
            head.Location = new Point(0, 0);
            head.Size = new Size(SIDEBAR_WIDTH, 112);

            PictureBox logoPic = new PictureBox();
            logoPic.SizeMode = PictureBoxSizeMode.Zoom;
            logoPic.Size = new Size(46, 46);
            logoPic.Location = new Point(20, 25);
            logoPic.BackColor = Color.Transparent;
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string[] logoCandidates = new string[]
            {
                Path.Combine(baseDir, "logo", "new.png"),
                Path.Combine(baseDir, "logo.png"),
                Path.Combine(baseDir, "logo", "logo.png")
            };
            for (int i = 0; i < logoCandidates.Length; i++)
            {
                try
                {
                    if (File.Exists(logoCandidates[i]))
                    {
                        using (Image source = Image.FromFile(logoCandidates[i]))
                            logoPic.Image = new Bitmap(source);
                        break;
                    }
                }
                catch (Exception) { }
            }

            Label brand = new Label();
            brand.Text = "FRAMEX";
            brand.Font = new Font("Segoe UI Semibold", 16f, FontStyle.Bold);
            brand.ForeColor = TXT;
            brand.BackColor = Color.Transparent;
            brand.AutoSize = true;
            brand.Location = new Point(78, 28);

            Label brandSub = new Label();
            brandSub.Text = "PERFORMANCE OVERLAY";
            brandSub.Font = new Font("Segoe UI", 7.5f, FontStyle.Bold);
            brandSub.ForeColor = DIM;
            brandSub.BackColor = Color.Transparent;
            brandSub.AutoSize = true;
            brandSub.Location = new Point(80, 57);

            head.Controls.Add(logoPic);
            head.Controls.Add(brand);
            head.Controls.Add(brandSub);
            side.Controls.Add(head);

            Label menuCaption = new Label();
            menuCaption.Text = Loc.T("НАСТРОЙКИ");
            menuCaption.Font = new Font("Segoe UI", 8f, FontStyle.Bold);
            menuCaption.ForeColor = DIM;
            menuCaption.BackColor = SIDE;
            menuCaption.AutoSize = true;
            menuCaption.Location = new Point(22, 126);
            side.Controls.Add(menuCaption);

            FlowLayoutPanel flow = new FlowLayoutPanel();
            flow.Location = new Point(0, 150);
            flow.Size = new Size(SIDEBAR_WIDTH, ClientSize.Height - 150);
            flow.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            flow.FlowDirection = FlowDirection.TopDown;
            flow.WrapContents = false;
            flow.AutoScroll = true;
            flow.BackColor = SIDE;
            flow.Padding = new Padding(12, 8, 12, 14);
            side.Controls.Add(flow);

            string[] names = { "Расположение", "Стилизация", "Цвет и прозрачность", "Диагностика", "О программе" };
            int[] icons = { 0, 3, 6, 7, 9 };
            nav = new Button[names.Length + 1];

            for (int i = 0; i < names.Length; i++)
            {
                int index = i;
                NavButton button = (NavButton)MakeNav(names[i], icons[i]);
                button.Click += delegate { SelectPage(index); };
                flow.Controls.Add(button);
                nav[i] = button;
            }

            Label separator = new Label();
            separator.BackColor = SIDE_LINE;
            separator.Size = new Size(190, 1);
            separator.Margin = new Padding(4, 16, 4, 12);
            flow.Controls.Add(separator);

            NavButton themeButton = (NavButton)MakeNav(Light ? "Тёмная тема" : "Светлая тема", 4);
            themeButton.Click += delegate { ToggleTheme(); };
            flow.Controls.Add(themeButton);

            NavButton exitButton = (NavButton)MakeNav("Выход", 10);
            exitButton.ForeColor = EXIT_C;
            exitButton.Click += delegate { Application.Exit(); };
            flow.Controls.Add(exitButton);
            nav[names.Length] = exitButton;

            flow.Resize += delegate
            {
                int width = Math.Max(150, flow.ClientSize.Width - flow.Padding.Horizontal - 4);
                foreach (Control control in flow.Controls)
                    if (control is Button) control.Width = width;
            };

            Controls.Add(side);
            side.Paint += delegate(object sender, PaintEventArgs e)
            {
                using (Pen pen = new Pen(SIDE_LINE))
                    e.Graphics.DrawLine(pen, side.Width - 1, 0, side.Width - 1, side.Height);
            };
        }

        Button MakeNav(string text, int kind)
        {
            NavButton button = new NavButton();
            button.Text = Loc.T(text);
            button.Font = UI_FONT;
            button.ForeColor = NAV_OFF;
            button.Size = new Size(204, 46);
            button.Margin = new Padding(0, 4, 0, 4);
            button.Cursor = Cursors.Hand;
            button.Image = NavIcon(kind);
            return button;
        }

        void SelectPage(int index)
        {
            if (page == null || nav == null || index < 0 || index >= page.Length) return;
            sel = index;

            for (int i = 0; i < nav.Length; i++)
            {
                bool active = (i == index);
                NavButton button = nav[i] as NavButton;
                if (button != null)
                {
                    button.Active = active;
                    button.Invalidate();
                }
                nav[i].ForeColor = (i == nav.Length - 1) ? EXIT_C : (active ? TXT : NAV_OFF);
            }

            for (int i = 0; i < page.Length; i++)
                page[i].Visible = (i == index);
        }

        // ---------------- ОСНОВА СТРАНИЦ ----------------
        void BuildPages()
        {
            content = new Panel();
            content.BackColor = BG;
            content.Location = new Point(SIDEBAR_WIDTH, 0);
            content.Size = new Size(ClientSize.Width - SIDEBAR_WIDTH, ClientSize.Height);
            content.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            Controls.Add(content);

            page = new Panel[5];
            page[0] = BuildPos();
            page[1] = BuildStyling();
            page[2] = BuildColors();
            page[3] = BuildDiag();
            page[4] = BuildAbout();

            for (int i = 0; i < page.Length; i++)
            {
                page[i].Dock = DockStyle.Fill;
                page[i].Visible = false;
            }

        }

        Panel NewPage(string title, string subtitle)
        {
            Panel p = new Panel();
            p.BackColor = BG;

            Label heading = new Label();
            heading.Text = Loc.T(title);
            heading.Font = HEADER_FONT;
            heading.ForeColor = TXT;
            heading.BackColor = BG;
            heading.AutoSize = true;
            heading.Location = new Point(30, 22);
            p.Controls.Add(heading);

            Label sub = new Label();
            sub.Text = Loc.T(subtitle);
            sub.Font = UI_FONT_SMALL;
            sub.ForeColor = DIM;
            sub.BackColor = BG;
            sub.AutoSize = true;
            sub.Location = new Point(33, 58);
            p.Controls.Add(sub);

            content.Controls.Add(p);
            return p;
        }

        Panel NewScrollArea(Panel pagePanel, int top)
        {
            ScrollPanel scroll = new ScrollPanel();
            scroll.BackColor = BG;
            scroll.Location = new Point(24, top);
            scroll.Size = new Size(Math.Max(620, ClientSize.Width - SIDEBAR_WIDTH - 48), Math.Max(300, ClientSize.Height - top - 24));
            scroll.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            scroll.AutoScroll = true;
            // страница в момент добавления ещё дефолтного размера (200x100) — anchor запомнил бы
            // неверные дистанции и панель растянулась бы вместе со страницей в 1616x1470
            pagePanel.Size = new Size(Math.Max(620, ClientSize.Width - SIDEBAR_WIDTH), Math.Max(300, ClientSize.Height));
            pagePanel.Controls.Add(scroll);
            return scroll;
        }

        CardPanel NewCard(Panel parent, int x, int y, int width, int height)
        {
            CardPanel card = new CardPanel();
            card.Location = new Point(x, y);
            card.Size = new Size(width, height);
            card.BackColor = PAGE;
            parent.Controls.Add(card);
            return card;
        }

        GButton MakeOption(Panel parent, string text, int x, int y, int width, int height, EventHandler onClick)
        {
            GButton button = new GButton();
            button.Text = Loc.T(text);
            button.Size = new Size(width, height);
            button.Location = new Point(x, y);
            button.Font = UI_FONT;
            button.Radius = 11;
            button.Cursor = Cursors.Hand;
            if (onClick != null) button.Click += onClick;
            parent.Controls.Add(button);
            return button;
        }

        Label Note(Panel parent, string text, int y, int x = 28, int width = 560)
        {
            Label label = new Label();
            label.Text = Loc.T(text);
            label.ForeColor = DIM;
            label.BackColor = Color.Transparent;
            label.Font = UI_FONT_SMALL;
            label.AutoSize = false;
            label.Size = new Size(width, 24);
            label.Location = new Point(x, y);
            parent.Controls.Add(label);
            return label;
        }

        Label Sec(Panel parent, string text, int y, int x = 28)
        {
            Label label = new Label();
            label.Text = Loc.T(text);
            label.ForeColor = TXT;
            label.BackColor = Color.Transparent;
            label.Font = SECTION_FONT;
            label.AutoSize = true;
            label.Location = new Point(x, y);
            parent.Controls.Add(label);
            return label;
        }

        void Div(Panel parent, int y, int width)
        {
            Panel line = new Panel();
            line.BackColor = CARD_EDGE;
            line.Size = new Size(width, 1);
            line.Location = new Point(24, y);
            parent.Controls.Add(line);
        }

        // ---------------- СТРАНИЦА 1: РАСПОЛОЖЕНИЕ ----------------
        Panel BuildPos()
        {
            Panel p = NewPage("Расположение на экране", "Выберите место, в котором оверлей будет отображаться поверх окон");
            Panel scroll = NewScrollArea(p, 88);
            int cardWidth = Math.Max(650, scroll.ClientSize.Width - 16);
            CardPanel card = NewCard(scroll, 4, 4, cardWidth, 392);

            Sec(card, "Положение панели", 24);
            int buttonWidth = (cardWidth - 76) / 2;
            string[] positions = OverlayForm.PosTitles();
            for (int i = 0; i < 8; i++)
            {
                int index = i;
                int col = i / 4;
                int row = i % 4;
                posB[i] = MakeOption(card, positions[i], 26 + col * (buttonWidth + 14), 58 + row * 48, buttonWidth, 38,
                    delegate
                    {
                        if (sync) return;
                        app.ApplyCorner(index);
                        app.SaveSettings();
                        RefreshUi();
                    });
            }

            Div(card, 262, cardWidth - 52);

            Sec(card, "Расположение показателей", 284);
            string[] layouts = { "В столбик", "В строку" };
            int layoutWidth = (cardWidth - 76) / 2;
            for (int i = 0; i < 2; i++)
            {
                int index = i;
                layB[i] = MakeOption(card, layouts[i], 26 + i * (layoutWidth + 14), 318, layoutWidth, 40,
                    delegate
                    {
                        if (sync) return;
                        app.SetLayout(index);
                        RefreshUi();
                    });
            }

            return p;
        }

        // ---------------- СТРАНИЦА 2: СТИЛИЗАЦИЯ ----------------
        Panel BuildStyling()
        {
            Panel p = NewPage("Стилизация", "Настройте внешний вид, состав и читаемость панели FRAMEX");
            Panel scroll = NewScrollArea(p, 88);
            int cardWidth = Math.Max(650, scroll.ClientSize.Width - 16);
            string[] lines = { "FPS", "GPU", "CPU", "RAM" };

            // Основные настройки панели
            CardPanel displayCard = NewCard(scroll, 4, 4, cardWidth, 240);
            Sec(displayCard, "Размер панели", 22);
            string[] sizes = { "Мелкая", "Обычная", "Крупная", "Очень крупная" };
            int sizeGap = 10;
            int sizeWidth = (cardWidth - 76 - sizeGap * 3) / 4;
            for (int i = 0; i < 4; i++)
            {
                int index = i;
                sizB[i] = MakeOption(displayCard, sizes[i], 26 + i * (sizeWidth + sizeGap), 54, sizeWidth, 36,
                    delegate
                    {
                        if (sync) return;
                        app.SetScaleIdx(index);
                        RefreshUi();
                    });
            }

            Sec(displayCard, "Отображаемые показатели", 108);
            int lineWidth = (cardWidth - 76 - sizeGap * 3) / 4;
            for (int i = 0; i < 4; i++)
            {
                int index = i;
                linB[i] = MakeOption(displayCard, lines[i], 26 + i * (lineWidth + sizeGap), 140, lineWidth, 36,
                    delegate
                    {
                        if (sync) return;
                        app.SetLine(index, !app.CfgLine(index));
                        RefreshUi();
                    });
            }

            brandBtn = MakeOption(displayCard, "Надпись FRAMEX", 26, 188, (cardWidth - 88) / 2, 34,
                delegate
                {
                    if (sync) return;
                    app.SetShowBrand(!app.CfgShowBrand());
                    RefreshUi();
                });
            graphBtn = MakeOption(displayCard, "График FPS", 38 + (cardWidth - 88) / 2, 188, (cardWidth - 88) / 2, 34,
                delegate
                {
                    if (sync) return;
                    app.SetShowGraph(!app.CfgShowGraph());
                    RefreshUi();
                });

            // Шрифты и визуальные стили
            List<string> availableFonts = new List<string>();
            foreach (string fontName in OverlayForm.FontNames())
                if (OverlayForm.FontExists(fontName)) availableFonts.Add(fontName);
            fonB.Clear();
            int fontRows = (availableFonts.Count + 2) / 3;
            int fontCardY = 258;
            int fontsBottom = 46 + fontRows * 42;   // нижний край кнопок шрифтов
            int divY = fontsBottom + 18;
            int fontCardHeight = divY + 114;
            CardPanel fontCard = NewCard(scroll, 4, fontCardY, cardWidth, fontCardHeight);
            Sec(fontCard, "Шрифт", 22);

            int fontGap = 12;
            int fontButtonWidth = (cardWidth - 76 - fontGap * 2) / 3;
            for (int i = 0; i < availableFonts.Count; i++)
            {
                string fontName = availableFonts[i];
                int col = i % 3;
                int row = i / 3;
                GButton button = MakeOption(fontCard, fontName, 26 + col * (fontButtonWidth + fontGap), 54 + row * 42,
                    fontButtonWidth, 34,
                    delegate
                    {
                        if (sync) return;
                        app.SetFontName(fontName);
                        RefreshUi();
                    });
                try { button.Font = new Font(fontName, 10f, FontStyle.Regular); }
                catch (Exception) { button.Font = UI_FONT; }
                button.Tag = fontName;
                fonB.Add(button);
            }

            Div(fontCard, divY, cardWidth - 52);
            Sec(fontCard, "Стиль оформления", divY + 22);
            string[] styles = { "По умолчанию", "Без фона", "Минимал", "Стекло", "Классика" };
            int styleGap = 8;
            int styleWidth = (cardWidth - 76 - styleGap * 4) / 5;
            for (int i = 0; i < 5; i++)
            {
                int index = i;
                styB[i] = MakeOption(fontCard, styles[i], 26 + i * (styleWidth + styleGap), divY + 54,
                    styleWidth, 36,
                    delegate
                    {
                        if (sync) return;
                        app.SetStyle(index);
                        RefreshUi();
                    });
            }

            scroll.AutoScrollMinSize = new Size(cardWidth + 12, fontCardY + fontCardHeight + 12);
            return p;
        }

        // ---------------- СТРАНИЦА 3: ЦВЕТ И ПРОЗРАЧНОСТЬ ----------------
        Panel BuildColors()
        {
            Panel p = NewPage("Цвет и прозрачность", "Цвета показателей и прозрачность строк оверлея");
            Panel scroll = NewScrollArea(p, 88);
            int cardWidth = Math.Max(650, scroll.ClientSize.Width - 16);
            string[] lines = { "FPS", "GPU", "CPU", "RAM" };
            int sizeGap = 10;

            int colorCardY = 4;
            CardPanel colorCard = NewCard(scroll, 4, colorCardY, cardWidth, 326);
            Sec(colorCard, "Цвет показателей", 22);
            int colorWidth = (cardWidth - 76 - sizeGap * 3) / 4;
            for (int i = 0; i < 4; i++)
            {
                int index = i;
                colB[i] = MakeOption(colorCard, lines[i], 26 + i * (colorWidth + sizeGap), 54, colorWidth, 36,
                    delegate
                    {
                        app.PickColor(index);
                        RefreshUi();
                    });
            }

            GButton reset = MakeOption(colorCard, "Сбросить цвета", 26, 102, 190, 34,
                delegate
                {
                    app.ResetColors();
                    RefreshUi();
                });
            reset.ForeColor = DIM;
            Div(colorCard, 152, cardWidth - 52);
            Sec(colorCard, "Прозрачность строк", 170);

            for (int i = 0; i < 4; i++)
            {
                int index = i;
                int y = 202 + i * 27;

                Label label = new Label();
                label.Text = Loc.T(lines[i]);
                label.ForeColor = TXT;
                label.BackColor = Color.Transparent;
                label.Font = UI_FONT_SMALL;
                label.AutoSize = false;
                label.TextAlign = ContentAlignment.MiddleLeft;
                label.Size = new Size(42, 24);
                label.Location = new Point(28, y);
                colorCard.Controls.Add(label);

                AlphaSlider track = new AlphaSlider();
                track.Minimum = 0;
                track.Maximum = 255;
                track.Value = Math.Max(0, Math.Min(255, app.CfgLineAlpha(i)));
                track.Size = new Size(Math.Max(180, Math.Min(430, cardWidth - 190)), 26);
                track.Location = new Point(78, y - 2);
                track.BackColor = PAGE;
                alphaTr[i] = track;
                colorCard.Controls.Add(track);

                Label value = new Label();
                value.ForeColor = DIM;
                value.BackColor = Color.Transparent;
                value.Font = new Font("Consolas", 9.5f, FontStyle.Bold);
                value.AutoSize = false;
                value.TextAlign = ContentAlignment.MiddleRight;
                value.Size = new Size(62, 24);
                value.Location = new Point(cardWidth - 92, y);
                value.Text = AlphaText(track.Value);
                alphaVal[i] = value;
                colorCard.Controls.Add(value);

                track.ValueChanged += delegate
                {
                    if (sync) return;
                    app.SetLineAlpha(index, track.Value);
                    value.Text = AlphaText(track.Value);
                };
            }

            scroll.AutoScrollMinSize = new Size(cardWidth + 12, colorCardY + colorCard.Height + 12);
            return p;
        }

        static string AlphaText(int value)
        {
            return (value * 100 / 255) + "%";
        }

        // ---------------- СТРАНИЦА 3: ДИАГНОСТИКА ----------------
        Panel BuildDiag()
        {
            Panel p = NewPage("Диагностика", "Состояние FRAMEX, источники FPS и диагностические инструменты");
            Panel scroll = NewScrollArea(p, 88);
            int cardWidth = Math.Max(650, scroll.ClientSize.Width - 16);
            CardPanel card = NewCard(scroll, 4, 4, cardWidth, 516);

            Sec(card, "Источник данных FPS", 24);
            rtssBtn = MakeOption(card, "Режим RTSS (RivaTuner)", 26, 58, 280, 38,
                delegate
                {
                    if (sync) return;
                    app.SetFpsRtss(!app.CfgFpsRtss());
                    RefreshUi();
                });
            // авто-переключение PresentMon <-> RTSS: сам выбирает живой
            // источник, когда текущий молчит10 секунд. По умолчанию выкл
            autoBtn = MakeOption(card, "Авто", 316, 58, 160, 38,
                delegate
                {
                    if (sync) return;
                    app.SetFpsAuto(!app.CfgFpsAuto());
                    RefreshUi();
                });
            Note(card, "PresentMon используется по умолчанию", 104, 28, cardWidth - 56);
            Div(card, 136, cardWidth - 52);

            Sec(card, "Дополнительный режим", 154);
            injectBtn = MakeOption(card, "Инъекция для эксклюзивного fullscreen", 26, 188, 360, 38,
                delegate
                {
                    if (sync) return;
                    app.SetInject(!app.CfgInject());
                    RefreshUi();
                });

            Label warning = new Label();
            warning.Text = Loc.T("Внимание: DLL вводится в игру для отрисовки поверх эксклюзивного fullscreen. Возможны конфликты с античитом. Используйте только в одиночных или играх без античита. По умолчанию выключено.");
            warning.ForeColor = Light ? Color.FromArgb(165, 104, 36) : Color.FromArgb(224, 168, 92);
            warning.BackColor = Color.Transparent;
            warning.Font = UI_FONT_SMALL;
            warning.AutoSize = false;
            warning.Size = new Size(cardWidth - 58, 48);
            warning.Location = new Point(28, 236);
            card.Controls.Add(warning);
            Div(card, 294, cardWidth - 52);

            Sec(card, "Отчёт диагностики", 312);
            diagText = new TextBox();
            diagText.Multiline = true;
            diagText.ReadOnly = true;
            diagText.BorderStyle = BorderStyle.None;
            diagText.BackColor = INPUT_BG;
            diagText.ForeColor = TXT;
            diagText.Font = new Font("Consolas", 10f, FontStyle.Regular);
            diagText.ScrollBars = ScrollBars.None;
            diagText.WordWrap = false;
            diagText.Location = new Point(26, 344);
            diagText.Size = new Size(cardWidth - 52, 118);   // 8 строк без скроллбара
            diagText.Text = string.Join(Environment.NewLine, OverlayForm.DiagLines());
            card.Controls.Add(diagText);

            int actionY = 466;
            int actionGap = 10;
            int actionWidth = (cardWidth - 76 - actionGap * 3) / 4;
            MakeOption(card, "Открыть лог", 26, actionY, actionWidth, 34,
                delegate { OverlayForm.OpenLog(); });
            MakeOption(card, "Очистить лог", 26 + actionWidth + actionGap, actionY, actionWidth, 34,
                delegate { OverlayForm.ClearLog(); });
            GButton copyButton = null;
            copyButton = MakeOption(card, "Копировать отчёт", 26 + (actionWidth + actionGap) * 2, actionY, actionWidth, 34,
                delegate
                {
                    try
                    {
                        Clipboard.SetText(Loc.T("FRAMEX — диагностика") + Environment.NewLine +
                            string.Join(Environment.NewLine, OverlayForm.DiagLines()));
                        copyButton.Text = Loc.T("Скопировано");
                    }
                    catch (Exception) { }
                });
            // температура CPU (SMBus) читается только от админа —
            // кнопка повышения прав; после перезапуска просто показывает статус
            if (OverlayForm.IsElevated())
            {
                GButton elev = MakeOption(card, "От администратора",
                    26 + (actionWidth + actionGap) * 3, actionY, actionWidth, 34,
                    delegate { });
                elev.Active = true;
            }
            else
            {
                MakeOption(card, "Запуск от админа",
                    26 + (actionWidth + actionGap) * 3, actionY, actionWidth, 34,
                    delegate { app.RelaunchElevated(); });
            }

            return p;
        }

        // ---------------- СТРАНИЦА 4: О ПРОГРАММЕ ----------------
        Panel BuildAbout()
        {
            Panel p = NewPage("О программе", "Информация о приложении, языке интерфейса и компьютере");
            Panel scroll = NewScrollArea(p, 88);
            int cardWidth = Math.Max(650, scroll.ClientSize.Width - 16);
            CardPanel card = NewCard(scroll, 4, 4, cardWidth, 506);

            Label description = new Label();
            description.Text = Loc.T("FRAMEX — оверлей-мониторинг поверх всех окон.\r\nFPS, GPU, CPU, RAM и температуры всегда на виду.");
            description.ForeColor = TXT;
            description.BackColor = Color.Transparent;
            description.Font = UI_FONT;
            description.AutoSize = false;
            description.Size = new Size(cardWidth - 58, 48);
            description.Location = new Point(28, 24);
            card.Controls.Add(description);

            Label version = new Label();
            version.Text = Loc.T("Версия 1.2.2");
            version.ForeColor = DIM;
            version.BackColor = Color.Transparent;
            version.AutoSize = true;
            version.Location = new Point(28, 78);
            card.Controls.Add(version);

            LinkLabel link = new LinkLabel();
            link.Text = "github.com/c9rse/FRAMEX";
            link.BackColor = Color.Transparent;
            link.ForeColor = SILVER;
            link.LinkColor = SILVER;
            link.VisitedLinkColor = SILVER;
            link.ActiveLinkColor = TXT;
            link.AutoSize = true;
            link.Location = new Point(28, 106);
            link.LinkArea = new LinkArea(0, link.Text.Length);
            link.LinkClicked += delegate
            {
                try { Process.Start("https://github.com/c9rse/FRAMEX"); }
                catch (Exception) { }
            };
            card.Controls.Add(link);

            Div(card, 140, cardWidth - 52);
            Sec(card, "Язык интерфейса", 158);
            string[] codes = { "ru", "en", "fr", "zh" };
            string[] languages = { "Русский", "English", "Français", "中文" };
            int langGap = 10;
            int langWidth = (cardWidth - 76 - langGap * 3) / 4;
            for (int i = 0; i < 4; i++)
            {
                string code = codes[i];
                langB[i] = MakeOption(card, languages[i], 26 + i * (langWidth + langGap), 190, langWidth, 36,
                    delegate
                    {
                        if (sync) return;
                        SetLang(code);
                    });
            }
            Note(card, "Смена языка применяется сразу", 234, 28, cardWidth - 56);
            Div(card, 266, cardWidth - 52);

            Sec(card, "Сведения о системе", 284);
            sysBox = new TextBox();
            sysBox.Multiline = true;
            sysBox.ReadOnly = true;
            sysBox.BorderStyle = BorderStyle.None;
            sysBox.BackColor = INPUT_BG;
            sysBox.ForeColor = TXT;
            sysBox.Font = new Font("Consolas", 10f, FontStyle.Regular);
            sysBox.ScrollBars = ScrollBars.None;
            sysBox.WordWrap = false;
            sysBox.Location = new Point(26, 318);
            sysBox.Size = new Size(cardWidth - 52, 164);
            sysBox.Text = SysInfo.Text();
            card.Controls.Add(sysBox);

            return p;
        }

        // ---------------- ОБНОВЛЕНИЕ СОСТОЯНИЙ ----------------
        public void RefreshUi()
        {
            if (app == null || page == null) return;
            sync = true;
            try
            {
                for (int i = 0; i < posB.Length; i++)
                    if (posB[i] != null) posB[i].Active = (app.CfgCorner() == i);

                for (int i = 0; i < layB.Length; i++)
                    if (layB[i] != null) layB[i].Active = ((app.CfgHorizontal() ? 1 : 0) == i);

                for (int i = 0; i < sizB.Length; i++)
                    if (sizB[i] != null) sizB[i].Active = (app.CfgScale() == i);

                for (int i = 0; i < fonB.Count; i++)
                    fonB[i].Active = ((fonB[i].Tag as string) == app.CfgFont());

                for (int i = 0; i < styB.Length; i++)
                    if (styB[i] != null) styB[i].Active = (app.CfgStyle() == i);

                for (int i = 0; i < linB.Length; i++)
                    if (linB[i] != null) linB[i].Active = app.CfgLine(i);

                for (int i = 0; i < colB.Length; i++)
                {
                    if (colB[i] == null) continue;
                    Color color = app.CfgColorPicked(i) ? app.CfgLineColor(i) : app.CfgTextColor(i);
                    colB[i].BackColor = color;
                    colB[i].Active = false;
                    double luminance = 0.299 * color.R + 0.587 * color.G + 0.114 * color.B;
                    colB[i].ForeColor = luminance > 140 ? Color.Black : Color.White;
                }

                if (rtssBtn != null) rtssBtn.Active = app.CfgFpsRtss();
                if (autoBtn != null) autoBtn.Active = app.CfgFpsAuto();
                if (injectBtn != null) injectBtn.Active = app.CfgInject();
                if (brandBtn != null) brandBtn.Active = app.CfgShowBrand();
                if (graphBtn != null) graphBtn.Active = app.CfgShowGraph();

                string[] codes = { "ru", "en", "fr", "zh" };
                for (int i = 0; i < langB.Length; i++)
                    if (langB[i] != null) langB[i].Active = (codes[i] == Loc.Lang);

                for (int i = 0; i < alphaTr.Length; i++)
                {
                    if (alphaTr[i] == null) continue;
                    int alpha = Math.Max(alphaTr[i].Minimum, Math.Min(alphaTr[i].Maximum, app.CfgLineAlpha(i)));
                    if (alphaTr[i].Value != alpha) alphaTr[i].Value = alpha;
                    if (alphaVal[i] != null) alphaVal[i].Text = AlphaText(alpha);
                }

                InvalidateButtons(posB);
                InvalidateButtons(layB);
                InvalidateButtons(sizB);
                InvalidateButtons(styB);
                InvalidateButtons(linB);
                InvalidateButtons(colB);
                InvalidateButtons(langB);
                for (int i = 0; i < fonB.Count; i++) fonB[i].Invalidate();
                if (rtssBtn != null) rtssBtn.Invalidate();
                if (autoBtn != null) autoBtn.Invalidate();
                if (injectBtn != null) injectBtn.Invalidate();
                if (brandBtn != null) brandBtn.Invalidate();
                if (graphBtn != null) graphBtn.Invalidate();
            }
            finally
            {
                sync = false;
            }
        }

        static void InvalidateButtons(GButton[] buttons)
        {
            for (int i = 0; i < buttons.Length; i++)
                if (buttons[i] != null) buttons[i].Invalidate();
        }

        static Bitmap NavIcon(int kind)
        {
            Bitmap bitmap = new Bitmap(18, 18);
            using (Graphics g = Graphics.FromImage(bitmap))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Color color = ICON_C;
                using (Pen pen = new Pen(color, 1.45f))
                using (SolidBrush brush = new SolidBrush(color))
                {
                    switch (kind)
                    {
                        case 0:
                            g.DrawRectangle(pen, 2, 2, 13, 13);
                            g.FillRectangle(brush, 4, 4, 5, 5);
                            break;
                        case 1:
                            g.FillRectangle(brush, 2, 3, 13, 4);
                            g.FillRectangle(brush, 2, 10, 13, 4);
                            break;
                        case 3:
                            using (Font f = new Font("Segoe UI", 10f, FontStyle.Bold))
                                g.DrawString("A", f, brush, 2, 0);
                            break;
                        case 4:
                            g.DrawEllipse(pen, 2, 2, 13, 13);
                            g.DrawLine(pen, 8.5f, 4, 8.5f, 13);
                            g.DrawLine(pen, 4, 8.5f, 13, 8.5f);
                            break;
                        case 6:   // палитра — цвет и прозрачность
                            g.FillEllipse(brush, 2, 3, 7, 7);
                            g.DrawEllipse(pen, 8, 7, 7, 7);
                            break;
                        case 7:
                            g.DrawEllipse(pen, 2, 2, 13, 13);
                            using (Font f = new Font("Segoe UI", 8f, FontStyle.Bold))
                                g.DrawString("!", f, brush, 6, 2);
                            break;
                        case 9:
                            g.DrawEllipse(pen, 2, 2, 13, 13);
                            using (Font f = new Font("Segoe UI", 8f, FontStyle.Bold))
                                g.DrawString("i", f, brush, 6, 2);
                            break;
                        default:
                            g.DrawLine(pen, 3, 9, 14, 9);
                            g.DrawLine(pen, 9, 4, 14, 9);
                            g.DrawLine(pen, 9, 14, 14, 9);
                            break;
                    }
                }
            }
            return bitmap;
        }
    }

    // ---------------- КНОПКИ БОКОВОГО МЕНЮ ----------------
    class NavButton : Button
    {
        public bool Active;
        bool over;
        bool down;

        public static Color BASE, HOVER, DOWN, A1, A2, BORDER, ACC1, ACC2;

        public static void SetPalette(bool light)
        {
            if (light)
            {
                BASE = Color.FromArgb(233, 235, 239);
                HOVER = Color.FromArgb(221, 224, 230);
                DOWN = Color.FromArgb(213, 217, 224);
                A1 = Color.FromArgb(255, 255, 255);
                A2 = Color.FromArgb(235, 238, 243);
                BORDER = Color.FromArgb(155, 160, 170);
                ACC1 = Color.FromArgb(90, 115, 150);
                ACC2 = Color.FromArgb(150, 90, 115, 150);
            }
            else
            {
                BASE = Color.FromArgb(12, 12, 14);
                HOVER = Color.FromArgb(28, 28, 32);
                DOWN = Color.FromArgb(22, 22, 25);
                A1 = Color.FromArgb(57, 59, 65);
                A2 = Color.FromArgb(37, 38, 43);
                BORDER = Color.FromArgb(82, 85, 94);
                ACC1 = Color.FromArgb(225, 230, 238);
                ACC2 = Color.FromArgb(145, 225, 230, 238);
            }
        }

        public NavButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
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
            Rectangle r = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
            using (SolidBrush back = new SolidBrush(BASE))
                g.FillRectangle(back, ClientRectangle);

            using (GraphicsPath path = Rounding.Rect(r, 11))
            {
                if (Active)
                {
                    using (LinearGradientBrush brush = new LinearGradientBrush(r, A1, A2, 90f))
                        g.FillPath(brush, path);
                    using (Pen border = new Pen(BORDER))
                        g.DrawPath(border, path);
                    Rectangle accentRect = new Rectangle(1, 9, 3, Math.Max(1, Height - 18));
                    using (LinearGradientBrush accent = new LinearGradientBrush(accentRect, ACC1, ACC2, 90f))
                        g.FillRectangle(accent, accentRect);
                }
                else
                {
                    Color fill = down ? DOWN : (over ? HOVER : BASE);
                    using (SolidBrush brush = new SolidBrush(fill))
                        g.FillPath(brush, path);
                }
            }

            if (Image != null)
                g.DrawImage(Image, 12, (Height - 18) / 2, 18, 18);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(42, 0, Width - 50, Height), ForeColor,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }
    }

    // ---------------- УНИВЕРСАЛЬНАЯ КНОПКА ----------------
    class GButton : Button
    {
        public int Radius = 11;
        bool active;
        bool over;
        bool down;

        public bool Active
        {
            get { return active; }
            set
            {
                if (active != value)
                {
                    active = value;
                    Invalidate();
                }
            }
        }

        public static Color FILL, EDGE, LABEL, ACT_FILL, ACT_EDGE;

        public static void SetPalette(bool light)
        {
            if (light)
            {
                FILL = Color.FromArgb(253, 253, 255);
                EDGE = Color.FromArgb(202, 206, 214);
                LABEL = Color.FromArgb(40, 43, 51);
                ACT_FILL = Color.FromArgb(225, 231, 241);
                ACT_EDGE = Color.FromArgb(135, 151, 178);
            }
            else
            {
                FILL = Color.FromArgb(39, 39, 43);
                EDGE = Color.FromArgb(75, 75, 82);
                LABEL = Color.FromArgb(240, 240, 245);
                ACT_FILL = Color.FromArgb(70, 72, 79);
                ACT_EDGE = Color.FromArgb(145, 151, 164);
            }
        }

        public GButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            BackColor = Color.Transparent;
            ForeColor = LABEL;
            Cursor = Cursors.Hand;
            UseVisualStyleBackColor = false;
        }

        protected override void OnMouseEnter(EventArgs e) { over = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { over = false; down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }

        static Color Shift(Color color, int delta)
        {
            int r = Math.Max(0, Math.Min(255, color.R + delta));
            int g = Math.Max(0, Math.Min(255, color.G + delta));
            int b = Math.Max(0, Math.Min(255, color.B + delta));
            return Color.FromArgb(color.A, r, g, b);
        }

        // Нативный Button при каждой перерисовке заливает свой светлый «лицевой»
        // цвет (ButtonFace ≈ 240,240,240), а наш FillPath закрывает только
        // скруглённый путь — в углах оставались белые клинья («артефакты по
        // краям»). Фон рисуем сами: внутри карточки — её градиент, иначе фон родителя.
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (Width <= 0 || Height <= 0) return;

            CardPanel card = Parent as CardPanel;
            if (card != null && card.Height > 0)
            {
                float h = card.Height;
                Color under = card.Parent != null ? card.Parent.BackColor : card.BackColor;
                Color c0 = MixCard(under, (float)Top / h);
                Color c1 = MixCard(under, (float)Bottom / h);
                Rectangle r = new Rectangle(0, 0, Width, Height);
                using (LinearGradientBrush lb = new LinearGradientBrush(r, c0, c1, 90f))
                    e.Graphics.FillRectangle(lb, ClientRectangle);
                return;
            }

            Color bg = BackColor.A == 255 ? BackColor : (Parent != null ? Parent.BackColor : BackColor);
            if (bg.A == 0) bg = Color.FromArgb(18, 18, 20);
            using (SolidBrush b = new SolidBrush(bg))
                e.Graphics.FillRectangle(b, 0, 0, Width, Height);
        }

        // цвет вертикального градиента карточки (CardTop -> CardBottom, альфа 247)
        // поверх подложки — та же формула, что у CardPanel.OnPaint
        static Color MixCard(Color under, float t)
        {
            if (t < 0f) t = 0f;
            if (t > 1f) t = 1f;
            Color top = MainWindowPalette.CardTop;
            Color bottom = MainWindowPalette.CardBottom;
            float a = top.A / 255f;
            float inv = 1f - a;
            int r = (int)Math.Round((top.R + (bottom.R - top.R) * t) * a + under.R * inv);
            int g = (int)Math.Round((top.G + (bottom.G - top.G) * t) * a + under.G * inv);
            int b = (int)Math.Round((top.B + (bottom.B - top.B) * t) * a + under.B * inv);
            return Color.FromArgb(255,
                Math.Max(0, Math.Min(255, r)),
                Math.Max(0, Math.Min(255, g)),
                Math.Max(0, Math.Min(255, b)));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));

            Color custom = BackColor;
            Color baseFill = active ? ACT_FILL : (custom.A == 0 ? FILL : custom);
            Color baseEdge = active ? ACT_EDGE : EDGE;
            int hoverShift = down ? -6 : (over ? 8 : 0);
            Color fill = Shift(baseFill, hoverShift);

            using (GraphicsPath path = Rounding.Rect(r, Radius))
            {
                using (LinearGradientBrush brush = new LinearGradientBrush(r, Shift(fill, 4), Shift(fill, -3), 90f))
                    g.FillPath(brush, path);
                using (Pen border = new Pen(Shift(baseEdge, over ? 12 : 0), 1f))
                    g.DrawPath(border, path);
                if (active)
                {
                    using (Pen shine = new Pen(Color.FromArgb(40, 255, 255, 255), 1f))
                        g.DrawLine(shine, r.Left + Radius, r.Top + 1, r.Right - Radius, r.Top + 1);
                }
            }

            TextRenderer.DrawText(g, Text, Font, r, ForeColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }
    }

    // ---------------- КАРТОЧКА ----------------
    class CardPanel : Panel
    {
        public CardPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Color.FromArgb(26, 26, 29);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            // Фон отрисовывается здесь, чтобы скругления не оставляли чёрных углов.
            e.Graphics.Clear(Parent != null ? Parent.BackColor : BackColor);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
            using (GraphicsPath path = Rounding.Rect(r, 18))
            {
                using (LinearGradientBrush brush = new LinearGradientBrush(r, CardTop(), CardBottom(), 90f))
                    g.FillPath(brush, path);
                using (Pen edge = new Pen(CardEdge(), 1f))
                    g.DrawPath(edge, path);
                using (Pen shine = new Pen(CardShine(), 1f))
                    g.DrawLine(shine, 18, 1, Math.Max(18, Width - 19), 1);
            }
        }

        Color CardTop()
        {
            return MainWindowPalette.CardTop;
        }
        Color CardBottom()
        {
            return MainWindowPalette.CardBottom;
        }
        Color CardEdge()
        {
            return MainWindowPalette.CardBorder;
        }
        Color CardShine()
        {
            return MainWindowPalette.CardHighlight;
        }
    }

    // ---------------- СЛАЙДЕР ПРОЗРАЧНОСТИ ----------------
    // Нативный TrackBar при скролле страницы перерисовывал свой белый фон
    // (видно на записи экрана: блок слайдеров мигал) — рисуем свой, он
    // перерисовывается без белой вспышки и выглядит как весь остальной UI.
    class AlphaSlider : Panel
    {
        int min = 0, max = 255, val = 0;
        bool drag;
        const int INSET = 9;

        public event EventHandler ValueChanged;

        public int Minimum
        {
            get { return min; }
            set { min = value; Invalidate(); }
        }

        public int Maximum
        {
            get { return max; }
            set { max = value; Invalidate(); }
        }

        public int Value
        {
            get { return val; }
            set
            {
                int v = value;
                if (v < min) v = min;
                if (v > max) v = max;
                if (v == val) return;
                val = v;
                Invalidate();
                if (ValueChanged != null) ValueChanged(this, EventArgs.Empty);
            }
        }

        public AlphaSlider()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Height = 26;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            int cy = Height / 2;
            int trackW = Math.Max(1, Width - INSET * 2);
            using (SolidBrush b = new SolidBrush(MainWindowPalette.SliderTrack))
                g.FillRectangle(b, new Rectangle(INSET, cy - 1, trackW, 3));

            int span = Math.Max(1, max - min);
            int x = (int)((long)trackW * (val - min) / span);
            int thumbH = Math.Min(18, Height - 6);
            Rectangle thumb = new Rectangle(INSET + x - 5, cy - thumbH / 2, 10, thumbH);
            if (thumb.X < 0) thumb.X = 0;
            if (thumb.Right > Width) thumb.X = Width - thumb.Width;
            using (GraphicsPath path = Rounding.Rect(thumb, 4))
            using (SolidBrush b = new SolidBrush(MainWindowPalette.SliderThumb))
                g.FillPath(b, path);
        }

        void SetFromX(int x)
        {
            int span = Math.Max(1, Width - INSET * 2);
            int p = x - INSET;
            if (p < 0) p = 0;
            if (p > span) p = span;
            Value = min + (int)((long)(max - min) * p / span);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            drag = true;
            Capture = true;
            SetFromX(e.X);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (drag) SetFromX(e.X);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            drag = false;
            Capture = false;
        }
    }

    // ---------------- СКРОЛЛ-ПАНЕЛЬ ----------------
    // Системный скроллбар WinForms в тёмной теме либо белый, либо не виден —
    // рисуем свою чёрную полосу. Появляется только когда контент не влезает.
    class ScrollPanel : Panel
    {
        const int GWL_STYLE = -16;
        const int WS_VSCROLL = 0x00200000;
        const int WS_HSCROLL = 0x00100000;

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

        public ScrollPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }

        // высота контента считаем по детям — DisplayRectangle у AutoScroll бывает неактуален
        int ContentHeight()
        {
            int max = 0;
            foreach (Control c in Controls)
                if (c.Bottom > max) max = c.Bottom;
            return max;
        }

        bool NeedBar
        {
            get { return ContentHeight() > ClientSize.Height + 4; }
        }

        // размер и положение "пальца"
        Rectangle Thumb()
        {
            int trackH = ClientSize.Height - 16;
            int content = ContentHeight();
            int view = ClientSize.Height;
            int thumbH = trackH * view / content;
            if (thumbH < 36) thumbH = 36;
            if (thumbH > trackH) thumbH = trackH;
            int maxScroll = content - view;
            int scrolled = -AutoScrollPosition.Y;
            if (scrolled < 0) scrolled = 0;
            if (scrolled > maxScroll) scrolled = maxScroll;
            int y = 8 + (maxScroll > 0 ? (trackH - thumbH) * scrolled / maxScroll : 0);
            // карточки занимают Width-16 от x=4 (правый край Width-12) — thumb дальше, чтобы не перекрывался
            return new Rectangle(ClientSize.Width - 11, y, 7, thumbH);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (!NeedBar) return;

            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            Rectangle thumb = Thumb();
            using (GraphicsPath path = Rounding.Rect(thumb, 4))
            {
                using (SolidBrush fill = new SolidBrush(Color.FromArgb(235, 8, 8, 10)))
                    g.FillPath(fill, path);
                using (Pen edge = new Pen(Color.FromArgb(70, 255, 255, 255), 1f))
                    g.DrawPath(edge, path);
            }
        }

        protected override void OnScroll(ScrollEventArgs se)
        {
            base.OnScroll(se);
            Invalidate();
            InvalidateCards();
        }

        // WinForms не всегда поднимает OnScroll при AutoScroll — ловим сообщения окна
        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg == 0x0115 || m.Msg == 0x020A) { Invalidate(); InvalidateCards(); }  // WM_VSCROLL, WM_MOUSEWHEEL
        }

        // При скролле дочерние карточки сдвигаются, и их область наверху остаётся
        // неперерисованной до следующего кадра (видна белая кромка — «мигание»).
        // Инвалидируем и сразу, синхронно, перерисовываем каждую карточку.
        void InvalidateCards()
        {
            foreach (Control c in Controls)
            {
                c.Invalidate();
                c.Update();
            }
        }

        protected override void OnLayout(LayoutEventArgs levent)
        {
            base.OnLayout(levent);

            // Системный скроллбар WinForms в тёмной теме выглядит белым/серым — убираем его
            // на постоянной основе (снимаем WS_VSCROLL), полосу рисуем сами.
            // Снимаем только если он есть — повторных вызовов и цикла перерисовок нет.
            try
            {
                int style = GetWindowLong(Handle, GWL_STYLE);
                if ((style & (WS_VSCROLL | WS_HSCROLL)) != 0)
                {
                    SetWindowLong(Handle, GWL_STYLE, style & ~(WS_VSCROLL | WS_HSCROLL));
                    // без этого клиентская область не пересчитается и 17px останутся зарезервированы
                    SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0,
                        0x0001 | 0x0002 | 0x0004 | 0x0020);  // NOMOVE|NOSIZE|NOZORDER|FRAMECHANGED
                }
            }
            catch (Exception) { }

            Invalidate();
        }

        // колесо мыши поверх дочерних контролов тоже должно прокручивать
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            Invalidate();
            InvalidateCards();
        }
    }

    // Небольшой мост для отрисовки карточек без дублирования палитры.
    static class MainWindowPalette
    {
        public static Color CardTop = Color.FromArgb(247, 37, 37, 41);
        public static Color CardBottom = Color.FromArgb(247, 24, 24, 28);
        public static Color CardBorder = Color.FromArgb(62, 255, 255, 255);
        public static Color CardHighlight = Color.FromArgb(28, 255, 255, 255);
        public static Color SliderTrack = Color.FromArgb(190, 199, 213);
        public static Color SliderThumb = Color.FromArgb(0, 122, 215);
    }

    static class Rounding
    {
        public static GraphicsPath Rect(Rectangle rectangle, int radius)
        {
            GraphicsPath path = new GraphicsPath();
            if (radius <= 0)
            {
                path.AddRectangle(rectangle);
                return path;
            }

            int diameter = radius * 2;
            if (diameter > rectangle.Width) diameter = rectangle.Width;
            if (diameter > rectangle.Height) diameter = rectangle.Height;
            path.AddArc(rectangle.X, rectangle.Y, diameter, diameter, 180, 90);
            path.AddArc(rectangle.Right - diameter, rectangle.Y, diameter, diameter, 270, 90);
            path.AddArc(rectangle.Right - diameter, rectangle.Bottom - diameter, diameter, diameter, 0, 90);
            path.AddArc(rectangle.X, rectangle.Bottom - diameter, diameter, diameter, 90, 90);
            path.CloseFigure();
            return path;
        }
    }
}
