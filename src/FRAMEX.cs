using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace Framex
{
    static class Program
    {
        internal static bool OpenSettings;   // временный ключ --settings (проверка окна)

        [STAThread]
        static void Main(string[] argv)
        {
            if (argv != null)
                foreach (string a in argv)
                    if (a == "--settings") OpenSettings = true;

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
        static volatile string gpuName = "";     // имя видеокарты (любого вендора)

        // имя GPU для диагностики ("AMD Radeon RX 580" и т.п.)
        public static string GpuName { get { return gpuName; } }
        // датчики уже стартовали?
        public static bool Ready { get { return ready; } }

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

                            // автоопределение видеокарты: NVIDIA / AMD / Intel
                            if (isGpu && gpuName.Length == 0)
                                gpuName = hw.Name;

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

        // статус для меню «Диагностика»: RTSS-память доступна?
        public static string StatusText()
        {
            foreach (string n in names)
            {
                IntPtr map = OpenFileMapping(FILE_MAP_READ, false, n);
                if (map != IntPtr.Zero)
                {
                    CloseHandle(map);
                    return "найден — пассивный фолбэк (FRAMEX его не запускает)";
                }
            }
            return "не найден — не нужен, FPS считает PresentMon";
        }

        // returns FPS; -1 only if we never saw a single value yet
        public static double Read()
        {
            double fps = ReadRaw();
            if (fps >= 0) { lastFps = fps; return fps; }
            return lastFps;      // keep the last known value, line never goes empty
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
            if (map == IntPtr.Zero) return -1;   // RTSS не запущен — не трогаем его, это просто запасной источник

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
    // FPS via PresentMon (Intel) — считает кадры сам, RTSS не нужен
    // ------------------------------------------------------------------
    static class PresentMonFps
    {
        static Process proc;
        static Thread reader;
        static readonly object sync = new object();
        static readonly Dictionary<uint, List<double>> samples = new Dictionary<uint, List<double>>();
        static int idxPid = -1;
        static int idxTime = -1;
        static int idxMode = -1;
        static int idxPlat = -1;
        static readonly System.Collections.Generic.Dictionary<uint, string> seenMode =
            new System.Collections.Generic.Dictionary<uint, string>();
        static double lastFps = -1;
        static string lastMode;
        static DateTime lastStart = DateTime.MinValue;
        static int logLines;
        static int readCount;

        // строка статуса для меню «Диагностика»
        public static string StatusText()
        {
            try
            {
                if (proc != null && !proc.HasExited)
                    return "запущен (pid " + proc.Id + ", кадров: " + readCount + ")";
            }
            catch (Exception) { }
            return "не запущен — перезапустится автоматически";
        }

        // последний увиденный режим вывода игры
        public static string LastMode
        {
            get { lock (sync) { return lastMode; } }
        }

        public static void Log(string msg)
        {
            try
            {
                string f = System.IO.Path.Combine(
                    System.IO.Path.GetTempPath(), "framex_pm.log");
                System.IO.File.AppendAllText(f,
                    DateTime.Now.ToString("HH:mm:ss") + " " + msg + "\r\n");
            }
            catch (Exception) { }
        }

        // PresentMon.exe лежит в presentmon\ рядом с программой
        static string FindExe()
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            string[] cands = {
                System.IO.Path.Combine(dir, @"presentmon\PresentMon.exe"),
                System.IO.Path.Combine(dir, "PresentMon.exe")
            };
            foreach (string c in cands)
                if (System.IO.File.Exists(c)) return c;
            return null;
        }

        public static void Start()
        {
            if (proc != null && !proc.HasExited) return;
            string exe = FindExe();
            if (exe == null) return;
            lastStart = DateTime.UtcNow;
            // осиротевший PresentMon от прошлого запуска мешает новому —
            // убиваем своих (только из нашей папки) перед стартом
            try
            {
                foreach (Process stale in Process.GetProcessesByName("PresentMon"))
                {
                    try
                    {
                        if (stale.Id != Process.GetCurrentProcess().Id &&
                            string.Equals(stale.MainModule.FileName, exe,
                                StringComparison.OrdinalIgnoreCase))
                            stale.Kill();
                    }
                    catch (Exception) { }
                }
            }
            catch (Exception) { }
            try
            {
                var psi = new ProcessStartInfo(exe,
                    "--output_stdout --no_console_stats --stop_existing_session");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                proc = Process.Start(psi);
                Log("start child pid=" + proc.Id);

                reader = new Thread(ReadLoop);
                reader.IsBackground = true;
                reader.Start();

                // отдельный поток жрёт stderr, иначе процесс может заблокироваться
                Thread err = new Thread(delegate()
                {
                    try { while (proc != null && !proc.HasExited) proc.StandardError.ReadLine(); }
                    catch (Exception) { }
                });
                err.IsBackground = true;
                err.Start();
            }
            catch (Exception e) { Log("start EX: " + e.Message); proc = null; }
        }

        public static void Stop()
        {
            try
            {
                if (proc != null && !proc.HasExited) proc.Kill();
            }
            catch (Exception) { }
            // убитый процесс оставляет ETW-сессию-сироту — она мешает
            // следующим запускам PresentMon, гасим её явно
            try
            {
                string exe = FindExe();
                if (exe != null)
                {
                    var p = Process.Start(new ProcessStartInfo(exe,
                        "--terminate_existing_session --no_console_stats"));
                    p.WaitForExit(4000);
                }
            }
            catch (Exception) { }
        }

        static void ReadLoop()
        {
            try
            {
                StreamReader rd = proc.StandardOutput;
                string line;
                while ((line = rd.ReadLine()) != null)
                {
                    if (line.Length == 0) continue;
                    if (line.StartsWith("Application,"))
                    {
                        // заголовок CSV — запоминаем номера нужных колонок
                        string[] h = line.Split(',');
                        lock (sync)
                        {
                            idxPid = idxTime = idxMode = idxPlat = -1;
                            for (int i = 0; i < h.Length; i++)
                            {
                                string n = h[i].Trim();
                                if (n == "ProcessID") idxPid = i;
                                else if (n == "TimeInMs") idxTime = i;
                                else if (n == "PresentMode") idxMode = i;
                                else if (n == "Platform") idxPlat = i;
                            }
                        }
                        Log("header idxPid=" + idxPid + " idxTime=" + idxTime +
                            " idxMode=" + idxMode + " idxPlat=" + idxPlat);
                        continue;
                    }
                    logLines++;
                    if (logLines % 200 == 0) Log("lines=" + logLines);
                    Parse(line);
                }
                Log("EOF lines=" + logLines);
            }
            catch (Exception e) { Log("read EX: " + e.Message + " lines=" + logLines); }
            lock (sync) { proc = null; }   // поток умер — Read() перезапустит
        }

        static void Parse(string line)
        {
            int p, t;
            lock (sync)
            {
                if (idxPid < 0 || idxTime < 0) return;
                p = idxPid; t = idxTime;
            }
            string[] f = line.Split(',');
            if (f.Length <= Math.Max(p, t)) return;
            int pid;
            double ms;
            if (!int.TryParse(f[p], out pid)) return;
            // CSV — всегда точка как разделитель (invariant), иначе
            // на ru-RU локали TryParse молча проваливается
            if (!double.TryParse(f[t], System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out ms)) return;

            lock (sync)
            {
                List<double> l;
                if (!samples.TryGetValue((uint)pid, out l))
                {
                    l = new List<double>();
                    samples[(uint)pid] = l;
                }
                l.Add(ms);
                // держим только последние 3 секунды кадров
                while (l.Count > 0 && ms - l[0] > 3000) l.RemoveAt(0);

                // режим вывода (Exclusive/Flip/Composed) — логируем при смене
                if (idxMode >= 0 && f.Length > idxMode)
                {
                    string key = idxPlat >= 0 && f.Length > idxPlat
                        ? f[idxPlat].Trim() + " / " + f[idxMode].Trim()
                        : f[idxMode].Trim();
                    string old;
                    if (!seenMode.TryGetValue((uint)pid, out old) || old != key)
                    {
                        seenMode[(uint)pid] = key;
                        lastMode = key;
                        Log("present pid=" + pid + " " + key);
                    }
                }
            }
        }

        // fps одного процесса: среднее между последними кадрами
        static double FpsOf(uint pid)
        {
            lock (sync)
            {
                List<double> l;
                if (!samples.TryGetValue(pid, out l) || l.Count < 4) return -1;
                int n = Math.Min(l.Count - 1, 20);
                double sum = 0;
                for (int i = l.Count - n; i < l.Count; i++) sum += l[i] - l[i - 1];
                double avg = sum / n;
                if (avg <= 0.01) return -1;
                double v = 1000.0 / avg;
                if (v < 0 || v > 10000) return -1;
                return v;
            }
        }

        // FG-окно → pid; если у него нет кадров — держим последнее значение
        public static double Read()
        {
            uint fgPid = 0;
            IntPtr fg = GetForegroundWindow();
            if (fg != IntPtr.Zero) GetWindowThreadProcessId(fg, out fgPid);
            return Read(fgPid);
        }

        [DllImport("user32.dll")]
        static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

        public static double Read(uint fgPid)
        {
            // PresentMon упал/не был найден — пробуем снова раз в 10 секунд
            if ((proc == null || proc.HasExited) &&
                (DateTime.UtcNow - lastStart).TotalSeconds > 10)
                Start();

            double result = lastFps;
            if (fgPid != 0)
            {
                double v = FpsOf(fgPid);
                if (v >= 0) { lastFps = v; result = v; }
            }
            readCount++;
            if (readCount % 10 == 0)
                Log("read fg=" + fgPid + " fps=" + result.ToString("0.0"));
            return result;
        }
    }

    // ------------------------------------------------------------------
    // Подсказка: приложение заняло весь экран — оверлей может быть не виден
    // (эксклюзивный fullscreen не композится Windows, помогает borderless)
    // ------------------------------------------------------------------
    static class FsHint
    {
        [DllImport("user32.dll")]
        static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")]
        static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll", EntryPoint = "GetWindowLong")]
        static extern int GetWindowLong32(IntPtr h, int idx);
        [DllImport("user32.dll")]
        static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);

        const int GWL_STYLE = -16;
        const int WS_CAPTION = 0x00C00000;
        const uint PW_RENDERFULLCONTENT = 2;

        [StructLayout(LayoutKind.Sequential)]
        struct RECT { public int Left, Top, Right, Bottom; }

        static readonly List<uint> done = new List<uint>();
        static DateTime last = DateTime.MinValue;

        public static void Check(NotifyIcon tray)
        {
            if (tray == null) return;
            if ((DateTime.UtcNow - last).TotalSeconds < 5) return;   // раз в 5 сек
            last = DateTime.UtcNow;
            try
            {
                IntPtr fg = GetForegroundWindow();
                if (fg == IntPtr.Zero) return;
                uint pid = 0;
                GetWindowThreadProcessId(fg, out pid);
                if (pid == 0 || pid == (uint)Process.GetCurrentProcess().Id) return;
                if (done.Contains(pid)) return;                     // уже проверяли

                RECT r;
                if (!GetWindowRect(fg, out r)) return;
                // должно покрывать весь экран (окно от левого-верхнего
                // края до правого-нижнего — с допуском 4px)
                Rectangle sc = Screen.PrimaryScreen.Bounds;
                if (r.Left > sc.Left + 4 || r.Top > sc.Top + 4 ||
                    r.Right < sc.Right - 4 || r.Bottom < sc.Bottom - 4) return;

                // обычное окно с заголовком — не наш случай
                int style = GetWindowLong32(fg, GWL_STYLE);
                if ((style & WS_CAPTION) != 0) return;

                done.Add(pid);

                // DWM рисует окно (borderless) — наш оверлей тоже виден, молчим.
                // Чёрная картинка = окно не композится (эксклюзивный fullscreen)
                if (IsDwmComposited(fg))
                {
                    PresentMonFps.Log("fs-hint: pid=" + pid +
                        " composited (borderless) -> no balloon");
                    return;
                }

                PresentMonFps.Log("fs-hint: pid=" + pid +
                    " BLACK (exclusive fullscreen) -> balloon");

                string name = "приложение";
                try { name = Process.GetProcessById((int)pid).ProcessName; }
                catch (Exception) { }

                tray.ShowBalloonTip(8000, "FRAMEX",
                    name + " идёт на весь экран. Если панель FRAMEX поверх него не видна — " +
                    "в настройках игры выбери режим «Полноэкранный оконный» (borderless): " +
                    "выглядит как полный экран, но оверлей работает.",
                    ToolTipIcon.Info);
            }
            catch (Exception) { }
        }

        // если у окна есть DWM-поверхность — PrintWindow вернёт не-чёрную картинку
        static bool IsDwmComposited(IntPtr hwnd)
        {
            RECT r;
            if (!GetWindowRect(hwnd, out r)) return false;
            int w = r.Right - r.Left, h = r.Bottom - r.Top;
            if (w < 64 || h < 64) return true;      // мелкое окно — не fullscreen
            try
            {
                using (Bitmap bmp = new Bitmap(w, h))
                {
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        IntPtr dc = g.GetHdc();
                        bool ok = PrintWindow(hwnd, dc, PW_RENDERFULLCONTENT);
                        g.ReleaseHdc(dc);
                        if (!ok) return false;
                    }
                    int stepX = Math.Max(1, w / 32), stepY = Math.Max(1, h / 24);
                    int total = 0, lit = 0;
                    for (int y = stepY / 2; y < h; y += stepY)
                        for (int x = stepX / 2; x < w; x += stepX)
                        {
                            Color c = bmp.GetPixel(x, y);
                            total++;
                            if (c.R > 14 || c.G > 14 || c.B > 14) lit++;
                        }
                    return total > 0 && lit > total / 20;   // есть хоть что-то
                }
            }
            catch (Exception) { return false; }
        }
    }

    // ------------------------------------------------------------------
    // ==================================================================
    //  Тёмная палитра для меню трей (стиль ShareX, перенесено из V2)
    // ==================================================================
    class DarkTable : ProfessionalColorTable
    {
        public static readonly Color Bg = Color.FromArgb(37, 37, 38);
        public static readonly Color Hover = Color.FromArgb(62, 62, 64);
        public static readonly Color Line = Color.FromArgb(63, 63, 70);
        public static readonly Color Acc = Color.FromArgb(0, 120, 215);

        public override Color ToolStripDropDownBackground { get { return Bg; } }
        public override Color ToolStripBorder { get { return Line; } }
        public override Color ToolStripGradientBegin { get { return Bg; } }
        public override Color ToolStripGradientMiddle { get { return Bg; } }
        public override Color ToolStripGradientEnd { get { return Bg; } }

        public override Color ImageMarginGradientBegin { get { return Bg; } }
        public override Color ImageMarginGradientMiddle { get { return Bg; } }
        public override Color ImageMarginGradientEnd { get { return Bg; } }
        public override Color ImageMarginRevealedGradientBegin { get { return Bg; } }
        public override Color ImageMarginRevealedGradientMiddle { get { return Bg; } }
        public override Color ImageMarginRevealedGradientEnd { get { return Bg; } }

        public override Color MenuBorder { get { return Line; } }
        public override Color MenuItemBorder { get { return Line; } }
        public override Color MenuItemSelected { get { return Hover; } }
        public override Color MenuItemSelectedGradientBegin { get { return Hover; } }
        public override Color MenuItemSelectedGradientEnd { get { return Hover; } }
        public override Color MenuItemPressedGradientBegin { get { return Bg; } }
        public override Color MenuItemPressedGradientMiddle { get { return Bg; } }
        public override Color MenuItemPressedGradientEnd { get { return Bg; } }

        public override Color SeparatorDark { get { return Line; } }
        public override Color SeparatorLight { get { return Line; } }

        public override Color CheckBackground { get { return Hover; } }
        public override Color CheckSelectedBackground { get { return Acc; } }
        public override Color CheckPressedBackground { get { return Acc; } }

        public override Color RaftingContainerGradientBegin { get { return Bg; } }
        public override Color RaftingContainerGradientEnd { get { return Bg; } }
        public override Color OverflowButtonGradientBegin { get { return Bg; } }
        public override Color OverflowButtonGradientMiddle { get { return Bg; } }
        public override Color OverflowButtonGradientEnd { get { return Bg; } }
    }

    class DarkRenderer : ToolStripProfessionalRenderer
    {
        public DarkRenderer() : base(new DarkTable()) { }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = Color.White;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using (var b = new SolidBrush(DarkTable.Bg))
                e.Graphics.FillRectangle(b, e.AffectedBounds);
        }

        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
        {
            // без серой полосы слева — фон и так тёмный
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            using (var p = new Pen(DarkTable.Line))
            {
                int w = e.Item.Width, h = e.Item.Height;
                int y = h / 2;
                e.Graphics.DrawLine(p, 14, y, Math.Max(w - 14, 15), y);
            }
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = Color.FromArgb(200, 200, 200);
            base.OnRenderArrow(e);
        }
    }

    // ------------------------------------------------------------------
    //  Информация о ПК для окна настроек (WMI — собирается один раз в фоне)
    // ------------------------------------------------------------------
    static class SysInfo
    {
        static volatile string text;
        static bool building;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        public struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
            public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
            public int dmFields;
            public int dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
            public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
            public short dmLogPixels;
            public int dmBitsPerPel, dmPelsWidth, dmPelsHeight;
            public int dmDisplayFlags, dmDisplayFrequency;
            public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType;
            public int dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
        }

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        static extern bool EnumDisplaySettings(string deviceName, int modeNum, ref DEVMODE devMode);

        const int ENUM_CURRENT_SETTINGS = -1;

        // отчёт; первый вызов стартует фоновый сбор (WMI медленный)
        public static string Text()
        {
            if (text == null && !building)
            {
                building = true;
                var t = new System.Threading.Thread(Build);
                t.IsBackground = true;
                t.Start();
            }
            return text != null ? text : "Загрузка информации о ПК…";
        }

        static void Build()
        {
            try
            {
                var sb = new System.Text.StringBuilder();
                // TextBox — только \r\n, иначе строки слипаются;
                // Consolas моноширинный — метка в 16 символов выравнивает колонку
                const string F = "{0,-16}{1}\r\n";

                try
                {
                    using (var mc = new System.Management.ManagementObjectSearcher(
                        "SELECT Caption, Version, OSArchitecture FROM Win32_OperatingSystem"))
                        foreach (var o in mc.Get())
                        {
                            string cap = ("" + o["Caption"]).Replace("Microsoft ", "").Trim();
                            string ver = "" + o["Version"];
                            int dot = ver.LastIndexOf('.');
                            if (dot >= 0 && dot + 1 < ver.Length) ver = ver.Substring(dot + 1);
                            string arch = ("" + o["OSArchitecture"]).StartsWith("64") ? "x64" : "x86";
                            sb.AppendFormat(F, "ОС:", cap + "  (" + ver + ", " + arch + ")");
                        }
                }
                catch (Exception) { }

                try
                {
                    using (var mc = new System.Management.ManagementObjectSearcher(
                        "SELECT Name, NumberOfCores, NumberOfLogicalProcessors FROM Win32_Processor"))
                        foreach (var o in mc.Get())
                        {
                            string name = ((string)o["Name"]).Trim();
                            // короткая запись, чтобы строка не переносилась
                            sb.AppendFormat(F, "Процессор:",
                                name + "  (" + o["NumberOfCores"] + "C / " +
                                o["NumberOfLogicalProcessors"] + "T)");
                        }
                }
                catch (Exception) { }

                try
                {
                    using (var mc = new System.Management.ManagementObjectSearcher(
                        "SELECT Manufacturer, Product FROM Win32_BaseBoard"))
                        foreach (var o in mc.Get())
                            sb.AppendFormat(F, "Плата:",
                                ("" + o["Manufacturer"]).Trim() + " " +
                                ("" + o["Product"]).Trim());
                }
                catch (Exception) { }

                // видеокарта: WMI первым делом (NVIDIA/AMD/Intel),
                // запасной вариант — имя из LibreHardwareMonitor
                string gpu = "";
                try
                {
                    using (var mc = new System.Management.ManagementObjectSearcher(
                        "SELECT Name FROM Win32_VideoController"))
                        foreach (var o in mc.Get())
                            if (gpu.Length == 0) gpu = ((string)o["Name"]).Trim();
                }
                catch (Exception) { }
                if (gpu.Length == 0) gpu = CpuTemp.GpuName;
                sb.AppendFormat(F, "Видеокарта:", gpu.Length > 0 ? gpu : "—");

                bool ok;
                sb.AppendFormat(F, "Память:", SystemMetrics.RamText(out ok)
                    .Replace("GB", " ГБ"));

                DEVMODE dm = new DEVMODE();
                dm.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE));
                if (EnumDisplaySettings(null, ENUM_CURRENT_SETTINGS, ref dm))
                    sb.AppendFormat(F, "Экран:",
                        dm.dmPelsWidth + "×" + dm.dmPelsHeight +
                        " @ " + dm.dmDisplayFrequency + " Гц");

                text = sb.ToString().TrimEnd();
            }
            catch (Exception e) { text = "Ошибка чтения: " + e.Message; }
        }
    }

    // Overlay window
    // ------------------------------------------------------------------
    class OverlayForm : Form
    {
        const int WS_EX_TRANSPARENT = 0x00000020;
        const int WS_EX_TOOLWINDOW = 0x00000080;
        const int WS_EX_TOPMOST = 0x00000008;
        const int WS_EX_NOACTIVATE = 0x08000000;
        const int WS_EX_LAYERED = 0x00080000;

        // принудительное «поверх всех» — игра тоже может встать в TOPMOST
        // и перекрыть нас (z-order между топмостами решает порядок)
        static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        const uint SWP_NOSIZE = 0x0001;
        const uint SWP_NOMOVE = 0x0002;
        const uint SWP_NOACTIVATE = 0x0010;

        [DllImport("user32.dll")]
        static extern bool SetWindowPos(IntPtr hWnd, IntPtr insertAfter,
            int x, int y, int cx, int cy, uint flags);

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
        bool topmostOn = true;            // «Поверх окон» в трее (галочка)
        int scaleIdx;                     // 0..3
        static bool fpsRtss;              // FPS-режим: false = PresentMon (по умолчанию), true = RTSS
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
        ToolStripMenuItem topItem;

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
                cp.ExStyle |= WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW |
                              WS_EX_NOACTIVATE | WS_EX_LAYERED;
                if (topmostOn) cp.ExStyle |= WS_EX_TOPMOST;
                return cp;
            }
        }

        public OverlayForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            Text = "FRAMEX";
            // no BackColor / TransparencyKey: per-pixel alpha instead

            font = new Font("Consolas", 11f, FontStyle.Bold);

            LoadSettings();
            TopMost = topmostOn;        // из настройки «Поверх окон»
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
            object tm = k.GetValue("topmost");
            object fr = k.GetValue("fpsrtss");
            if (c is int) corner = (int)c;
            if (s is int) scaleIdx = (int)s;
            if (st is int) styleIdx = (int)st;
            if (fn is string && (string)fn != "") fontName = (string)fn;
            if (lay is int) horizontal = ((int)lay != 0);
            if (tm is int) topmostOn = ((int)tm != 0);
            if (fr is int) fpsRtss = ((int)fr != 0);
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

        public static bool FontExists(string name)
        {
            try
            {
                using (var f = new Font(name, 10f))
                    return string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception) { return false; }
        }

        public void SaveSettings()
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
                    k.SetValue("topmost", topmostOn ? 1 : 0, Microsoft.Win32.RegistryValueKind.DWord);
                    k.SetValue("fpsrtss", fpsRtss ? 1 : 0, Microsoft.Win32.RegistryValueKind.DWord);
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

        public void SetStyle(int s)
        {
            if (s < 0 || s > 4) s = 0;
            styleIdx = s;
            SaveSettings();
            for (int i = 0; i < styleItems.Length; i++)
                styleItems[i].Checked = (i == styleIdx);
            Render();
        }

        public void PickColor(int idx)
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
            menu.Renderer = new DarkRenderer();     // тёмное меню (стиль V2)

            // --- открыть окно настроек ---
            var open = new ToolStripMenuItem("Настройки…");
            open.Font = new Font(open.Font, FontStyle.Bold);
            open.Click += delegate { ShowWindow(); };
            menu.Items.Add(open);
            menu.Items.Add(new ToolStripSeparator());

            // --- поверх окон (галочка) ---
            topItem = new ToolStripMenuItem("Поверх окон");
            topItem.Checked = topmostOn;
            topItem.Click += delegate { SetTopmost(!topmostOn); };
            menu.Items.Add(topItem);
            menu.Items.Add(new ToolStripSeparator());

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
            // левый клик по иконке — открыть окно настроек (как в V2)
            tray.MouseClick += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) ShowWindow();
            };

            Icon = AppIcon();       // иконка окна (Alt-Tab)
        }

        // строки статуса — их показывает окно настроек (страница «Диагностика»)
        public static string[] DiagLines()
        {
            var l = new List<string>();
            l.Add("Источник FPS: " + (fpsRtss
                ? "RTSS (RivaTuner)"
                : "PresentMon (по умолчанию)"));
            l.Add("FPS (PresentMon): " +
                (fpsRtss ? "выключен — включён режим RTSS" : PresentMonFps.StatusText()));
            string mode = PresentMonFps.LastMode;
            l.Add("Режим вывода: " + (string.IsNullOrEmpty(mode) ? "ещё не виден" : mode));
            l.Add("Фолбэк RTSS: " + RtssFps.StatusText());

            // GPU: автоопределение вендора — NVIDIA через NVML,
            // AMD/Intel через LibreHardwareMonitor (ADL — тот же драйвер, что у Адреналина)
            bool ok = false;
            string gpu = GpuNvml.Read(out ok);
            string name = CpuTemp.GpuName;
            if (ok)
            {
                l.Add("GPU: " + (name.Length > 0 ? name : "NVIDIA") + " — " + gpu +
                      "   [NVML]");
            }
            else
            {
                gpu = CpuTemp.GpuText(out ok);
                if (ok)
                    l.Add("GPU: " + (name.Length > 0 ? name : "неизвестна") + " — " +
                          gpu + "   [LibreHW/ADL]");
                else if (!CpuTemp.Ready)
                    l.Add("GPU: датчики запускаются…");
                else
                    l.Add("GPU: " + (name.Length > 0 ? name : "данных нет") +
                          " — нет температуры (если AMD: запустите от имени администратора)");
            }

            string cpu = CpuTemp.Read();
            l.Add("CPU: " + (string.IsNullOrEmpty(cpu) || cpu == "--" ? "недоступно" : cpu));
            return l.ToArray();
        }

        // открыть лог в системном редакторе (общий хелпер)
        public static void OpenLog()
        {
            string logFile = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(), "framex_pm.log");
            try
            {
                if (!System.IO.File.Exists(logFile))
                    System.IO.File.WriteAllText(logFile, "");
                System.Diagnostics.Process.Start(logFile);
            }
            catch (Exception e) { MessageBox.Show(e.Message, "FRAMEX"); }
        }

        // иконка из ресурсов самого exe (вшита через /win32icon)
        static Icon appIcon;
        public static Icon AppIcon()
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

        public void ApplyCorner(int c)
        {
            corner = c;
            Place();
            for (int i = 0; i < cornerItems.Length; i++)
                cornerItems[i].Checked = (i == c);
            Render();
        }

        // ============ API для окна настроек (MainWindow) ============

        MainWindow win;

        // открыть окно настроек (или поднять, если уже открыто)
        public void ShowWindow()
        {
            if (win == null || win.IsDisposed)
                win = new MainWindow(this);
            if (win.WindowState == FormWindowState.Minimized)
                win.WindowState = FormWindowState.Normal;
            win.Show();
            win.BringToFront();
            win.Activate();
            win.RefreshUi();
        }

        public static string[] PosTitles() { return titles; }
        public static string[] FontNames() { return fontNames; }

        public void SetScaleIdx(int s)
        {
            if (s < 0 || s > 3) return;
            scaleIdx = s;
            SaveSettings();
            UpdateScale();
        }

        public void SetFontName(string name)
        {
            if (!FontExists(name)) return;
            fontName = name;
            SaveSettings();
            UpdateScale();
        }

        // включить/выключить строку (нельзя выключить все сразу)
        public void SetLine(int i, bool on)
        {
            if (i < 0 || i > 3) return;
            showLine[i] = on;
            if (!AnyLine()) showLine[i] = true;
            SaveSettings();
            UpdateScale();
        }

        // режим FPS: false = PresentMon (по умолчанию), true = RTSS (RivaTuner)
        public void SetFpsRtss(bool on)
        {
            fpsRtss = on;
            SaveSettings();
            if (on)
            {
                PresentMonFps.Stop();   // не держим ETW-сессию зря
                EnsureRtss();           // RTSS нужен — запускаем ТОЛЬКО в этот момент
            }
            else
            {
                PresentMonFps.Start();  // возврат к PresentMon (RTSS не трогаем)
            }
        }

        public bool CfgFpsRtss() { return fpsRtss; }

        // RivaTuner запускается строго по галке «Режим RTSS» — никогда сам по себе
        static void EnsureRtss()
        {
            try
            {
                foreach (Process p in Process.GetProcessesByName("RTSS"))
                {
                    p.Dispose();
                    PresentMonFps.Log("rtss mode: RTSS уже запущен");
                    return;
                }
                string[] cands = {
                    Environment.ExpandEnvironmentVariables(@"%ProgramFiles(x86)%\RTSS\RTSS.exe"),
                    Environment.ExpandEnvironmentVariables(@"%ProgramFiles%\RTSS\RTSS.exe"),
                    @"C:\Program Files (x86)\RTSS\RTSS.exe"
                };
                foreach (string c in cands)
                {
                    if (!System.IO.File.Exists(c)) continue;
                    Process.Start(c);
                    PresentMonFps.Log("rtss mode: RTSS запущен (" + c + ")");
                    return;
                }
                PresentMonFps.Log("rtss mode: RTSS.exe не найден — установите RivaTuner");
            }
            catch (Exception e) { PresentMonFps.Log("rtss mode: launch EX " + e.Message); }
        }

        public void ResetColors()
        {
            for (int i = 0; i < 4; i++) colorPicked[i] = false;
            SaveSettings();
            Render();
        }

        // строка живых показаний для окна
        public string StatusLine()
        {
            return "FPS " + sFps + "   GPU " + sGpu + "   CPU " + sCpu + "   RAM " + sRam;
        }

        // ---- чтение текущих настроек окном ----
        public int CfgCorner() { return corner; }
        public int CfgScale() { return scaleIdx; }
        public int CfgStyle() { return styleIdx; }
        public string CfgFont() { return fontName; }
        public bool CfgHorizontal() { return horizontal; }
        public bool CfgLine(int i) { return showLine[i]; }
        public bool CfgColorPicked(int i) { return colorPicked[i]; }
        public Color CfgLineColor(int i) { return lineColors[i]; }
        public Color CfgTextColor(int i) { return LineColor(i); }

        // «Поверх окон» в трее: снять/поставить галочку
        void SetTopmost(bool on)
        {
            topmostOn = on;
            TopMost = on;                    // снимает/ставляет WS_EX_TOPMOST
            if (topItem != null) topItem.Checked = on;
            SaveSettings();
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

        public void SetLayout(int l)
        {
            horizontal = (l != 0);
            SaveSettings();
            for (int i = 0; i < layoutItems.Length; i++)
                layoutItems[i].Checked = (i == (horizontal ? 1 : 0));
            UpdateScale();      // size differs completely between layouts
        }

        void OnTick(object sender, EventArgs e)
        {
            // источник FPS: PresentMon (по умолчанию) или RTSS — по настройке
            double fps;
            if (fpsRtss)
            {
                fps = RtssFps.Read();               // явный режим RTSS
            }
            else
            {
                fps = PresentMonFps.Read();
                if (fps < 0) fps = RtssFps.Read();  // пассивный фолбэк
            }
            sFps = fps >= 0 ? string.Format("{0:0}", fps) : "--";

            bool ok;
            sGpu = GpuNvml.Read(out ok);
            // no NVML (AMD / Intel card) -> read GPU from LibreHardwareMonitor
            if (!ok) sGpu = CpuTemp.GpuText(out ok);
            sCpu = string.Format("{0:0}%", Math.Round(SystemMetrics.CpuPercent()));
            string t = CpuTemp.Read();
            if (t != "--") sCpu += "  " + t;
            sRam = SystemMetrics.RamText(out ok);

            // игра в TOPMOST? поднимаем себя снова — иначе можем быть перекрыты
            if (topmostOn && IsHandleCreated)
                SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0,
                    SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);

            FsHint.Check(tray);     // fullscreen-подсказка в трее

            Render();
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            if (fpsRtss) EnsureRtss();          // режим RTSS сохранён — поднимаем RTSS
            else PresentMonFps.Start();         // кадровый источник FPS (без RTSS)
            Render();               // first frame right after handle creation
            if (Program.OpenSettings)
            {
                Program.OpenSettings = false;
                BeginInvoke(new MethodInvoker(ShowWindow));
            }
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
                PresentMonFps.Stop();
                if (timer != null) timer.Dispose();
                if (tray != null) { tray.Visible = false; tray.Dispose(); }
                if (font != null) font.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
