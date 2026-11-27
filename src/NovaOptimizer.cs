// Nova Optimizer - native Windows app (C# 5 / .NET Framework 4.x, WinForms, custom painted).
// Applies the tweaks in catalog.json through engine.ps1. No server, no browser.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Nova Optimizer")]
[assembly: AssemblyProduct("Nova Optimizer")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace Nova
{
    static class Program
    {
        public static readonly string AppDir = AppDomain.CurrentDomain.BaseDirectory;
        public static readonly string DataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "NovaOptimizer");

        [STAThread]
        static void Main(string[] args)
        {
            Directory.CreateDirectory(DataDir);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
#if DEVTEST
            if (args.Length >= 2 && args[0] == "--render") { Ui.RenderToFile(args[1], args.Length > 2 ? args[2] : "home"); return; }
#endif
            Application.Run(new MainForm());
        }
    }

    // ───────────────────────── Theme ─────────────────────────
    static class C
    {
        static Color H(string h) { return Color.FromArgb(Convert.ToInt32(h.Substring(0, 2), 16), Convert.ToInt32(h.Substring(2, 2), 16), Convert.ToInt32(h.Substring(4, 2), 16)); }
        public static readonly Color Bg = H("0b1019"), Bg2 = H("0f1522"), Side = H("0d121c"), Card = H("161c28"), CardHi = H("1c2332"),
            Line = H("252d3d"), Line2 = H("343e52"), Text = H("e6eaf2"), Muted = H("8a93a6"), Dim = H("5d6679"), Accent = H("6b7cff"),
            Accent2 = H("4c5de8"), Green = H("3ecf8e"), Amber = H("e7b04a"), Orange = H("f0884a"), Red = H("ef5b5b"), Soft = H("aab4ff"),
            Ring = H("46506a");
        public static Color A(Color c, int a) { return Color.FromArgb(a, c); }
        public static Color Hex(string h) { return H(h); }
    }

    // ───────────────────────── Model ─────────────────────────
    class PageDef { public string Id, Title, Sub, Icon; }
    class Tweak
    {
        public string Id, Page, Section, Title, Desc, Risk, Kind, Group, Confirm;
        public bool Rec, Warn, Reboot;
        public object Actions;
        public bool IsAction { get { return Kind == "action"; } }
        public bool IsRisky { get { return Risk == "high" || Risk == "crit" || Warn || Confirm != null; } }
    }

    static class Catalog
    {
        public static List<PageDef> Pages = new List<PageDef>();
        public static List<Tweak> Tweaks = new List<Tweak>();
        static string S(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) && v != null ? v.ToString() : null; }
        static bool B(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) && v is bool && (bool)v; }
        public static void Load()
        {
            var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            var root = (Dictionary<string, object>)js.DeserializeObject(File.ReadAllText(Path.Combine(Program.AppDir, "catalog.json"), Encoding.UTF8));
            foreach (Dictionary<string, object> p in (object[])root["pages"])
                Pages.Add(new PageDef { Id = S(p, "id"), Title = S(p, "title"), Sub = S(p, "sub"), Icon = S(p, "icon") });
            foreach (Dictionary<string, object> t in (object[])root["tweaks"])
                Tweaks.Add(new Tweak
                {
                    Id = S(t, "id"), Page = S(t, "page"), Section = S(t, "section"), Title = S(t, "title"), Desc = S(t, "desc"),
                    Risk = S(t, "risk") ?? "low", Kind = S(t, "kind") ?? "toggle", Group = S(t, "group"), Confirm = S(t, "confirm"),
                    Rec = B(t, "rec"), Warn = B(t, "warn"), Reboot = B(t, "reboot"), Actions = t["actions"]
                });
        }
    }

    // ───────────────────────── Engine bridge ─────────────────────────
    class Result { public string Id; public bool Ok, Skipped; public string Message; public string Errors; }

    static class Engine
    {
        static readonly JavaScriptSerializer Js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        static string PsExe { get { return Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"); } }

        public static string RunPs(string args)
        {
            var psi = new ProcessStartInfo(PsExe, "-NoProfile -NonInteractive -ExecutionPolicy Bypass " + args)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8
            };
            using (var p = Process.Start(psi))
            {
                p.ErrorDataReceived += delegate { };
                p.BeginErrorReadLine();
                string o = p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                return o;
            }
        }
        public static string RunScript(string script)
        {
            string enc = Convert.ToBase64String(Encoding.Unicode.GetBytes("$ProgressPreference='SilentlyContinue'\n" + script));
            return RunPs("-EncodedCommand " + enc);
        }
        public static Dictionary<string, object> Marked(string output)
        {
            int i = output.LastIndexOf("@@JSON@@", StringComparison.Ordinal);
            if (i < 0) throw new Exception("No result from PowerShell. " + (output.Length > 300 ? output.Substring(output.Length - 300) : output));
            return (Dictionary<string, object>)Js.DeserializeObject(output.Substring(i + 8).Trim());
        }

        public static List<Result> Run(string mode, IEnumerable<Tweak> tweaks)
        {
            var list = tweaks.ToList();
            var results = new List<Result>();
            if (list.Count == 0) return results;
            var req = new Dictionary<string, object>();
            req["mode"] = mode;
            req["tweaks"] = list.Select(t => new Dictionary<string, object> { { "id", t.Id }, { "actions", t.Actions } }).ToList();
            string file = Path.Combine(Program.DataDir, "req-" + Guid.NewGuid().ToString("N").Substring(0, 10) + ".json");
            File.WriteAllText(file, Js.Serialize(req), new UTF8Encoding(false));
            try
            {
                string engine = Path.Combine(Program.AppDir, "engine.ps1");
                var root = Marked(RunPs("-File \"" + engine + "\" -Request \"" + file + "\""));
                var res = root["results"] as Dictionary<string, object> ?? new Dictionary<string, object>();
                foreach (var kv in res)
                {
                    var d = (Dictionary<string, object>)kv.Value;
                    object v;
                    var r = new Result { Id = kv.Key };
                    r.Ok = d.TryGetValue("ok", out v) && v is bool && (bool)v;
                    r.Skipped = d.TryGetValue("skipped", out v) && v is bool && (bool)v;
                    r.Message = d.TryGetValue("message", out v) && v != null ? v.ToString() : null;
                    if (d.TryGetValue("errors", out v) && v != null)
                        r.Errors = v is object[] ? string.Join("; ", ((object[])v).Select(x => Convert.ToString(x))) : v.ToString();
                    results.Add(r);
                }
            }
            finally { try { File.Delete(file); } catch { } }
            return results;
        }

        public static Dictionary<string, object> CreateRestorePoint()
        {
            return Marked(RunScript(@"
$k = 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore'
try {
  Enable-ComputerRestore -Drive ""$env:SystemDrive\"" -ErrorAction Stop
  New-ItemProperty $k SystemRestorePointCreationFrequency -Value 0 -PropertyType DWord -Force | Out-Null
  Checkpoint-Computer -Description 'Nova Optimizer' -RestorePointType MODIFY_SETTINGS -ErrorAction Stop
  $r = @{ ok = $true; message = 'Restore point created' }
} catch { $r = @{ ok = $false; message = $_.Exception.Message } }
finally { Remove-ItemProperty $k SystemRestorePointCreationFrequency -ErrorAction SilentlyContinue }
[Console]::Out.Write('@@JSON@@' + ($r | ConvertTo-Json -Compress))"));
        }
    }

    // ───────────────────────── Live stats ─────────────────────────
    static class Stats
    {
        [StructLayout(LayoutKind.Sequential)]
        class MEMSTAT { public uint dwLength = 64; public uint dwMemoryLoad; public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual; }
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx([In, Out] MEMSTAT m);
        [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
        [DllImport("kernel32.dll")] static extern ulong GetTickCount64();

        public static readonly object L = new object();
        public static List<int> Cpu = new List<int>(), Ram = new List<int>(), Gpu = new List<int>();
        public static int Ping = -1;
        public static string PingHost = "1.1.1.1";
        public static double RamUsedGB, RamTotalGB;
        public static string CpuName = "…", GpuNames = "…", OsName = "…", Kind = "…";
        public static TimeSpan Uptime { get { return TimeSpan.FromMilliseconds(GetTickCount64()); } }

        static long pIdle, pKernel, pUser;
        static List<PerformanceCounter> gpuCounters;
        static DateTime gpuRefresh;

        static void Push(List<int> l, int v) { l.Add(v); if (l.Count > 60) l.RemoveAt(0); }

        static volatile int lastGpu = -1;
        static void Loop(Action a, int ms)
        {
            new Thread(() => { while (true) { try { a(); } catch { } Thread.Sleep(ms); } }) { IsBackground = true }.Start();
        }
        public static void Start()
        {
            ThreadPool.QueueUserWorkItem(delegate { LoadInfo(); });
            Loop(Sample, 1000);                          // CPU + RAM, never blocked by the GPU counters
            Loop(() => { lastGpu = SampleGpu(); }, 1000); // GPU counters can take seconds to set up
            Loop(DoPing, 2500);
        }

        public static void LoadInfo()
        {
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
                    CpuName = (k != null ? Convert.ToString(k.GetValue("ProcessorNameString")) : "").Trim();
            }
            catch { CpuName = Environment.ProcessorCount + " logical processors"; }
            try
            {
                var names = new List<string>();
                using (var s = new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController"))
                    foreach (ManagementObject o in s.Get()) names.Add(Convert.ToString(o["Name"]));
                GpuNames = names.Count > 0 ? string.Join(" + ", names) : "—";
            }
            catch { GpuNames = "—"; }
            try
            {
                using (var s = new ManagementObjectSearcher("SELECT Caption, BuildNumber FROM Win32_OperatingSystem"))
                    foreach (ManagementObject o in s.Get()) OsName = Convert.ToString(o["Caption"]) + " (build " + Convert.ToString(o["BuildNumber"]) + ")";
            }
            catch { OsName = Environment.OSVersion.VersionString; }
            bool laptop = (SystemInformation.PowerStatus.BatteryChargeStatus & BatteryChargeStatus.NoSystemBattery) == 0;
            bool eth = false, wifi = false;
            try
            {
                foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (n.NetworkInterfaceType == NetworkInterfaceType.Ethernet && !n.Description.ToLower().Contains("virtual")) eth = true;
                    if (n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211) wifi = true;
                }
            }
            catch { }
            Kind = (laptop ? "Laptop" : "Desktop") + (eth ? " · Ethernet" : "") + (wifi ? " · Wi-Fi" : "");
        }

        static void Sample()
        {
            try
            {
                long i, k, u;
                GetSystemTimes(out i, out k, out u);
                long di = i - pIdle, dt = (k - pKernel) + (u - pUser);
                int cpu = pKernel == 0 || dt <= 0 ? 0 : (int)Math.Round(100.0 * (1 - (double)di / dt));
                pIdle = i; pKernel = k; pUser = u;
                var m = new MEMSTAT();
                GlobalMemoryStatusEx(m);
                int gpu = lastGpu;
                lock (L)
                {
                    Push(Cpu, Math.Max(0, Math.Min(100, cpu)));
                    Push(Ram, (int)m.dwMemoryLoad);
                    Push(Gpu, gpu);
                    RamTotalGB = m.ullTotalPhys / 1073741824.0;
                    RamUsedGB = (m.ullTotalPhys - m.ullAvailPhys) / 1073741824.0;
                }
            }
            catch { }
        }

        static int SampleGpu()
        {
            try
            {
                if (gpuCounters == null || (DateTime.Now - gpuRefresh).TotalSeconds > 10)
                {
                    if (gpuCounters != null) foreach (var c in gpuCounters) c.Dispose();
                    var cat = new PerformanceCounterCategory("GPU Engine");
                    gpuCounters = cat.GetInstanceNames().Where(n => n.EndsWith("engtype_3D"))
                        .Select(n => new PerformanceCounter("GPU Engine", "Utilization Percentage", n, true)).ToList();
                    foreach (var c in gpuCounters) { try { c.NextValue(); } catch { } }
                    gpuRefresh = DateTime.Now;
                    return lastGpu < 0 ? 0 : lastGpu;
                }
                float sum = 0;
                foreach (var c in gpuCounters) { try { sum += c.NextValue(); } catch { } }
                return (int)Math.Min(100, Math.Round(sum));
            }
            catch { return -1; }
        }

        static void DoPing()
        {
            try
            {
                using (var p = new System.Net.NetworkInformation.Ping())
                {
                    var r = p.Send(PingHost, 1500);
                    Ping = r.Status == IPStatus.Success ? (int)r.RoundtripTime : -1;
                }
            }
            catch { Ping = -1; }
        }

        public static int[] Snapshot(string which)
        {
            lock (L) return (which == "ram" ? Ram : which == "gpu" ? Gpu : Cpu).ToArray();
        }
    }

    // ───────────────────────── Drawing helpers ─────────────────────────
    static class Gx
    {
        static readonly Dictionary<string, Font> fonts = new Dictionary<string, Font>();
        public static Font F(float px, bool semibold = false, bool bold = false)
        {
            string key = px + "|" + semibold + "|" + bold;
            Font f;
            if (!fonts.TryGetValue(key, out f))
            {
                f = new Font(semibold ? "Segoe UI Semibold" : "Segoe UI", px, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
                fonts[key] = f;
            }
            return f;
        }
        public static readonly StringFormat Tight = MakeTight(), Wrap = MakeWrap();
        static StringFormat MakeTight() { var s = (StringFormat)StringFormat.GenericTypographic.Clone(); s.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap; return s; }
        static StringFormat MakeWrap() { var s = (StringFormat)StringFormat.GenericTypographic.Clone(); s.Trimming = StringTrimming.Word; return s; }

        public static GraphicsPath RR(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
        public static void Box(Graphics g, RectangleF r, float rad, Color fill, Color border, float bw = 1)
        {
            using (var p = RR(r, rad))
            {
                if (fill.A > 0) using (var b = new SolidBrush(fill)) g.FillPath(b, p);
                if (border.A > 0) using (var pen = new Pen(border, bw)) g.DrawPath(pen, p);
            }
        }
        public static void T(Graphics g, string s, Font f, Color c, float x, float y)
        {
            using (var b = new SolidBrush(c)) g.DrawString(s, f, b, x, y, Tight);
        }
        public static float TW(Graphics g, string s, Font f) { return g.MeasureString(s, f, PointF.Empty, Tight).Width; }
        public static float WrapH(Graphics g, string s, Font f, float w) { return g.MeasureString(s ?? "", f, new SizeF(w, 10000), Wrap).Height; }
        public static void TWrap(Graphics g, string s, Font f, Color c, RectangleF r)
        {
            using (var b = new SolidBrush(c)) g.DrawString(s ?? "", f, b, r, Wrap);
        }

        static PointF[] P(params float[] v) { var a = new PointF[v.Length / 2]; for (int i = 0; i < a.Length; i++) a[i] = new PointF(v[i * 2], v[i * 2 + 1]); return a; }

        // Line icons on a 24-unit grid.
        public static void Icon(Graphics g, string name, float x, float y, float size, Color col, Color? cut = null)
        {
            var st = g.Save();
            g.TranslateTransform(x, y);
            g.ScaleTransform(size / 24f, size / 24f);
            using (var p = new Pen(col, 1.9f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            using (var b = new SolidBrush(col))
            {
                switch (name)
                {
                    case "home": g.DrawLines(p, P(3, 11, 12, 4, 21, 11)); g.DrawLines(p, P(5, 10, 5, 20, 19, 20, 19, 10)); break;
                    case "windows":
                        g.DrawPolygon(p, P(3, 5.5f, 11, 4.4f, 11, 11.3f, 3, 11.3f)); g.DrawPolygon(p, P(13, 4.1f, 21, 3, 21, 11.3f, 13, 11.3f));
                        g.DrawPolygon(p, P(3, 12.8f, 11, 12.8f, 11, 19.7f, 3, 18.6f)); g.DrawPolygon(p, P(13, 12.8f, 21, 12.8f, 21, 21, 13, 19.9f)); break;
                    case "bars": g.DrawLine(p, 5, 20, 5, 11); g.DrawLine(p, 12, 20, 12, 5); g.DrawLine(p, 19, 20, 19, 14); break;
                    case "globe": g.DrawEllipse(p, 3, 3, 18, 18); g.DrawLine(p, 3, 12, 21, 12); g.DrawEllipse(p, 7.5f, 3, 9, 18); break;
                    case "trash":
                        g.DrawLine(p, 4, 7, 20, 7); g.DrawLines(p, P(6, 7, 7, 20, 17, 20, 18, 7)); g.DrawLines(p, P(9, 7, 9, 4, 15, 4, 15, 7));
                        g.DrawLine(p, 10, 11, 10, 16.5f); g.DrawLine(p, 14, 11, 14, 16.5f); break;
                    case "chip":
                        using (var rr = RR(new RectangleF(6, 6, 12, 12), 2)) g.DrawPath(p, rr);
                        foreach (float v in new float[] { 9, 15 }) { g.DrawLine(p, v, 2, v, 6); g.DrawLine(p, v, 18, v, 22); g.DrawLine(p, 2, v, 6, v); g.DrawLine(p, 18, v, 22, v); }
                        break;
                    case "spark": g.DrawPolygon(p, P(12, 3, 14.2f, 9.8f, 21, 12, 14.2f, 14.2f, 12, 21, 9.8f, 14.2f, 3, 12, 9.8f, 9.8f)); break;
                    case "power": g.DrawArc(p, 4, 4.5f, 16, 16, 305, 290); g.DrawLine(p, 12, 3, 12, 11); break;
                    case "shield": g.DrawPolygon(p, P(12, 3, 20, 6, 20, 12, 17, 17.5f, 12, 21, 7, 17.5f, 4, 12, 4, 6)); g.DrawLines(p, P(8.8f, 12, 11, 14.2f, 15.2f, 9.8f)); break;
                    case "bolt": g.DrawPolygon(p, P(13, 2, 4, 14, 11, 14, 10, 22, 19, 10, 12, 10)); break;
                    case "undo": g.DrawLines(p, P(9, 14, 4, 9, 9, 4)); g.DrawLine(p, 4, 9, 15, 9); g.DrawArc(p, 10, 9, 10, 10, 270, 180); g.DrawLine(p, 15, 19, 11, 19); break;
                    case "folder": g.DrawPolygon(p, P(3, 6, 9, 6, 11, 8, 21, 8, 21, 19, 3, 19)); break;
                    case "restart": g.DrawArc(p, 4, 4, 16, 16, 320, 290); g.DrawLines(p, P(20.5f, 3.5f, 19.4f, 8.3f, 14.8f, 7.2f)); break;
                    case "play": g.FillPolygon(b, P(7, 4, 20, 12, 7, 20)); break;
                    case "check": g.DrawLines(p, P(5, 12.5f, 10, 17, 19, 7.5f)); break;
                    case "warn":
                        g.FillPolygon(b, P(12, 2.5f, 22.5f, 20.5f, 1.5f, 20.5f));
                        using (var cb = new SolidBrush(cut ?? C.Bg)) { g.FillRectangle(cb, 11, 8.5f, 2, 6.5f); g.FillRectangle(cb, 11, 16.5f, 2, 2); }
                        break;
                    case "star": g.FillPolygon(b, P(12, 2.5f, 14.8f, 8.9f, 21.5f, 9.4f, 16.4f, 13.9f, 18, 20.5f, 12, 17, 6, 20.5f, 7.6f, 13.9f, 2.5f, 9.4f, 9.2f, 8.9f)); break;
                    case "chev": g.DrawLines(p, P(7, 9.5f, 12, 14.5f, 17, 9.5f)); break;
                }
            }
            g.Restore(st);
        }

        public static void Spinner(Graphics g, float cx, float cy, float r, float angle, Color col)
        {
            using (var p = new Pen(C.A(col, 70), 2)) g.DrawEllipse(p, cx - r, cy - r, r * 2, r * 2);
            using (var p = new Pen(col, 2) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawArc(p, cx - r, cy - r, r * 2, r * 2, angle, 100);
        }
    }

    // ───────────────────────── Main window ─────────────────────────
    class MainForm : Form
    {
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
        readonly Ui ui;

        public MainForm()
        {
            Text = "Nova Optimizer";
            BackColor = C.Bg;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            float s;
            using (var g = CreateGraphics()) s = g.DpiX / 96f;
            var wa = Screen.PrimaryScreen.WorkingArea;
            ClientSize = new Size(Math.Min((int)(1240 * s), wa.Width - 40), Math.Min((int)(800 * s), wa.Height - 40));
            MinimumSize = new Size((int)(980 * s), (int)(640 * s));
            StartPosition = FormStartPosition.CenterScreen;
            try
            {
                Catalog.Load();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Could not load catalog.json next to the program.\n\n" + ex.Message, "Nova Optimizer", MessageBoxButtons.OK, MessageBoxIcon.Error);
                Environment.Exit(1);
            }
            ui = new Ui(s) { Dock = DockStyle.Fill };
            Controls.Add(ui);
            Stats.Start();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int on = 1;
            try { if (DwmSetWindowAttribute(Handle, 20, ref on, 4) != 0) DwmSetWindowAttribute(Handle, 19, ref on, 4); } catch { }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (ui.Busy && e.CloseReason == CloseReason.UserClosing)
            {
                Dlg.Show(this, ui.UiScale, "Still working", "Nova is applying changes right now. Wait for it to finish before closing.", new[] { "OK" }, 0);
                e.Cancel = true;
            }
            base.OnFormClosing(e);
        }
    }

    // ───────────────────────── Immediate-mode UI canvas ─────────────────────────
    class Ui : Control
    {
        class Hit { public RectangleF R; public string Key; public Action Click; public bool Enabled; }
        class Toast { public string Text; public Color Col; public DateTime Until; }

        const float SIDE = 64, HEAD = 104;
        public readonly float UiScale;
        readonly List<Hit> hits = new List<Hit>();
        readonly List<Toast> toasts = new List<Toast>();
        readonly HashSet<string> selected = new HashSet<string>(), busyIds = new HashSet<string>();
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 80 };
        string page = "home", hoverKey, chartTab = "cpu";
        float scroll, contentH, viewH, spin;
        bool rebootNeeded, dragging;
        float dragStartY, dragStartScroll;
        RectangleF thumb, track;
        float hitDy; RectangleF? hitClip;
        int tick;
        public bool Busy { get { return busyIds.Count > 0 || restoring; } }
        bool restoring;
        readonly List<PointF> stars = new List<PointF>();

        public Ui(float scale)
        {
            UiScale = scale;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            var rnd = new Random(7);
            for (int i = 0; i < 70; i++) stars.Add(new PointF((float)rnd.NextDouble(), (float)rnd.NextDouble()));
            timer.Tick += delegate
            {
                tick++;
                bool dirty = false;
                if (Busy) { spin = (spin + 24) % 360; dirty = true; }
                if (toasts.RemoveAll(t => t.Until < DateTime.Now) > 0) dirty = true;
                if (page == "home" && tick % 12 == 0) dirty = true;
                if (dirty) Invalidate();
            };
            timer.Start();
        }

        // ── Hit testing ──
        void AddHit(RectangleF r, string key, Action click, bool enabled = true)
        {
            r.Y -= hitDy;
            if (hitClip.HasValue) { r.Intersect(hitClip.Value); if (r.Height <= 0 || r.Width <= 0) return; }
            hits.Add(new Hit { R = r, Key = key, Click = click, Enabled = enabled });
        }
        Hit HitAt(Point pt)
        {
            var p = new PointF(pt.X / UiScale, pt.Y / UiScale);
            for (int i = hits.Count - 1; i >= 0; i--) if (hits[i].R.Contains(p)) return hits[i];
            return null;
        }
        bool Hov(string key) { return hoverKey == key; }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragging)
            {
                float dy = e.Y / UiScale - dragStartY;
                float max = Math.Max(1, contentH - viewH);
                SetScroll(dragStartScroll + dy * (max / Math.Max(1, track.Height - thumb.Height)));
                return;
            }
            var h = HitAt(e.Location);
            string k = h != null && h.Enabled ? h.Key : null;
            Cursor = k != null ? Cursors.Hand : Cursors.Default;
            if (k != hoverKey) { hoverKey = k; Invalidate(); }
        }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (hoverKey != null) { hoverKey = null; Invalidate(); } }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            var p = new PointF(e.X / UiScale, e.Y / UiScale);
            if (thumb.Contains(p)) { dragging = true; dragStartY = p.Y; dragStartScroll = scroll; Capture = true; }
            else if (track.Contains(p)) SetScroll(scroll + (p.Y < thumb.Y ? -viewH : viewH) * 0.8f);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (dragging) { dragging = false; Capture = false; return; }
            if (e.Button != MouseButtons.Left) return;
            var h = HitAt(e.Location);
            if (h != null && h.Enabled && h.Click != null) h.Click();
        }
        protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); SetScroll(scroll - e.Delta / 120f * 70); }
        void SetScroll(float v)
        {
            float n = Math.Max(0, Math.Min(v, Math.Max(0, contentH - viewH)));
            if (Math.Abs(n - scroll) > 0.1f) { scroll = n; Invalidate(); }
        }

        void Go(string p) { page = p; selected.Clear(); scroll = 0; Invalidate(); }

        // ── Painting ──
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.ScaleTransform(UiScale, UiScale);
            Draw(g, ClientSize.Width / UiScale, ClientSize.Height / UiScale);
        }

        public void Draw(Graphics g, float W, float H)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            hits.Clear();
            g.Clear(C.Bg);
            using (var b = new SolidBrush(C.A(C.Soft, 60)))
                foreach (var s in stars) g.FillEllipse(b, SIDE + s.X * (W - SIDE), s.Y * H, 1.6f, 1.6f);

            float left = SIDE + Math.Max(30, (W - SIDE - 1180) / 2), cw = Math.Min(1180, W - SIDE - 60);
            viewH = H - HEAD;

            // Scrolled content
            var clip = new RectangleF(SIDE, HEAD, W - SIDE, H - HEAD);
            var st = g.Save();
            g.SetClip(clip);
            g.TranslateTransform(0, -scroll);
            hitDy = scroll; hitClip = clip;
            float end = page == "home" ? DrawHome(g, left, cw) : DrawTweaks(g, left, cw);
            hitDy = 0; hitClip = null;
            g.Restore(st);
            contentH = end + 30 - HEAD;
            viewH = H - HEAD;
            if (scroll > Math.Max(0, contentH - viewH)) { scroll = Math.Max(0, contentH - viewH); }

            // Fixed header
            using (var b = new SolidBrush(C.Bg)) g.FillRectangle(b, SIDE, 0, W - SIDE, HEAD);
            using (var lg = new LinearGradientBrush(new RectangleF(SIDE, HEAD - 1, 10, 16), C.Bg, C.A(C.Bg, 0), 90f))
                g.FillRectangle(lg, SIDE, HEAD, W - SIDE, 14);
            DrawHeader(g, left, cw);
            DrawScrollbar(g, W, H);
            DrawSidebar(g, H);
            DrawToasts(g, W, H);
        }

        void DrawScrollbar(Graphics g, float W, float H)
        {
            thumb = track = RectangleF.Empty;
            if (contentH <= viewH) return;
            track = new RectangleF(W - 12, HEAD + 4, 8, viewH - 8);
            float th = Math.Max(40, track.Height * viewH / contentH);
            float ty = track.Y + (track.Height - th) * (scroll / (contentH - viewH));
            thumb = new RectangleF(W - 11, ty, 6, th);
            Gx.Box(g, thumb, 3, dragging ? C.Line2 : C.A(C.Line2, 200), Color.Empty);
        }

        void DrawSidebar(Graphics g, float H)
        {
            using (var b = new SolidBrush(C.Side)) g.FillRectangle(b, 0, 0, SIDE, H);
            using (var p = new Pen(C.Line)) g.DrawLine(p, SIDE - 0.5f, 0, SIDE - 0.5f, H);
            // logo
            var lr = new RectangleF(15, 14, 34, 34);
            using (var path = Gx.RR(lr, 9))
            using (var lb = new LinearGradientBrush(lr, C.Accent, C.Hex("9b6bff"), 45f)) g.FillPath(lb, path);
            var lf = new Font("Segoe UI", 20, FontStyle.Bold | FontStyle.Italic, GraphicsUnit.Pixel);
            var sz = g.MeasureString("N", lf, PointF.Empty, Gx.Tight);
            Gx.T(g, "N", lf, Color.White, lr.X + (lr.Width - sz.Width) / 2 - 1, lr.Y + (lr.Height - sz.Height) / 2 - 1);
            lf.Dispose();

            float y = 70;
            string tip = null; float tipY = 0;
            foreach (var p in Catalog.Pages)
            {
                var r = new RectangleF(12, y, 40, 40);
                string key = "nav:" + p.Id;
                bool act = page == p.Id, hov = Hov(key);
                if (act) { Gx.Box(g, r, 9, C.A(C.Accent, 34), Color.Empty); using (var b = new SolidBrush(C.Accent)) g.FillRectangle(b, 2, y + 10, 3, 20); }
                else if (hov) Gx.Box(g, r, 9, C.A(Color.White, 10), Color.Empty);
                Gx.Icon(g, p.Icon, r.X + 10.5f, r.Y + 10.5f, 19, act ? Color.White : hov ? C.Text : C.Dim);
                var id = p.Id;
                AddHit(r, key, () => Go(id), !Busy || page == id);
                if (hov) { tip = p.Title; tipY = y; }
                y += 46;
            }
            var qr = new RectangleF(12, H - 54, 40, 40);
            bool qh = Hov("nav:quit");
            if (qh) Gx.Box(g, qr, 9, C.A(Color.White, 10), Color.Empty);
            Gx.Icon(g, "power", qr.X + 10.5f, qr.Y + 10.5f, 19, qh ? C.Text : C.Dim);
            AddHit(qr, "nav:quit", () => FindForm().Close());
            if (qh) { tip = "Exit"; tipY = qr.Y; }
            if (tip != null)
            {
                float tw = Gx.TW(g, tip, Gx.F(12)) + 18;
                var tr = new RectangleF(SIDE + 2, tipY + 9, tw, 24);
                Gx.Box(g, tr, 6, C.A(Color.Black, 220), Color.Empty);
                Gx.T(g, tip, Gx.F(12), Color.White, tr.X + 9, tr.Y + 5);
            }
        }

        // ── Header with title + action buttons ──
        float Button(Graphics g, float right, float y, string label, string icon, string key, bool enabled, bool primary, Action click, bool spinning = false)
        {
            var f = Gx.F(12);
            float w = Gx.TW(g, label, f) + 26 + (icon != null || spinning ? 18 : 0);
            var r = new RectangleF(right - w, y, w, 30);
            bool h = enabled && Hov(key);
            Color fill = primary ? (h ? C.Accent : C.Accent2) : (h ? C.CardHi : C.Card);
            Color border = primary ? C.Accent : (h ? C.Line2 : C.Line);
            int alpha = enabled ? 255 : 100;
            Gx.Box(g, r, 8, C.A(fill, enabled ? 255 : 140), C.A(border, alpha));
            Color tc = C.A(primary ? Color.White : C.Text, alpha);
            float tx = r.X + 13;
            if (spinning) { Gx.Spinner(g, tx + 6, r.Y + 15, 5.5f, spin, Color.White); tx += 18; }
            else if (icon != null) { if (icon == "star") Gx.Icon(g, icon, tx, r.Y + 8.5f, 13, tc); else Gx.Icon(g, icon, tx - 1, r.Y + 8, 14, tc); tx += 18; }
            Gx.T(g, label, f, tc, tx, r.Y + 7.5f);
            AddHit(r, key, click, enabled);
            return r.X - 8;
        }

        void DrawHeader(Graphics g, float left, float cw)
        {
            string title, sub;
            float x = left + cw;
            if (page == "home")
            {
                title = "Home"; sub = "Live system stats and quick tools.";
            }
            else
            {
                var pg = Catalog.Pages.First(p => p.Id == page);
                title = pg.Title; sub = pg.Sub;
                var pageTweaks = Catalog.Tweaks.Where(t => t.Page == page && !t.IsAction).ToList();
                var recs = pageTweaks.Where(t => t.Rec).ToList();
                bool busy = Busy;
                x = Button(g, x, 26, "Apply Selected (" + selected.Count + ")", busy ? null : "check", "h:apply", !busy && selected.Count > 0, true,
                    () => Apply(selected.ToList()), busy);
                x = Button(g, x, 26, "Revert Selected", "undo", "h:revsel", !busy && selected.Count > 0, false, () => Revert(selected.ToList(), false));
                x = Button(g, x, 26, "Apply Recommended", "star", "h:apprec", !busy && recs.Count > 0, false, () => Apply(recs.Select(t => t.Id).ToList()));
                x = Button(g, x, 26, "Revert Recommended", "undo", "h:revrec", !busy && recs.Count > 0, false, () => Revert(recs.Select(t => t.Id).ToList(), false));
            }
            float tw = x - left - 16;
            Gx.T(g, title, Gx.F(26, true), C.Text, left, 22);
            Gx.TWrap(g, sub, Gx.F(13), C.Muted, new RectangleF(left, 62, Math.Max(200, tw), 40));
        }

        float RebootBanner(Graphics g, float left, float y, float cw)
        {
            if (!rebootNeeded) return y;
            var r = new RectangleF(left, y, cw, 46);
            Gx.Box(g, r, 10, C.A(C.Amber, 20), C.A(C.Amber, 64));
            Gx.Icon(g, "warn", r.X + 14, r.Y + 15, 16, C.Amber, C.Hex("2a2618"));
            Gx.T(g, "Some changes need a restart to take effect.", Gx.F(13), C.Hex("f2cf86"), r.X + 40, r.Y + 14);
            float bx = r.Right - 10;
            bx = Button(g, bx, y + 8, "Dismiss", null, "b:dismiss", true, false, () => { rebootNeeded = false; Invalidate(); });
            Button(g, bx, y + 8, "Restart now", "restart", "b:restart", true, true, RestartPc);
            return y + 46 + 18;
        }

        // ── Tweak pages ──
        string[] Badges(Tweak t) { var l = new List<string>(); if (t.Rec) l.Add("rec"); if (t.Warn) l.Add("warn"); l.Add(t.Risk); return l.ToArray(); }

        float BadgesWidth(Graphics g, Tweak t)
        {
            float w = 0;
            foreach (var b in Badges(t)) w += BadgeW(g, b) + 5;
            return w;
        }
        static string BadgeText(string b) { return b == "rec" ? "" : b == "low" ? "LOW" : b == "med" ? "MED" : b == "high" ? "HIGH" : b == "crit" ? "CRIT" : b; }
        float BadgeW(Graphics g, string b)
        {
            if (b == "warn") return 14;
            if (b == "rec") return 20;
            return Gx.TW(g, BadgeText(b), Gx.F(9.5f, false, true)) + 12;
        }
        void DrawBadges(Graphics g, Tweak t, float right, float y)
        {
            float x = right;
            foreach (var b in Badges(t).Reverse())
            {
                float w = BadgeW(g, b);
                x -= w;
                if (b == "warn") Gx.Icon(g, "warn", x, y + 1.5f, 14, C.Amber, C.Card);
                else
                {
                    Color fg, bg;
                    switch (b)
                    {
                        case "rec": fg = C.Hex("b9c2ff"); bg = C.A(C.Accent, 32); break;
                        case "low": fg = C.Hex("9fe3c2"); bg = C.A(C.Green, 22); break;
                        case "med": fg = C.Hex("f2cf86"); bg = C.A(C.Amber, 28); break;
                        case "high": fg = C.Hex("ffb48a"); bg = C.A(C.Orange, 32); break;
                        default: fg = C.Hex("ff9b9b"); bg = C.A(C.Red, 38); break;
                    }
                    var r = new RectangleF(x, y, w, 17);
                    Gx.Box(g, r, 4, bg, Color.Empty);
                    if (b == "rec") Gx.Icon(g, "star", x + 4, y + 2.5f, 12, fg);
                    else Gx.T(g, BadgeText(b), Gx.F(9.5f, false, true), fg, x + 6, y + 2.5f);
                }
                x -= 5;
            }
        }

        float CardH(Graphics g, Tweak t, float w)
        {
            float tx = t.IsAction ? 14 : 46;
            float textW = w - tx - 14;
            float th = Gx.WrapH(g, t.Title, Gx.F(13.5f, true), textW - BadgesWidth(g, t) - 6);
            float dh = Gx.WrapH(g, t.Desc, Gx.F(12), textW);
            float h = 14 + Math.Max(18, th) + 7 + dh + 14;
            if (t.Reboot) h += 20;
            if (t.IsAction) h += 40;
            return Math.Max(92, h);
        }

        void DrawCard(Graphics g, Tweak t, float x, float y, float w, float h)
        {
            string key = "card:" + t.Id;
            bool sel = selected.Contains(t.Id), busy = busyIds.Contains(t.Id);
            bool hov = !t.IsAction && Hov(key);
            var r = new RectangleF(x, y, w, h);
            Gx.Box(g, r, 10, hov ? C.CardHi : C.Card, sel ? C.Accent : hov ? C.Line2 : C.Line, sel ? 1.6f : 1);
            float tx = t.IsAction ? x + 14 : x + 46;
            float textW = x + w - 14 - tx;
            if (!t.IsAction)
            {
                var cr = new RectangleF(x + 14, y + 15, 18, 18);
                if (sel)
                {
                    using (var b = new SolidBrush(C.Accent)) g.FillEllipse(b, cr);
                    Gx.Icon(g, "check", cr.X + 2, cr.Y + 2, 14, Color.White);
                }
                else using (var p = new Pen(C.Ring, 1.5f)) g.DrawEllipse(p, cr);
            }
            float bw = BadgesWidth(g, t);
            DrawBadges(g, t, x + w - 14 + 5, y + 14);
            float th = Gx.WrapH(g, t.Title, Gx.F(13.5f, true), textW - bw - 6);
            Gx.TWrap(g, t.Title, Gx.F(13.5f, true), C.Text, new RectangleF(tx, y + 14, textW - bw - 6, th + 4));
            float dy = y + 14 + Math.Max(18, th) + 7;
            float dh = Gx.WrapH(g, t.Desc, Gx.F(12), textW);
            Gx.TWrap(g, t.Desc, Gx.F(12), C.Muted, new RectangleF(tx, dy, textW, dh + 4));
            dy += dh;
            if (t.Reboot) { Gx.T(g, "Restart required", Gx.F(11), C.Dim, tx, dy + 6); dy += 20; }
            if (t.IsAction)
            {
                var br = new RectangleF(tx, y + h - 14 - 30, busy ? 96 : 72, 30);
                string bk = "run:" + t.Id;
                bool en = !Busy;
                bool bh = en && Hov(bk);
                Gx.Box(g, br, 8, bh ? C.CardHi : C.Bg2, bh ? C.Line2 : C.Line);
                Color tc = C.A(C.Text, en || busy ? 255 : 110);
                if (busy) { Gx.Spinner(g, br.X + 17, br.Y + 15, 5.5f, spin, C.Text); Gx.T(g, "Running", Gx.F(12), tc, br.X + 30, br.Y + 7.5f); }
                else { Gx.Icon(g, "play", br.X + 12, br.Y + 9, 12, tc); Gx.T(g, "Run", Gx.F(12), tc, br.X + 31, br.Y + 7.5f); }
                var id = t.Id;
                AddHit(br, bk, () => RunAction(id), en);
            }
            else
            {
                var id = t.Id;
                AddHit(r, key, () => ToggleSelect(id), !Busy);
            }
            if (busy && !t.IsAction)
            {
                Gx.Box(g, r, 10, C.A(Color.White, 10), Color.Empty);
                Gx.Spinner(g, x + 23, y + 24, 7, spin, C.Accent);
            }
        }

        float DrawTweaks(Graphics g, float left, float cw)
        {
            float y = HEAD + 6;
            y = RebootBanner(g, left, y, cw);
            var list = Catalog.Tweaks.Where(t => t.Page == page).ToList();
            foreach (var sec in list.Select(t => t.Section).Distinct())
            {
                var items = list.Where(t => t.Section == sec).ToList();
                var ib = new RectangleF(left, y, 24, 24);
                Gx.Box(g, ib, 6, C.A(C.Accent, 34), Color.Empty);
                Gx.Icon(g, "bolt", ib.X + 5, ib.Y + 5, 14, C.Accent);
                Gx.T(g, sec, Gx.F(14, true), C.Text, left + 34, y + 3);
                Gx.T(g, items.Count.ToString(), Gx.F(12), C.Dim, left + 34 + Gx.TW(g, sec, Gx.F(14, true)) + 8, y + 5);
                y += 36;
                int cols = Math.Max(1, (int)((cw + 12) / (292 + 12)));
                float cardW = (cw - (cols - 1) * 12) / cols;
                for (int i = 0; i < items.Count; i += cols)
                {
                    var row = items.Skip(i).Take(cols).ToList();
                    float rowH = row.Max(t => CardH(g, t, cardW));
                    for (int j = 0; j < row.Count; j++) DrawCard(g, row[j], left + j * (cardW + 12), y, cardW, rowH);
                    y += rowH + 12;
                }
                y += 18;
            }
            return y;
        }

        void ToggleSelect(string id)
        {
            var t = Catalog.Tweaks.First(x => x.Id == id);
            if (selected.Contains(id)) selected.Remove(id);
            else
            {
                if (t.Group != null) foreach (var o in Catalog.Tweaks.Where(o => o.Group == t.Group)) selected.Remove(o.Id);
                selected.Add(id);
            }
            Invalidate();
        }

        // ── Home ──
        void Panel(Graphics g, RectangleF r, string label)
        {
            Gx.Box(g, r, 10, C.Card, C.Line);
            Gx.T(g, label.ToUpper(), Gx.F(10.5f, true), C.Muted, r.X + 18, r.Y + 16);
        }

        float DrawHome(Graphics g, float left, float cw)
        {
            float y = HEAD + 6;
            y = RebootBanner(g, left, y, cw);
            float rightW = 270, leftW = cw - rightW - 14, rx = left + leftW + 14;

            // This PC
            var pc = new RectangleF(left, y, leftW, 168);
            Panel(g, pc, "This PC");
            string[,] spec = { { "CPU", Stats.CpuName }, { "GPU", Stats.GpuNames }, { "RAM", Stats.RamTotalGB > 0 ? Math.Round(Stats.RamTotalGB) + " GB" : "…" }, { "OS", Stats.OsName }, { "TYPE", Stats.Kind } };
            for (int i = 0; i < 5; i++)
            {
                Gx.T(g, spec[i, 0], Gx.F(11), C.Dim, pc.X + 18, pc.Y + 44 + i * 23 + 1);
                var vr = new RectangleF(pc.X + 76, pc.Y + 44 + i * 23, pc.Width - 94, 18);
                using (var b = new SolidBrush(C.Text)) { var sf = (StringFormat)Gx.Tight.Clone(); sf.Trimming = StringTrimming.EllipsisCharacter; g.DrawString(spec[i, 1] ?? "", Gx.F(12.5f), b, vr, sf); }
            }

            // Chart
            var ch = new RectangleF(left, pc.Bottom + 14, leftW, 280);
            Gx.Box(g, ch, 10, C.Card, C.Line);
            float tx = ch.X + 18;
            foreach (var tab in new[] { "cpu", "ram", "gpu" })
            {
                string label = tab.ToUpper();
                float w = Gx.TW(g, label, Gx.F(11)) + 26;
                var tr = new RectangleF(tx, ch.Y + 14, w, 24);
                bool act = chartTab == tab, h = Hov("tab:" + tab);
                Gx.Box(g, tr, 12, act ? C.A(C.Accent, 40) : h ? C.A(Color.White, 8) : Color.Empty, act ? C.Accent : C.Line);
                Gx.T(g, label, Gx.F(11), act ? Color.White : C.Muted, tr.X + 13, tr.Y + 5);
                var tt = tab;
                AddHit(tr, "tab:" + tab, () => { chartTab = tt; Invalidate(); });
                tx += w + 6;
            }
            var data = Stats.Snapshot(chartTab);
            int last = data.Length > 0 ? data[data.Length - 1] : -1;
            string pct = last < 0 ? "n/a" : last + "%";
            var pf = Gx.F(22, true);
            Gx.T(g, pct, pf, C.Soft, ch.Right - 18 - Gx.TW(g, pct, pf), ch.Y + 12);
            Gx.T(g, chartTab.ToUpper() + " LOAD", Gx.F(10.5f, true), C.Muted, ch.X + 18, ch.Y + 50);
            DrawChart(g, new RectangleF(ch.X + 18, ch.Y + 72, ch.Width - 36, ch.Height - 90), data);

            // Right column
            var lat = new RectangleF(rx, y, rightW, 122);
            Panel(g, lat, "Latency");
            int ping = Stats.Ping;
            BigStat(g, lat.X + 18, lat.Y + 38, ping >= 0 ? ping.ToString() : "…", ping >= 0 ? "ms" : "");
            var hostR = new RectangleF(lat.X + 18, lat.Y + 82, lat.Width - 36, 26);
            bool hh = Hov("host");
            Gx.Box(g, hostR, 6, hh ? C.CardHi : C.Bg2, hh ? C.Line2 : C.Line);
            Gx.T(g, HostLabel(Stats.PingHost), Gx.F(11.5f), C.Text, hostR.X + 9, hostR.Y + 6);
            Gx.Icon(g, "chev", hostR.Right - 20, hostR.Y + 6, 14, C.Muted);
            AddHit(hostR, "host", () => PickHost(hostR));

            var mem = new RectangleF(rx, lat.Bottom + 14, rightW, 96);
            Panel(g, mem, "Memory in use");
            BigStat(g, mem.X + 18, mem.Y + 38, Stats.RamTotalGB > 0 ? Stats.RamUsedGB.ToString("0.0") : "…", Stats.RamTotalGB > 0 ? "/ " + Math.Round(Stats.RamTotalGB) + " GB" : "");

            var up = new RectangleF(rx, mem.Bottom + 14, rightW, 96);
            Panel(g, up, "Uptime");
            var u = Stats.Uptime;
            BigStat(g, up.X + 18, up.Y + 38, u.Days > 0 ? u.Days + "d " + u.Hours + "h" : u.Hours + "h " + u.Minutes + "m", "");

            var stR = new RectangleF(rx, up.Bottom + 14, rightW, ch.Bottom - up.Bottom - 14);
            Panel(g, stR, "Status");
            var cpu = Stats.Snapshot("cpu"); var ram = Stats.Snapshot("ram");
            bool load = (cpu.Length > 0 && cpu[cpu.Length - 1] > 90) || (ram.Length > 0 && ram[ram.Length - 1] > 90);
            Gx.T(g, load ? "UNDER LOAD" : "NOMINAL", Gx.F(18, true), load ? C.Amber : C.Green, stR.X + 18, stR.Y + 40);

            // Quick actions
            float qy = ch.Bottom + 14;
            var quick = new[]
            {
                new { Key = "rp", Icon = "shield", Title = "Create Restore Point", Sub = "Snapshot before you tweak", Act = (Action)(() => CreateRestorePoint()) },
                new { Key = "rec", Icon = "bolt", Title = "Apply All Recommended", Sub = "Safe picks from every page", Act = (Action)(() => Apply(Catalog.Tweaks.Where(t => t.Rec && !t.IsAction).Select(t => t.Id).ToList())) },
                new { Key = "revall", Icon = "undo", Title = "Revert Everything", Sub = "Undo every change Nova made", Act = (Action)(() => Revert(Catalog.Tweaks.Where(t => !t.IsAction).Select(t => t.Id).ToList(), true)) },
                new { Key = "folder", Icon = "folder", Title = "Backups & Log", Sub = "Open the data folder", Act = (Action)(() => Process.Start("explorer.exe", "\"" + Program.DataDir + "\"")) },
                new { Key = "restart", Icon = "restart", Title = "Restart PC", Sub = "Finish changes that need it", Act = (Action)RestartPc },
                new { Key = "exit", Icon = "power", Title = "Exit", Sub = "Close Nova Optimizer", Act = (Action)(() => FindForm().Close()) },
            };
            float qw = (cw - 24) / 3;
            for (int i = 0; i < quick.Length; i++)
            {
                var q = quick[i];
                var r = new RectangleF(left + (i % 3) * (qw + 12), qy + (i / 3) * 76, qw, 64);
                string k = "q:" + q.Key;
                bool en = !Busy || q.Key == "folder" || q.Key == "exit";
                bool h = en && Hov(k);
                Gx.Box(g, r, 10, h ? C.CardHi : C.Card, h ? C.Line2 : C.Line);
                var ir = new RectangleF(r.X + 16, r.Y + 15, 34, 34);
                Gx.Box(g, ir, 8, C.A(C.Accent, 28), Color.Empty);
                if (Busy && q.Key == "rp" && restoring) Gx.Spinner(g, ir.X + 17, ir.Y + 17, 7, spin, C.Accent);
                else Gx.Icon(g, q.Icon, ir.X + 8, ir.Y + 8, 18, C.A(C.Accent, en ? 255 : 110));
                Gx.T(g, q.Title, Gx.F(13, true), C.A(C.Text, en ? 255 : 120), r.X + 62, r.Y + 15);
                Gx.T(g, q.Sub, Gx.F(11.5f), C.Dim, r.X + 62, r.Y + 35);
                AddHit(r, k, q.Act, en);
            }
            return qy + 2 * 76;
        }

        void BigStat(Graphics g, float x, float y, string big, string small)
        {
            var bf = Gx.F(28, true);
            Gx.T(g, big, bf, C.Soft, x, y);
            if (small != "") Gx.T(g, small, Gx.F(12), C.Muted, x + Gx.TW(g, big, bf) + 5, y + 14);
        }

        void DrawChart(Graphics g, RectangleF r, int[] data)
        {
            using (var p = new Pen(C.A(Color.White, 13)))
            {
                for (int i = 1; i < 4; i++) g.DrawLine(p, r.X, r.Y + r.Height * i / 4, r.Right, r.Y + r.Height * i / 4);
                for (int i = 1; i < 12; i++) g.DrawLine(p, r.X + r.Width * i / 12, r.Y, r.X + r.Width * i / 12, r.Bottom);
            }
            if (data.Length < 2) return;
            float step = r.Width / 59f, x0 = r.Right - (data.Length - 1) * step;
            var pts = data.Select((v, i) => new PointF(x0 + i * step, r.Bottom - 4 - Math.Max(0, v) / 100f * (r.Height - 8))).ToArray();
            using (var path = new GraphicsPath())
            {
                path.AddLine(pts[0].X, r.Bottom, pts[0].X, pts[0].Y);
                path.AddLines(pts);
                path.AddLine(pts[pts.Length - 1].X, pts[pts.Length - 1].Y, pts[pts.Length - 1].X, r.Bottom);
                path.CloseFigure();
                using (var lg = new LinearGradientBrush(new RectangleF(r.X, r.Y - 1, r.Width, r.Height + 2), C.A(C.Accent, 85), C.A(C.Accent, 0), 90f)) g.FillPath(lg, path);
            }
            using (var p = new Pen(C.Hex("7d8cff"), 2) { LineJoin = LineJoin.Round }) g.DrawLines(p, pts);
            var lp = pts[pts.Length - 1];
            using (var b = new SolidBrush(C.Soft)) g.FillEllipse(b, lp.X - 3, lp.Y - 3, 6, 6);
        }

        static string HostLabel(string h)
        {
            if (h == "1.1.1.1") return "Cloudflare DNS · 1.1.1.1";
            if (h == "8.8.8.8") return "Google DNS · 8.8.8.8";
            if (h == "9.9.9.9") return "Quad9 DNS · 9.9.9.9";
            return h;
        }

        void PickHost(RectangleF r)
        {
            var menu = new ContextMenuStrip { Renderer = new ToolStripProfessionalRenderer(new DarkMenuColors()), ShowImageMargin = false, BackColor = C.Bg2, ForeColor = C.Text, Font = new Font("Segoe UI", 9f) };
            foreach (var h in new[] { "1.1.1.1", "8.8.8.8", "9.9.9.9" })
            {
                var host = h;
                menu.Items.Add(HostLabel(h), null, delegate { Stats.PingHost = host; Stats.Ping = -1; Invalidate(); });
            }
            menu.Items.Add("Custom host or game server…", null, delegate
            {
                string v = Dlg.Input(FindForm(), UiScale, "Custom ping host", "Enter a hostname or IP address to measure latency to.", Stats.PingHost);
                if (v == null) return;
                v = v.Trim();
                if (Regex.IsMatch(v, @"^[a-zA-Z0-9.\-:]{1,253}$")) { Stats.PingHost = v; Stats.Ping = -1; Invalidate(); }
                else AddToast("That doesn't look like a valid host name.", C.Red);
            });
            menu.Show(this, new Point((int)(r.X * UiScale), (int)(r.Bottom * UiScale) + 2));
        }

        // ── Toasts ──
        public void AddToast(string text, Color col, int ms = 4500)
        {
            toasts.Add(new Toast { Text = text, Col = col, Until = DateTime.Now.AddMilliseconds(ms) });
            if (toasts.Count > 5) toasts.RemoveAt(0);
            Invalidate();
        }
        void DrawToasts(Graphics g, float W, float H)
        {
            float y = H - 20;
            for (int i = toasts.Count - 1; i >= 0; i--)
            {
                var t = toasts[i];
                float w = 380;
                float th = Gx.WrapH(g, t.Text, Gx.F(12.5f), w - 30);
                float h = th + 22;
                y -= h;
                var r = new RectangleF(W - 20 - w, y, w, h);
                Gx.Box(g, new RectangleF(r.X + 2, r.Y + 4, r.Width, r.Height), 8, C.A(Color.Black, 90), Color.Empty);
                Gx.Box(g, r, 8, C.CardHi, C.Line);
                using (var b = new SolidBrush(t.Col)) g.FillRectangle(b, r.X + 1, r.Y + 6, 3, r.Height - 12);
                Gx.TWrap(g, t.Text, Gx.F(12.5f), C.Text, new RectangleF(r.X + 16, r.Y + 11, w - 30, th + 4));
                y -= 8;
            }
        }

        // ── Actions ──
        string RpFile { get { return Path.Combine(Program.DataDir, "restorepoint.txt"); } }

        async Task<bool> CreateRestorePoint()
        {
            if (Busy) return false;
            restoring = true; Invalidate();
            AddToast("Creating a restore point - this can take a minute…", C.Accent, 60000);
            Dictionary<string, object> r;
            try { r = await Task.Run(() => Engine.CreateRestorePoint()); }
            catch (Exception ex) { r = new Dictionary<string, object> { { "ok", false }, { "message", ex.Message } }; }
            restoring = false;
            toasts.RemoveAll(t => t.Text.StartsWith("Creating a restore point"));
            bool ok = r.ContainsKey("ok") && r["ok"] is bool && (bool)r["ok"];
            if (ok) { File.WriteAllText(RpFile, DateTime.Now.Ticks.ToString()); AddToast("✓ Restore point created", C.Green); }
            else AddToast("Restore point failed: " + Convert.ToString(r.ContainsKey("message") ? r["message"] : ""), C.Red, 9000);
            Invalidate();
            return ok;
        }

        async Task<bool> MaybeRestorePoint()
        {
            try
            {
                long ticks;
                if (File.Exists(RpFile) && long.TryParse(File.ReadAllText(RpFile), out ticks) && DateTime.Now - new DateTime(ticks) < TimeSpan.FromHours(12)) return true;
            }
            catch { }
            int v = Dlg.Show(FindForm(), UiScale, "Create a restore point first?",
                "A System Restore point lets you roll the whole system back if anything goes wrong. Nova also backs up every value it changes, so each tweak can be reverted on its own.",
                new[] { "Cancel", "Skip", "Create & continue" }, 2);
            if (v <= 0) return false;
            if (v == 2) await CreateRestorePoint();
            else File.WriteAllText(RpFile, DateTime.Now.Ticks.ToString());
            return true;
        }

        bool ConfirmRisky(List<Tweak> list, string verb)
        {
            var risky = list.Where(t => t.IsRisky).ToList();
            if (risky.Count == 0) return true;
            var sb = new StringBuilder("These have side effects worth knowing about:\n");
            foreach (var t in risky) sb.Append("\n•  " + t.Title + " - " + (t.Confirm ?? t.Desc) + "\n");
            return Dlg.Show(FindForm(), UiScale, verb + " " + list.Count + " tweak" + (list.Count > 1 ? "s" : "") + "?", sb.ToString(), new[] { "Cancel", verb }, 1) == 1;
        }

        async void Apply(List<string> ids)
        {
            if (Busy) return;
            var list = ids.Select(id => Catalog.Tweaks.First(t => t.Id == id)).Where(t => !t.IsAction).ToList();
            if (list.Count == 0) { AddToast("Nothing to apply.", C.Amber); return; }
            if (!ConfirmRisky(list, "Apply")) return;
            if (!await MaybeRestorePoint()) return;
            foreach (var t in list) busyIds.Add(t.Id);
            Invalidate();
            try
            {
                // Mutually exclusive tweaks (Game Mode On/Off): undo the sibling first.
                var siblings = Catalog.Tweaks.Where(o => o.Group != null && list.Any(t => t.Group == o.Group) && !list.Contains(o)).ToList();
                var results = await Task.Run(() => { Engine.Run("revert", siblings); return Engine.Run("apply", list); });
                Report(results, "Applied");
                if (list.Any(t => t.Reboot)) rebootNeeded = true;
                selected.Clear();
            }
            catch (Exception ex) { AddToast("Apply failed: " + ex.Message, C.Red, 9000); }
            busyIds.Clear();
            Invalidate();
        }

        async void Revert(List<string> ids, bool all)
        {
            if (Busy) return;
            var list = ids.Select(id => Catalog.Tweaks.First(t => t.Id == id)).Where(t => !t.IsAction).ToList();
            if (list.Count == 0) return;
            int v = Dlg.Show(FindForm(), UiScale, all ? "Revert everything?" : "Revert " + list.Count + " tweak" + (list.Count > 1 ? "s" : "") + "?",
                "Each change Nova made is restored to the value it had before. Tweaks Nova never applied are left alone.", new[] { "Cancel", "Revert" }, 1);
            if (v != 1) return;
            foreach (var t in list) busyIds.Add(t.Id);
            Invalidate();
            try
            {
                var results = await Task.Run(() => Engine.Run("revert", list));
                int skipped = results.Count(r => r.Skipped);
                var done = results.Where(r => !r.Skipped).ToList();
                Report(done, "Reverted");
                if (done.Count == 0) AddToast("Nothing to revert - Nova hasn't applied " + (list.Count == 1 ? "this tweak." : "any of these."), C.Amber);
                selected.Clear();
            }
            catch (Exception ex) { AddToast("Revert failed: " + ex.Message, C.Red, 9000); }
            busyIds.Clear();
            Invalidate();
        }

        void Report(List<Result> results, string verb)
        {
            int ok = 0;
            foreach (var r in results)
            {
                if (r.Ok) ok++;
                else
                {
                    var t = Catalog.Tweaks.FirstOrDefault(x => x.Id == r.Id);
                    string err = r.Errors ?? "unknown error";
                    if (err.Length > 260) err = err.Substring(0, 260) + "…";
                    AddToast((t != null ? t.Title : r.Id) + ": " + err, C.Red, 10000);
                }
            }
            if (ok > 0) AddToast("✓ " + verb + " " + ok + " tweak" + (ok > 1 ? "s" : ""), C.Green);
        }

        async void RunAction(string id)
        {
            if (Busy) return;
            var t = Catalog.Tweaks.First(x => x.Id == id);
            if ((t.Confirm != null || t.Warn) && Dlg.Show(FindForm(), UiScale, t.Title, t.Confirm ?? t.Desc, new[] { "Cancel", "Run" }, 1) != 1) return;
            busyIds.Add(id); Invalidate();
            try
            {
                var r = (await Task.Run(() => Engine.Run("run", new[] { t }))).FirstOrDefault();
                if (r != null && r.Ok) AddToast("✓ " + t.Title + (string.IsNullOrEmpty(r.Message) ? "" : " - " + r.Message), C.Green);
                else AddToast(t.Title + " failed: " + (r != null ? r.Errors : "no result"), C.Red, 9000);
                if (t.Reboot) rebootNeeded = true;
            }
            catch (Exception ex) { AddToast("Failed: " + ex.Message, C.Red); }
            busyIds.Remove(id); Invalidate();
        }

        void RestartPc()
        {
            if (Dlg.Show(FindForm(), UiScale, "Restart now?", "Save your work in other apps first. Windows will restart in 5 seconds.", new[] { "Cancel", "Restart" }, 1) != 1) return;
            Process.Start(new ProcessStartInfo("shutdown.exe", "/r /t 5") { CreateNoWindow = true, UseShellExecute = false });
        }

#if DEVTEST
        public static void RenderToFile(string file, string what)
        {
            Catalog.Load();
            Stats.LoadInfo();
            Stats.Start();
            Thread.Sleep(3500);
            var ui = new Ui(1f);
            string[] parts = what.Split(':');
            ui.page = parts[0];
            if (parts.Length > 1) foreach (var id in parts[1].Split(',')) ui.selected.Add(id);
            if (parts.Length > 2) ui.rebootNeeded = true;
            ui.AddToast("✓ Applied 3 tweaks", C.Green);
            using (var bmp = new Bitmap(1240, 800))
            using (var g = Graphics.FromImage(bmp))
            {
                ui.Draw(g, 1240, 800);
                bmp.Save(file, System.Drawing.Imaging.ImageFormat.Png);
            }
        }
#endif
    }

    class DarkMenuColors : ProfessionalColorTable
    {
        public override Color MenuItemSelected { get { return C.CardHi; } }
        public override Color MenuItemBorder { get { return C.Line2; } }
        public override Color MenuBorder { get { return C.Line; } }
        public override Color ToolStripDropDownBackground { get { return C.Bg2; } }
        public override Color MenuItemSelectedGradientBegin { get { return C.CardHi; } }
        public override Color MenuItemSelectedGradientEnd { get { return C.CardHi; } }
        public override Color ImageMarginGradientBegin { get { return C.Bg2; } }
        public override Color ImageMarginGradientMiddle { get { return C.Bg2; } }
        public override Color ImageMarginGradientEnd { get { return C.Bg2; } }
    }

    // ───────────────────────── Dark dialog ─────────────────────────
    class Dlg : Form
    {
        readonly string title, body;
        readonly string[] buttons;
        readonly int primary;
        readonly float s;
        readonly TextBox input;
        int hover = -1, result = -1;
        readonly List<RectangleF> btnRects = new List<RectangleF>();
        float bodyH;
        const float W = 480;

        Dlg(float UiScale, string title, string body, string[] buttons, int primary, string inputValue)
        {
            s = UiScale; this.title = title; this.body = body; this.buttons = buttons; this.primary = primary;
            FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false;
            BackColor = C.Bg2; KeyPreview = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            using (var g = CreateGraphics()) { g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit; bodyH = Gx.WrapH(g, body, Gx.F(13), W - 48); }
            float h = 22 + 30 + bodyH + 24 + (inputValue != null ? 44 : 0) + 34 + 22;
            ClientSize = new Size((int)(W * s), (int)(h * s));
            if (inputValue != null)
            {
                input = new TextBox
                {
                    Text = inputValue, BackColor = C.Bg, ForeColor = C.Text, BorderStyle = BorderStyle.FixedSingle,
                    Font = new Font("Segoe UI", 10f), Location = new Point((int)(24 * s), (int)((52 + bodyH + 14) * s)), Width = (int)((W - 48) * s)
                };
                Controls.Add(input);
            }
        }

        public static int Show(IWin32Window owner, float UiScale, string title, string body, string[] buttons, int primary)
        {
            using (var d = new Dlg(UiScale, title, body, buttons, primary, null)) { d.ShowDialog(owner); return d.result; }
        }
        public static string Input(IWin32Window owner, float UiScale, string title, string body, string value)
        {
            using (var d = new Dlg(UiScale, title, body, new[] { "Cancel", "OK" }, 1, value))
            {
                d.ShowDialog(owner);
                return d.result == 1 ? d.input.Text : null;
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) { result = 0; Close(); }
            else if (e.KeyCode == Keys.Enter) { result = primary; Close(); }
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.ScaleTransform(s, s);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            float w = ClientSize.Width / s, h = ClientSize.Height / s;
            g.Clear(C.Bg2);
            using (var p = new Pen(C.Line2)) g.DrawRectangle(p, 0, 0, w - 1, h - 1);
            Gx.T(g, title, Gx.F(17, true), C.Text, 24, 22);
            Gx.TWrap(g, body, Gx.F(13), C.Muted, new RectangleF(24, 54, W - 48, bodyH + 6));
            btnRects.Clear();
            float x = w - 24;
            var rects = new RectangleF[buttons.Length];
            for (int i = buttons.Length - 1; i >= 0; i--)
            {
                float bw = Gx.TW(g, buttons[i], Gx.F(12.5f)) + 30;
                x -= bw;
                rects[i] = new RectangleF(x, h - 22 - 32, bw, 32);
                x -= 8;
            }
            for (int i = 0; i < buttons.Length; i++)
            {
                bool pr = i == primary, hv = i == hover;
                Gx.Box(g, rects[i], 8, pr ? (hv ? C.Accent : C.Accent2) : (hv ? C.CardHi : C.Card), pr ? C.Accent : C.Line);
                Gx.T(g, buttons[i], Gx.F(12.5f), pr ? Color.White : C.Text, rects[i].X + 15, rects[i].Y + 8);
                btnRects.Add(rects[i]);
            }
        }
        int BtnAt(Point p) { var q = new PointF(p.X / s, p.Y / s); for (int i = 0; i < btnRects.Count; i++) if (btnRects[i].Contains(q)) return i; return -1; }
        protected override void OnMouseMove(MouseEventArgs e) { int h = BtnAt(e.Location); Cursor = h >= 0 ? Cursors.Hand : Cursors.Default; if (h != hover) { hover = h; Invalidate(); } }
        protected override void OnMouseClick(MouseEventArgs e) { int h = BtnAt(e.Location); if (h >= 0) { result = h; Close(); } }
    }
}
