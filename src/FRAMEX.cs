using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Framex
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            // Все DLL лежат в подпапке lib — подхватываем их оттуда
            AppDomain.CurrentDomain.AssemblyResolve += (sender, args) =>
            {
                string dir = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "lib");
                string file = System.IO.Path.Combine(dir,
                    new System.Reflection.AssemblyName(args.Name).Name + ".dll");
                if (System.IO.File.Exists(file))
                    return System.Reflection.Assembly.LoadFrom(file);
                return null;
            };

            bool created;
            using (var mtx = new System.Threading.Mutex(false, "FRAMEX_SingleInstance", out created))
            {
                if (!created) return;

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new OverlayForm());
            }
        }
    }

    // ------------------------------------------------------------------
    // CPU + RAM
    // ------------------------------------------------------------------
    static class SystemMetrics
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll")]
        static extern bool GetSystemTimes(out long idleTime, out long kernelTime, out long userTime);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

        static long prevIdle, prevKernel, prevUser;
        static bool hasPrev;
        static double cpu = 0;

        // call once at start so the first tick has a baseline
        public static void Init()
        {
            long i, k, u;
            if (GetSystemTimes(out i, out k, out u))
            {
                prevIdle = i; prevKernel = k; prevUser = u;
                hasPrev = true;
            }
        }

        public static double CpuPercent()
        {
            long i, k, u;
            if (hasPrev && GetSystemTimes(out i, out k, out u))
            {
                long dIdle = i - prevIdle;
                long dTotal = (k - prevKernel) + (u - prevUser);
                if (dTotal > 0)
                {
                    double v = 100.0 * (1.0 - (double)dIdle / dTotal);
                    if (v < 0) v = 0;
                    if (v > 100) v = 100;
                    cpu = v;
                }
                prevIdle = i; prevKernel = k; prevUser = u;
                hasPrev = true;
            }
            return cpu;
        }

        public static string RamText(out bool ok)
        {
            var ms = new MEMORYSTATUSEX();
            ms.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
            if (GlobalMemoryStatusEx(ref ms) && ms.ullTotalPhys > 0)
            {
                ok = true;
                double totalGb = ms.ullTotalPhys / 1073741824.0;
                double usedGb = (ms.ullTotalPhys - ms.ullAvailPhys) / 1073741824.0;
                return string.Format("{0:0.0}/{1:0.0}GB", usedGb, totalGb);
            }
            ok = false;
            return "--";
        }
    }

    // ------------------------------------------------------------------
    // GPU via NVIDIA NVML
    // ------------------------------------------------------------------
    static class GpuNvml
    {
        [StructLayout(LayoutKind.Sequential)]
        struct NvmlUtil { public uint gpu; public uint memory; }

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern IntPtr LoadLibrary(string name);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)]
        static extern IntPtr GetProcAddress(IntPtr h, string name);

        delegate int FnInit();
        delegate int FnHandle(uint index, out IntPtr dev);
        delegate int FnUtil(IntPtr dev, out NvmlUtil util);
        delegate int FnTemp(IntPtr dev, uint sensor, out uint temp);   // sensor 0 = GPU
        static FnInit init;
        static FnHandle handle;
        static FnUtil util;
        static FnTemp temp;
        static IntPtr dev;
        static bool ready;

        public static void Init()
        {
            try
            {
                IntPtr lib = LoadLibrary("nvml.dll");
                if (lib == IntPtr.Zero) return;
                init = (FnInit)Marshal.GetDelegateForFunctionPointer(
                    GetProcAddress(lib, "nvmlInit_v2"), typeof(FnInit));
                handle = (FnHandle)Marshal.GetDelegateForFunctionPointer(
                    GetProcAddress(lib, "nvmlDeviceGetHandleByIndex_v2"), typeof(FnHandle));
                util = (FnUtil)Marshal.GetDelegateForFunctionPointer(
                    GetProcAddress(lib, "nvmlDeviceGetUtilizationRates"), typeof(FnUtil));
                temp = (FnTemp)Marshal.GetDelegateForFunctionPointer(
                    GetProcAddress(lib, "nvmlDeviceGetTemperature"), typeof(FnTemp));
                if (init == null || handle == null || util == null || temp == null) return;
                if (init() != 0) return;
                if (handle(0, out dev) != 0) return;
                ready = true;
            }
            catch (Exception) { ready = false; }
        }

        // "50% 57°C"
        public static bool Available
        {
            get { return ready; }
        }

        public static string Read(out bool ok)
        {
            ok = false;
            if (!ready) return "--";
            try
            {
                NvmlUtil u;
                uint t;
                bool gu = util(dev, out u) == 0;
                bool gt = temp(dev, 0, out t) == 0;
                if (!gu && !gt) return "--";
                ok = true;
                string s = gu ? string.Format("{0}%", u.gpu) : "--";
                if (gt) s += string.Format("  {0}°C", t);
                return s;
            }
            catch (Exception) { ok = false; }
            return "--";
        }
    }

    // ------------------------------------------------------------------
    // Sensors via LibreHardwareMonitor (background reader thread)
    // CPU temperature, plus GPU load/temperature as a fallback for AMD
    // (NVML is NVIDIA-only, so AMD cards read from here instead)
    // ------------------------------------------------------------------
    static class CpuTemp
    {
        static double value = -100;
        static double gpuLoad = -100;
        static double gpuTemp = -100;
        static volatile bool ready;

        public static void Start()
        {
            var t = new System.Threading.Thread(Worker);
            t.IsBackground = true;
            t.Start();
        }

        static void Worker()
        {
            try
            {
                var computer = new LibreHardwareMonitor.Hardware.Computer();
                computer.IsCpuEnabled = true;
                computer.IsGpuEnabled = true;       // AMD/Intel GPU fallback
                computer.IsMotherboardEnabled = false;
                computer.IsControllerEnabled = false;
                computer.IsStorageEnabled = false;
                computer.IsNetworkEnabled = false;
                computer.IsMemoryEnabled = false;
                computer.Open();
                ready = true;

                string[] cpuTempPref = { "tctl", "tdie", "package", "cpu", "core" };
                // "core"/"edge" first: on AMD "junction"/"hot spot" run much hotter
                // (hot spot is intentionally never used)
                string[] gpuTempPref = { "gpu core", "core", "edge", "gpu", "junction" };
                string[] gpuLoadPref = { "gpu core", "core", "gpu", "3d", "render" };

                while (true)
                {
                    double cpu = -100, gt = -100, gl = -100;
                    try
                    {
                        foreach (var hw in computer.Hardware)
                        {
                            string kind = hw.HardwareType.ToString();
                            bool isCpu = (kind == "Cpu");
                            bool isGpu = kind.StartsWith("Gpu");

                            hw.Update();
                            Collect(hw, isCpu, isGpu, cpuTempPref, gpuTempPref, gpuLoadPref,
                                ref cpu, ref gt, ref gl);

                            // some CPUs (Intel) report through sub-hardware
                            foreach (var sub in hw.SubHardware)
                            {
                                sub.Update();
                                Collect(sub, isCpu, isGpu, cpuTempPref, gpuTempPref, gpuLoadPref,
                                    ref cpu, ref gt, ref gl);
                            }
                        }
                    }
                    catch (Exception) { }

                    if (cpu > -50) value = cpu;          // keep last good reading
                    if (gt > -50) gpuTemp = gt;
                    if (gl > -50) gpuLoad = gl;
                    System.Threading.Thread.Sleep(1000);
                }
            }
            catch (Exception)
            {
                ready = false;                  // no admin rights / driver missing
            }
        }

        static void Collect(LibreHardwareMonitor.Hardware.IHardware hw,
            bool isCpu, bool isGpu,
            string[] cpuPref, string[] gpuTempPref, string[] gpuLoadPref,
            ref double cpu, ref double gt, ref double gl)
        {
            if (isCpu)
            {
                double v = Pick(hw, LibreHardwareMonitor.Hardware.SensorType.Temperature, cpuPref);
                if (v > cpu) cpu = v;
            }
            else if (isGpu)
            {
                double t = Pick(hw, LibreHardwareMonitor.Hardware.SensorType.Temperature, gpuTempPref);
                double l = Pick(hw, LibreHardwareMonitor.Hardware.SensorType.Load, gpuLoadPref);
                if (t > gt) gt = t;
                if (l > gl) gl = l;
            }
        }

        // most representative sensor: prefs are tried in order, the first
        // level that matches anything wins (so "gpu core" beats "gpu memory")
        static double Pick(LibreHardwareMonitor.Hardware.IHardware hw,
            LibreHardwareMonitor.Hardware.SensorType st, string[] pref)
        {
            var vals = new System.Collections.Generic.List<double>();
            foreach (var s in hw.Sensors)
            {
                if (s.SensorType != st) continue;
                if (!s.Value.HasValue) continue;
                double v = s.Value.Value;
                if (st == LibreHardwareMonitor.Hardware.SensorType.Temperature)
                {
                    if (v <= 0 || v > 150) continue;
                    // never show hot spot, no matter which level matches
                    if (s.Name.ToLowerInvariant().Contains("hot spot")) continue;
                }
                else if (v < 0 || v > 100) continue;
                vals.Add(v);
            }
            if (vals.Count == 0) return -100;

            for (int p = 0; p < pref.Length; p++)
            {
                double best = -100;
                foreach (var s in hw.Sensors)
                {
                    if (s.SensorType != st || !s.Value.HasValue) continue;
                    double v = s.Value.Value;
                    if (st == LibreHardwareMonitor.Hardware.SensorType.Temperature)
                    {
                        if (v <= 0 || v > 150) continue;
                        if (s.Name.ToLowerInvariant().Contains("hot spot")) continue;
                    }
                    else if (v < 0 || v > 100) continue;

                    if (s.Name.ToLowerInvariant().Contains(pref[p]) && v > best) best = v;
                }
                if (best > -50) return best;
            }
            return vals[0];      // nothing matched a preference: first sensor
        }

        // "57°C" or "--"
        public static string Read()
        {
            if (!ready || value < -50) return "--";
            return string.Format("{0:0}°C", Math.Round(value));
        }

        // "60%  72°C" or "--"  (used only when NVML is unavailable)
        public static string GpuText(out bool ok)
        {
            ok = false;
            if (!ready) return "--";
            bool hl = gpuLoad > -50;
            bool ht = gpuTemp > -50;
            if (!hl && !ht) return "--";
            ok = true;
            string s = hl ? string.Format("{0:0}%", Math.Round(gpuLoad)) : "--";
            if (ht) s += string.Format("  {0:0}°C", Math.Round(gpuTemp));
            return s;
        }
    }

    // ------------------------------------------------------------------
    // FPS via RTSS shared memory (RivaTuner Statistics Server)
    // ------------------------------------------------------------------
    static class RtssFps
    {
        const uint FILE_MAP_READ = 0x0004;
        // 'RTSS' multi-char literal = 0x52545353 (bytes in memory: "SSTR")
        const int RTSS_SIG = 0x52545353;
        const int RTSS_SIG_ALT = 0x53535452;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr OpenFileMapping(uint access, bool inherit, string name);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr MapViewOfFile(IntPtr mapping, uint access, uint offHigh, uint offLow, UIntPtr bytes);

        [DllImport("kernel32.dll")]
        static extern bool UnmapViewOfFile(IntPtr baseAddr);

        [DllImport("kernel32.dll")]
        static extern bool CloseHandle(IntPtr h);

        [DllImport("user32.dll")]
        static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

        static string[] names = { "RTSSSharedMemoryV2", @"Global\RTSSSharedMemoryOSD", @"RTSSSharedMemoryOSD" };

        static double lastFps = -1;
        static DateTime lastStart = DateTime.MinValue;

        // returns FPS; -1 only if we never saw a single value yet
        public static double Read()
        {
            double fps = ReadRaw();
            if (fps >= 0) { lastFps = fps; return fps; }
            return lastFps;      // keep the last known value, line never goes empty
        }

        // make sure RTSS itself is running (it is the only FPS source)
        static void EnsureRtss()
        {
            if ((DateTime.UtcNow - lastStart).TotalSeconds < 20) return;
            lastStart = DateTime.UtcNow;
            try
            {
                if (Process.GetProcessesByName("RTSS").Length > 0) return;
                string p = @"C:\Program Files (x86)\RivaTuner Statistics Server\RTSS.exe";
                if (!System.IO.File.Exists(p))
                    p = @"C:\Program Files\RivaTuner Statistics Server\RTSS.exe";
                if (System.IO.File.Exists(p)) Process.Start(p);
            }
            catch (Exception) { }
        }

        static double ReadRaw()
        {
            uint fgPid = 0;
            IntPtr fg = GetForegroundWindow();
            if (fg != IntPtr.Zero) GetWindowThreadProcessId(fg, out fgPid);

            IntPtr map = IntPtr.Zero;
            foreach (string n in names)
            {
                map = OpenFileMapping(FILE_MAP_READ, false, n);
                if (map != IntPtr.Zero) break;
            }
            if (map == IntPtr.Zero) { EnsureRtss(); return -1; }   // RTSS not running

            IntPtr view = IntPtr.Zero;
            try
            {
                view = MapViewOfFile(map, FILE_MAP_READ, 0, 0, UIntPtr.Zero);
                if (view == IntPtr.Zero) return -1;

                int sig = Marshal.ReadInt32(view, 0);
                if (sig != RTSS_SIG && sig != RTSS_SIG_ALT) return -1;   // RTSS not initialized yet

                int version = Marshal.ReadInt32(view, 4);
                int major = version >> 16;

                // old v1.x layout: signature, version, time0, time1, frames
                if (major < 2)
                {
                    int t0 = Marshal.ReadInt32(view, 8);
                    int t1 = Marshal.ReadInt32(view, 12);
                    int fr = Marshal.ReadInt32(view, 16);
                    if (t1 > t0) return 1000.0 * fr / (t1 - t0);
                    return -1;
                }

                int entrySize = Marshal.ReadInt32(view, 8);
                int arrOff = Marshal.ReadInt32(view, 12);
                int arrSize = Marshal.ReadInt32(view, 16);
                if (entrySize < 284 || arrOff <= 0 || arrSize <= 0) return -1;

                // dwAppArrSize = NUMBER of app entries (RTSS 7.x, verified)
                int count = arrSize;
                if (count > 4096) count = 4096;

                // RTSS itself remembers the last foreground 3D app (v2.16+)
                uint rtssFg = 0;
                if (major > 2 || (major == 2 && (version & 0xFFFF) >= 16))
                    rtssFg = (uint)Marshal.ReadInt32(view, 68);

                // 1) the app focused right now
                if (fgPid != 0)
                {
                    double v = FindFps(view, arrOff, entrySize, count, fgPid);
                    if (v >= 0) return v;
                }
                // 2) the 3D app RTSS considers foreground
                if (rtssFg != 0)
                {
                    double v = FindFps(view, arrOff, entrySize, count, rtssFg);
                    if (v >= 0) return v;
                }
                // 3) any entry that currently has frame data (most recent first)
                double best = -1;
                int bestT1 = -1;
                for (int i = 0; i < count; i++)
                {
                    IntPtr e = new IntPtr(view.ToInt64() + arrOff + i * (long)entrySize);
                    if ((uint)Marshal.ReadInt32(e, 0) == 0) continue;
                    int t1 = Marshal.ReadInt32(e, 272);
                    if (t1 <= bestT1) continue;
                    double v = FpsAt(e);
                    if (v >= 0) { best = v; bestT1 = t1; }
                }
                return best;
            }
            catch (Exception) { return -1; }
            finally
            {
                if (view != IntPtr.Zero) UnmapViewOfFile(view);
                if (map != IntPtr.Zero) CloseHandle(map);
            }
        }

        static double FindFps(IntPtr view, int arrOff, int entrySize, int count, uint pid)
        {
            for (int i = 0; i < count; i++)
            {
                IntPtr e = new IntPtr(view.ToInt64() + arrOff + i * (long)entrySize);
                if ((uint)Marshal.ReadInt32(e, 0) != pid) continue;
                return FpsAt(e);
            }
            return -1;
        }

        // dwProcessID=0, szName=4(260), dwFlags=264,
        // dwTime0=268, dwTime1=272, dwFrames=276, dwFrameTime=280
        static double FpsAt(IntPtr entry)
        {
            int t0 = Marshal.ReadInt32(entry, 268);
            int t1 = Marshal.ReadInt32(entry, 272);
            int frames = Marshal.ReadInt32(entry, 276);
            int frameTime = Marshal.ReadInt32(entry, 280);

            int span = t1 - t0;
            if (span >= 200 && frames > 0)
            {
                double fps = 1000.0 * frames / span;
                if (fps >= 0 && fps < 10000) return fps;
            }
            if (frameTime > 0)
            {
                double fps = 1000000.0 / frameTime;
                if (fps > 0 && fps < 10000) return fps;
            }
            return -1;
        }
    }

    // ------------------------------------------------------------------
    // Overlay window
    // ------------------------------------------------------------------
    class OverlayForm : Form
    {
        const int WS_EX_TRANSPARENT = 0x00000020;
        const int WS_EX_TOOLWINDOW = 0x00000080;
        const int WS_EX_TOPMOST = 0x00000008;
        const int WS_EX_NOACTIVATE = 0x08000000;
        const int WS_EX_LAYERED = 0x00080000;

        // ---- layered window (per-pixel alpha, no fuchsia key) ----
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }
        [StructLayout(LayoutKind.Sequential)]
        struct BLENDFUNCTION
        {
            public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct BITMAPINFOHEADER
        {
            public uint biSize; public int biWidth; public int biHeight;
            public short biPlanes; public short biBitCount; public uint biCompression;
            public uint biSizeImage; public int biXPelsPerMeter; public int biYPelsPerMeter;
            public uint biClrUsed; public uint biClrImportant;
        }

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst,
            ref SIZE psize, IntPtr hdcSrc, ref POINT pptSrc, int crKey,
            ref BLENDFUNCTION pblend, uint dwFlags);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hWnd, IntPtr hdc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hdc, IntPtr hObject);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr hObject);
        [DllImport("gdi32.dll")]
        static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFOHEADER pbmi,
            uint iUsage, out IntPtr ppvBits, IntPtr hSection, uint dwOffset);

        Font font;
        Timer timer;
        NotifyIcon tray;
        int corner;                       // 0..7 see titles[]
        int scaleIdx;                     // 0..3
        int styleIdx;                     // 0..4 (0 = default)
        bool horizontal;                  // false = в столбик, true = в строку
        bool[] showLine = { true, true, true, true };   // FPS, GPU, CPU, RAM
        Color[] lineColors = new Color[4];              // custom color per line
        bool[] colorPicked = new bool[4];               // true = user chose a color
        ToolStripMenuItem[] cornerItems;
        ToolStripMenuItem[] scaleItems;
        ToolStripMenuItem[] styleItems;
        ToolStripMenuItem[] lineItems;
        ToolStripMenuItem[] colorItems;
        ToolStripMenuItem[] layoutItems;

        static readonly float[] fontSizes = { 9f, 11f, 14f, 17f };
        const int gapH = 18;              // отступ между блоками в горизонтальной раскладке
        const int gapV = 2;               // отступ между строками
        const int brandGap = 3;           // от последней строки до FRAMEX
        const int padT = 5;               // отступ сверху
        const int padB = 5;               // отступ снизу
        const int padX = 8;               // отступ слева
        const string BrandText = "FRAMEX";
        float brandW;                     // измеренная ширина надписи
        static readonly string[] scaleNames = { "Мелкая", "Обычная", "Крупная", "Очень крупная" };
        static readonly string[] titles =
        {
            "Верх-лево", "Верх-право", "Низ-лево", "Низ-право",
            "Сверху-центр", "Снизу-центр", "Слева-центр", "Справа-центр"
        };
        static readonly string[] layoutNames = { "В столбик", "В строку" };
        static readonly string[] styleNames =
            { "По умолчанию", "Без фона", "Стекло", "Неон", "Классика" };
        static readonly string[] lineNames = { "FPS", "GPU", "CPU", "RAM" };
        static readonly string[] regLines = { "showFps", "showGpu", "showCpu", "showRam" };
        static readonly string[] regColors = { "colorFps", "colorGpu", "colorCpu", "colorRam" };
        static readonly string[] fontNames =
            { "Consolas", "Cascadia Mono", "Cascadia Code", "Lucida Console", "Courier New", "Segoe UI" };
        string fontName = "Consolas";
        ToolStripMenuItem[] fontItems;
        const string RegPath = "Software\\FRAMEX";
        const string RegPathPrev = "Software\\FRAMEX BY SH9";   // прошлое имя — переносим настройки
        const string RegPathOld = "Software\\fpskaari";   // старое имя — переносим настройки

        string sFps = "--";
        string sGpu = "--";
        string sCpu = "--";
        string sRam = "--";

        // per-style text palettes
        static readonly Color[] colDefault =
            { Color.White, Color.LimeGreen, Color.OrangeRed, Color.DeepSkyBlue };
        static readonly Color[] colGlass =
        {
            Color.FromArgb(255, 25, 25, 30),
            Color.FromArgb(255, 0, 115, 25),
            Color.FromArgb(255, 185, 55, 0),
            Color.FromArgb(255, 0, 90, 170)
        };
        static readonly Color[] colClassic =
        {
            Color.White,
            Color.FromArgb(255, 130, 255, 130),
            Color.FromArgb(255, 255, 160, 70),
            Color.FromArgb(255, 120, 215, 255)
        };

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_TOPMOST |
                              WS_EX_NOACTIVATE | WS_EX_LAYERED;
                return cp;
            }
        }

        public OverlayForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            Text = "FRAMEX";
            // no BackColor / TransparencyKey: per-pixel alpha instead

            font = new Font("Consolas", 11f, FontStyle.Bold);

            LoadSettings();
            SaveSettings();          // закрепить настройки под новым именем проекта

            SystemMetrics.Init();
            GpuNvml.Init();
            CpuTemp.Start();

            BuildTray();
            ApplyCorner(corner);
            UpdateScale();

            timer = new Timer();
            timer.Interval = 500;
            timer.Tick += OnTick;
            timer.Start();

            Render();               // first frame before show
        }

        // ---------------- settings ----------------
        void LoadSettings()
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RegPath))
                {
                    if (k != null) ReadSettings(k);
                }
                // старое имя проекта — переносим настройки один раз
                bool any = false;
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RegPath))
                    any = (k != null && k.GetValue("corner") != null);
                if (!any)
                {
                    using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RegPathPrev))
                    {
                        if (k != null)
                        {
                            ReadSettings(k);
                            any = (k.GetValue("corner") != null);   // перенесли — дальше не смотрим
                        }
                    }
                }
                if (!any)
                {
                    using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RegPathOld))
                    {
                        if (k != null) ReadSettings(k);
                    }
                }
            }
            catch (Exception) { }
            if (corner < 0 || corner > 7) corner = 0;
            if (scaleIdx < 0 || scaleIdx > 3) scaleIdx = 1;
            if (styleIdx < 0 || styleIdx > 4) styleIdx = 0;
            if (!FontExists(fontName)) fontName = "Consolas";
        }

        void ReadSettings(Microsoft.Win32.RegistryKey k)
        {
            object c = k.GetValue("corner");
            object s = k.GetValue("scale");
            object st = k.GetValue("style");
            object fn = k.GetValue("font");
            object lay = k.GetValue("layout");
            if (c is int) corner = (int)c;
            if (s is int) scaleIdx = (int)s;
            if (st is int) styleIdx = (int)st;
            if (fn is string && (string)fn != "") fontName = (string)fn;
            if (lay is int) horizontal = ((int)lay != 0);
            for (int i = 0; i < 4; i++)
            {
                object v = k.GetValue(regLines[i]);
                if (v is int) showLine[i] = ((int)v != 0);
                object cv = k.GetValue(regColors[i]);
                if (cv is int)
                {
                    int rgb = (int)cv;
                    lineColors[i] = Color.FromArgb((rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255);
                    colorPicked[i] = true;
                }
            }
        }

        static bool FontExists(string name)
        {
            try
            {
                using (var f = new Font(name, 10f))
                    return string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception) { return false; }
        }

        void SaveSettings()
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RegPath))
                {
                    k.SetValue("corner", corner, Microsoft.Win32.RegistryValueKind.DWord);
                    k.SetValue("scale", scaleIdx, Microsoft.Win32.RegistryValueKind.DWord);
                    k.SetValue("style", styleIdx, Microsoft.Win32.RegistryValueKind.DWord);
                    k.SetValue("font", fontName, Microsoft.Win32.RegistryValueKind.String);
                    k.SetValue("layout", horizontal ? 1 : 0, Microsoft.Win32.RegistryValueKind.DWord);
                    for (int i = 0; i < 4; i++)
                    {
                        k.SetValue(regLines[i], showLine[i] ? 1 : 0, Microsoft.Win32.RegistryValueKind.DWord);
                        if (colorPicked[i])
                        {
                            Color c = lineColors[i];
                            int rgb = (c.R << 16) | (c.G << 8) | c.B;
                            k.SetValue(regColors[i], rgb, Microsoft.Win32.RegistryValueKind.DWord);
                        }
                    }
                }
            }
            catch (Exception) { }
        }

        // effective color: user choice wins, otherwise the style palette
        Color LineColor(int i)
        {
            return colorPicked[i] ? lineColors[i] : TextColors()[i];
        }

        // бренд: белый, но на светлом фоне (стиль «Стекло») — тёмный, иначе не видно
        Color BrandColor()
        {
            return (styleIdx == 2) ? Color.FromArgb(255, 70, 70, 76) : Color.White;
        }

        bool AnyLine()
        {
            for (int i = 0; i < 4; i++) if (showLine[i]) return true;
            return false;
        }

        void UpdateScale()
        {
            Font old = font;
            font = new Font(fontName, fontSizes[scaleIdx], FontStyle.Bold);
            if (old != null) old.Dispose();

            // size from measured text (only visible lines count)
            using (var bmp = new Bitmap(1, 1))
            using (var g = Graphics.FromImage(bmp))
            {
                SizeF max = SizeF.Empty;
                string[] lines = { "FPS  8888", "GPU  100%  100°C", "CPU  100%  100°C", "RAM  88.8/88.8GB" };
                // в строку подпись и значение вплотную (один пробел)
                string[] linesH = { "FPS 8888", "GPU 100% 100°C", "CPU 100% 100°C", "RAM 88.8/88.8GB" };
                int n = 0;
                for (int i = 0; i < 4; i++)
                {
                    if (!showLine[i]) continue;
                    n++;
                    SizeF sz = g.MeasureString(lines[i], font);
                    if (sz.Width > max.Width) max.Width = sz.Width;
                    if (sz.Height > max.Height) max.Height = sz.Height;
                }
                if (n == 0) n = 1;
                brandW = (float)Math.Ceiling(g.MeasureString(BrandText, font).Width);
                int w, h;
                if (horizontal)
                {
                    // в строку: реальная сумма ширин + отступы + вертикальные разделители
                    float sum = 0f;
                    int cnt = 0;
                    for (int i = 0; i < 4; i++)
                    {
                        if (!showLine[i]) continue;
                        sum += (float)Math.Ceiling(g.MeasureString(linesH[i], font).Width);
                        cnt++;
                    }
                    if (cnt == 0) { sum = max.Width; cnt = 1; }
                    // разделителей больше нет — только отступы
                    w = (int)Math.Ceiling(sum + brandW + gapH * cnt) + 2 * padX;
                    h = (int)Math.Ceiling(max.Height) + 16;
                }
                else
                {
                    // в столбик: строки + FRAMEX вплотную
                    float lhPx = font.GetHeight(g);
                    h = (int)Math.Ceiling(padT + n * lhPx + (n - 1) * gapV +
                         brandGap + lhPx + padB);
                    w = (int)Math.Ceiling(max.Width) + 22;
                }
                Size = new Size(Math.Max(w, 110), Math.Max(h, 34));
            }

            for (int i = 0; i < scaleItems.Length; i++)
                scaleItems[i].Checked = (i == scaleIdx);
            for (int i = 0; i < styleItems.Length; i++)
                styleItems[i].Checked = (i == styleIdx);
            for (int i = 0; i < lineItems.Length; i++)
                lineItems[i].Checked = showLine[i];
            for (int i = 0; i < layoutItems.Length; i++)
                layoutItems[i].Checked = (i == (horizontal ? 1 : 0));
            for (int i = 0; i < fontItems.Length; i++)
                if (fontItems[i] != null)
                    fontItems[i].Checked =
                        string.Equals(fontNames[i], fontName, StringComparison.OrdinalIgnoreCase);

            ApplyCorner(corner);    // re-place with new size
            Render();
        }

        void SetStyle(int s)
        {
            if (s < 0 || s > 4) s = 0;
            styleIdx = s;
            SaveSettings();
            for (int i = 0; i < styleItems.Length; i++)
                styleItems[i].Checked = (i == styleIdx);
            Render();
        }

        void PickColor(int idx)
        {
            using (var dlg = new ColorDialog())
            {
                dlg.FullOpen = true;
                dlg.AllowFullOpen = true;
                dlg.AnyColor = true;
                dlg.Color = colorPicked[idx] ? lineColors[idx] : TextColors()[idx];
                if (dlg.ShowDialog() == DialogResult.OK)
                {
                    lineColors[idx] = dlg.Color;
                    colorPicked[idx] = true;
                    SaveSettings();
                    Render();
                }
            }
        }

        void BuildTray()
        {
            var menu = new ContextMenuStrip();

            // --- позиция на экране (8 вариантов) ---
            var posMenu = new ToolStripMenuItem("Позиция");
            cornerItems = new ToolStripMenuItem[8];
            for (int i = 0; i < 8; i++)
            {
                int c = i;
                var item = new ToolStripMenuItem(titles[i]);
                item.Click += delegate { ApplyCorner(c); SaveSettings(); };
                cornerItems[i] = item;
                posMenu.DropDownItems.Add(item);
            }
            menu.Items.Add(posMenu);

            // --- раскладка: в столбик / в строку ---
            var layMenu = new ToolStripMenuItem("Раскладка");
            layoutItems = new ToolStripMenuItem[2];
            for (int i = 0; i < 2; i++)
            {
                int l = i;
                var item = new ToolStripMenuItem(layoutNames[i]);
                item.Click += delegate { SetLayout(l); };
                layoutItems[i] = item;
                layMenu.DropDownItems.Add(item);
            }
            menu.Items.Add(layMenu);

            menu.Items.Add(new ToolStripSeparator());

            var sizeMenu = new ToolStripMenuItem("Размер");
            scaleItems = new ToolStripMenuItem[4];
            for (int i = 0; i < 4; i++)
            {
                int s = i;
                var item = new ToolStripMenuItem(scaleNames[i]);
                item.Click += delegate { scaleIdx = s; SaveSettings(); UpdateScale(); };
                scaleItems[i] = item;
                sizeMenu.DropDownItems.Add(item);
            }
            menu.Items.Add(sizeMenu);

            var fontMenu = new ToolStripMenuItem("Шрифт");
            fontItems = new ToolStripMenuItem[fontNames.Length];
            for (int i = 0; i < fontNames.Length; i++)
            {
                string fname = fontNames[i];
                if (!FontExists(fname)) continue;      // skip missing fonts
                var item = new ToolStripMenuItem(fname);
                item.Font = new Font(fname, 9f, FontStyle.Bold);
                item.Click += delegate
                {
                    fontName = fname;
                    SaveSettings();
                    UpdateScale();
                };
                fontItems[i] = item;
                fontMenu.DropDownItems.Add(item);
            }
            menu.Items.Add(fontMenu);

            var styleMenu = new ToolStripMenuItem("Стиль");
            styleItems = new ToolStripMenuItem[5];
            for (int i = 0; i < 5; i++)
            {
                int s = i;
                var item = new ToolStripMenuItem(styleNames[i]);
                item.Click += delegate { SetStyle(s); };
                styleItems[i] = item;
                styleMenu.DropDownItems.Add(item);
            }
            menu.Items.Add(styleMenu);

            // --- видимость строк ---
            var lineMenu = new ToolStripMenuItem("Строки");
            lineItems = new ToolStripMenuItem[4];
            for (int i = 0; i < 4; i++)
            {
                int idx = i;
                var item = new ToolStripMenuItem(lineNames[i]);
                item.Checked = showLine[i];
                item.Click += delegate
                {
                    showLine[idx] = !showLine[idx];
                    if (!AnyLine()) showLine[idx] = true;   // never hide the last one
                    lineItems[idx].Checked = showLine[idx];
                    SaveSettings();
                    UpdateScale();
                };
                lineItems[i] = item;
                lineMenu.DropDownItems.Add(item);
            }
            menu.Items.Add(lineMenu);

            // --- цвет каждой строки ---
            var colorMenu = new ToolStripMenuItem("Цвет");
            colorItems = new ToolStripMenuItem[4];
            for (int i = 0; i < 4; i++)
            {
                int idx = i;
                var item = new ToolStripMenuItem(lineNames[i]);
                item.Click += delegate { PickColor(idx); };
                colorItems[i] = item;
                colorMenu.DropDownItems.Add(item);
            }
            var reset = new ToolStripMenuItem("Сбросить (по стилю)");
            reset.Click += delegate
            {
                for (int i = 0; i < 4; i++) colorPicked[i] = false;
                SaveSettings();
                Render();
            };
            colorMenu.DropDownItems.Add(new ToolStripSeparator());
            colorMenu.DropDownItems.Add(reset);
            menu.Items.Add(colorMenu);

            menu.Items.Add(new ToolStripSeparator());
            var exit = new ToolStripMenuItem("Выход");
            exit.Click += delegate { Close(); };
            menu.Items.Add(exit);

            tray = new NotifyIcon();
            tray.Icon = AppIcon();
            tray.Text = "FRAMEX";
            tray.ContextMenuStrip = menu;
            tray.Visible = true;

            Icon = AppIcon();       // иконка окна (Alt-Tab)
        }

        // иконка из ресурсов самого exe (вшита через /win32icon)
        static Icon appIcon;
        static Icon AppIcon()
        {
            if (appIcon == null)
            {
                try
                {
                    appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                }
                catch (Exception) { }
                if (appIcon == null) appIcon = SystemIcons.Application;
            }
            return appIcon;
        }

        void ApplyCorner(int c)
        {
            corner = c;
            Place();
            for (int i = 0; i < cornerItems.Length; i++)
                cornerItems[i].Checked = (i == c);
            Render();
        }

        // только переставляет панель по выбранной позиции (без отрисовки)
        void Place()
        {
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            int m = 12;
            int cx = wa.Left + (wa.Width - Width) / 2;
            int cy = wa.Top + (wa.Height - Height) / 2;
            switch (corner)
            {
                case 0: Location = new Point(wa.Left + m, wa.Top + m); break;            // верх-лево
                case 1: Location = new Point(wa.Right - Width - m, wa.Top + m); break;    // верх-право
                case 2: Location = new Point(wa.Left + m, wa.Bottom - Height - m); break; // низ-лево
                case 3: Location = new Point(wa.Right - Width - m, wa.Bottom - Height - m); break; // низ-право
                case 4: Location = new Point(cx, wa.Top + m); break;                      // сверху-центр
                case 5: Location = new Point(cx, wa.Bottom - Height - m); break;          // снизу-центр
                case 6: Location = new Point(wa.Left + m, cy); break;                     // слева-центр
                default: Location = new Point(wa.Right - Width - m, cy); break;           // справа-центр
            }
        }

        void SetLayout(int l)
        {
            horizontal = (l != 0);
            SaveSettings();
            for (int i = 0; i < layoutItems.Length; i++)
                layoutItems[i].Checked = (i == (horizontal ? 1 : 0));
            UpdateScale();      // size differs completely between layouts
        }

        void OnTick(object sender, EventArgs e)
        {
            double fps = RtssFps.Read();
            sFps = fps >= 0 ? string.Format("{0:0}", fps) : "--";

            bool ok;
            sGpu = GpuNvml.Read(out ok);
            // no NVML (AMD / Intel card) -> read GPU from LibreHardwareMonitor
            if (!ok) sGpu = CpuTemp.GpuText(out ok);
            sCpu = string.Format("{0:0}%", Math.Round(SystemMetrics.CpuPercent()));
            string t = CpuTemp.Read();
            if (t != "--") sCpu += "  " + t;
            sRam = SystemMetrics.RamText(out ok);

            Render();
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            Render();               // first frame right after handle creation
        }

        // ---------------- layered (alpha) rendering ----------------
        void Render()
        {
            if (!IsHandleCreated) return;

            // подгонка размера под РЕАЛЬНЫЕ строки — иначе справа пустое поле
            // (размер считался по «максимальным» строкам вроде "FPS 8888")
            string[] txt = { "FPS  " + sFps, "GPU  " + sGpu, "CPU  " + sCpu, "RAM  " + sRam };
            // в строку подпись вплотную к значению (один пробел)
            string[] txtH = { lineNames[0] + " " + sFps, lineNames[1] + " " + sGpu,
                              lineNames[2] + " " + sCpu, lineNames[3] + " " + sRam };
            using (var m = new Bitmap(1, 1))
            using (var mg = Graphics.FromImage(m))
            {
                int nw, nh;
                if (horizontal)
                {
                    float sum = 0f;
                    int cnt = 0;
                    for (int i = 0; i < 4; i++)
                    {
                        if (!showLine[i]) continue;
                        sum += (float)Math.Ceiling(mg.MeasureString(txtH[i], font).Width);
                        cnt++;
                    }
                    if (cnt == 0) { sum = 60f; cnt = 1; }
                    float bw = (float)Math.Ceiling(mg.MeasureString(BrandText, font).Width);
                    nw = (int)Math.Ceiling(sum + bw + gapH * cnt) + 2 * padX;
                    nh = (int)Math.Ceiling(mg.MeasureString("FPS  8888", font).Height) + 16;
                }
                else
                {
                    float mw = 0f;
                    int n = 0;
                    for (int i = 0; i < 4; i++)
                    {
                        if (!showLine[i]) continue;
                        n++;
                        float tw = (float)Math.Ceiling(mg.MeasureString(txt[i], font).Width);
                        if (tw > mw) mw = tw;
                    }
                    if (n == 0) n = 1;
                    float bw = (float)Math.Ceiling(mg.MeasureString(BrandText, font).Width);
                    if (bw > mw) mw = bw;
                    float lhPx = font.GetHeight(mg);
                    nw = (int)Math.Ceiling(mw) + 22;
                    nh = (int)Math.Ceiling(padT + n * lhPx + (n - 1) * gapV +
                         brandGap + lhPx + padB);
                }
                nw = Math.Max(nw, 110);
                nh = Math.Max(nh, 34);
                if (nw != Width || nh != Height)
                {
                    Size = new Size(nw, nh);
                    Place();        // переставить, если панель якорная (право/низ)
                }
            }

            int w = Width, h = Height;
            if (w < 4 || h < 4) return;

            // PArgb = premultiplied alpha: what UpdateLayeredWindow expects
            var bits = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            try
            {
                using (var g = Graphics.FromImage(bits))
                {
                    g.Clear(Color.Transparent);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

                    int r = Math.Max(6, font.Height / 3);
                    var panel = new Rectangle(0, 0, w - 1, h - 1);

                    switch (styleIdx)
                    {
                        case 1:     // Без фона: только текст + мягкая тень
                            break;

                        case 2:     // Стекло: светлая полупрозрачная панель
                            using (var path = RoundRect(panel, r))
                            using (var bg = new SolidBrush(Color.FromArgb(195, 238, 240, 244)))
                                g.FillPath(bg, path);
                            using (var path = RoundRect(panel, r))
                            using (var pen = new Pen(Color.FromArgb(120, 255, 255, 255), 1f))
                                g.DrawPath(pen, path);
                            break;

                        case 3:     // Неон: тёмная панель + светящаяся рамка
                            using (var path = RoundRect(panel, r))
                            using (var bg = new SolidBrush(Color.FromArgb(185, 8, 8, 12)))
                                g.FillPath(bg, path);
                            using (var path = RoundRect(panel, r))
                            using (var pen = new Pen(Color.FromArgb(230, 0, 255, 220), 2f))
                                g.DrawPath(pen, path);
                            break;

                        case 4:     // Классика: плотный чёрный прямоугольник
                            using (var bg = new SolidBrush(Color.FromArgb(255, 0, 0, 0)))
                                g.FillRectangle(bg, 0, 0, w, h);
                            using (var pen = new Pen(Color.FromArgb(255, 90, 90, 90), 1f))
                                g.DrawRectangle(pen, 0, 0, w - 2, h - 2);
                            break;

                        default:    // default: мягкое тёмное стекло со скруглением
                            using (var path = RoundRect(panel, r))
                            using (var bg = new SolidBrush(Color.FromArgb(150, 12, 12, 16)))
                                g.FillPath(bg, path);
                            break;
                    }

                    bool shadow = (styleIdx == 1);   // Без фона — читаемость на любом фоне

                    float lh = font.GetHeight(g);

                    if (horizontal)
                    {
                        // в строку: подпись прилипла к значению
                        float y = (h - lh) / 2f;
                        float x = padX;
                        for (int i = 0; i < 4; i++)
                        {
                            if (!showLine[i]) continue;
                            DrawText(g, txtH[i], x, y, LineColor(i), shadow);
                            x += g.MeasureString(txtH[i], font).Width + gapH;
                        }
                        DrawText(g, BrandText, x, y, BrandColor(), shadow);
                    }
                    else
                    {
                        float y = padT;
                        for (int i = 0; i < 4; i++)
                        {
                            if (!showLine[i]) continue;
                            DrawText(g, txt[i], padX, y, LineColor(i), shadow);
                            y += lh + gapV;
                        }
                        // FRAMEX сразу под последней строкой
                        DrawText(g, BrandText, padX, y - gapV + brandGap, BrandColor(), shadow);
                    }
                }
                Present(bits, w, h);
            }
            finally { bits.Dispose(); }
        }

        Color[] TextColors()
        {
            switch (styleIdx)
            {
                case 2: return colGlass;
                case 4: return colClassic;
                default: return colDefault;
            }
        }

        static GraphicsPath RoundRect(Rectangle rc, int r)
        {
            var p = new GraphicsPath();
            int d = r * 2;
            p.AddArc(rc.X, rc.Y, d, d, 180, 90);
            p.AddArc(rc.Right - d, rc.Y, d, d, 270, 90);
            p.AddArc(rc.Right - d, rc.Bottom - d, d, d, 0, 90);
            p.AddArc(rc.X, rc.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        void DrawText(Graphics g, string text, float x, float y, Color c, bool shadow)
        {
            if (shadow)
            {
                // soft dark halo so text stays readable on any wallpaper
                using (var b = new SolidBrush(Color.FromArgb(190, 0, 0, 0)))
                    g.DrawString(text, font, b, x + 1f, y + 1f);
                using (var b = new SolidBrush(Color.FromArgb(140, 0, 0, 0)))
                    g.DrawString(text, font, b, x - 1f, y + 1f);
            }
            using (var b = new SolidBrush(c))
                g.DrawString(text, font, b, x, y);
        }

        void Present(Bitmap src, int w, int h)
        {
            IntPtr screenDc = GetDC(IntPtr.Zero);
            IntPtr memDc = CreateCompatibleDC(screenDc);
            IntPtr hBitmap = IntPtr.Zero, oldDc = IntPtr.Zero;
            try
            {
                var bmi = new BITMAPINFOHEADER();
                bmi.biSize = (uint)Marshal.SizeOf(typeof(BITMAPINFOHEADER));
                bmi.biWidth = w;
                bmi.biHeight = -h;          // top-down
                bmi.biPlanes = 1;
                bmi.biBitCount = 32;
                bmi.biCompression = 0;      // BI_RGB

                IntPtr bits;
                hBitmap = CreateDIBSection(screenDc, ref bmi, 0, out bits, IntPtr.Zero, 0);
                if (hBitmap == IntPtr.Zero) return;

                // copy pixels (32bpp ARGB -> DIB)
                var bd = src.LockBits(new Rectangle(0, 0, w, h),
                    ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
                try
                {
                    int row = w * 4;
                    byte[] buf = new byte[row];
                    for (int y = 0; y < h; y++)
                    {
                        Marshal.Copy(new IntPtr(bd.Scan0.ToInt64() + y * bd.Stride), buf, 0, row);
                        Marshal.Copy(buf, 0, new IntPtr(bits.ToInt64() + y * row), row);
                    }
                }
                finally { src.UnlockBits(bd); }

                oldDc = SelectObject(memDc, hBitmap);

                var ptDst = new POINT { X = Left, Y = Top };
                var ptSrc = new POINT { X = 0, Y = 0 };
                var size = new SIZE { cx = w, cy = h };
                var blend = new BLENDFUNCTION
                {
                    BlendOp = 0,                 // AC_SRC_OVER
                    BlendFlags = 0,
                    SourceConstantAlpha = 255,
                    AlphaFormat = 1              // AC_SRC_ALPHA
                };
                UpdateLayeredWindow(Handle, screenDc, ref ptDst, ref size,
                    memDc, ref ptSrc, 0, ref blend, 2);   // ULW_ALPHA
            }
            finally
            {
                if (oldDc != IntPtr.Zero) SelectObject(memDc, oldDc);
                if (hBitmap != IntPtr.Zero) DeleteObject(hBitmap);
                DeleteDC(memDc);
                ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (timer != null) timer.Dispose();
                if (tray != null) { tray.Visible = false; tray.Dispose(); }
                if (font != null) font.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
