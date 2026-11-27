// Builds the Nova Optimizer MSI using Windows' own msi.dll (no WiX needed).
//   MsiBuilder art <outDir>                          -> nova.ico, banner.bmp, dialog.bmp
//   MsiBuilder msi <out.msi> <stageDir> <artDir> <version>
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

static class MsiBuilder
{
    // ───────── msi.dll ─────────
    [DllImport("msi.dll", CharSet = CharSet.Unicode)] static extern uint MsiOpenDatabase(string path, IntPtr persist, out IntPtr h);
    [DllImport("msi.dll", CharSet = CharSet.Unicode)] static extern uint MsiDatabaseOpenView(IntPtr db, string query, out IntPtr view);
    [DllImport("msi.dll")] static extern uint MsiViewExecute(IntPtr view, IntPtr rec);
    [DllImport("msi.dll")] static extern uint MsiViewClose(IntPtr view);
    [DllImport("msi.dll")] static extern uint MsiCloseHandle(IntPtr h);
    [DllImport("msi.dll")] static extern IntPtr MsiCreateRecord(uint n);
    [DllImport("msi.dll", CharSet = CharSet.Unicode)] static extern uint MsiRecordSetString(IntPtr r, uint f, string v);
    [DllImport("msi.dll")] static extern uint MsiRecordSetInteger(IntPtr r, uint f, int v);
    [DllImport("msi.dll", CharSet = CharSet.Unicode)] static extern uint MsiRecordSetStream(IntPtr r, uint f, string path);
    [DllImport("msi.dll")] static extern uint MsiDatabaseCommit(IntPtr db);
    [DllImport("msi.dll", CharSet = CharSet.Unicode)] static extern uint MsiGetSummaryInformation(IntPtr db, string path, uint updates, out IntPtr h);
    [DllImport("msi.dll", CharSet = CharSet.Unicode)] static extern uint MsiSummaryInfoSetProperty(IntPtr h, uint pid, uint type, int iv, ref long ft, string sv);
    [DllImport("msi.dll")] static extern uint MsiSummaryInfoPersist(IntPtr h);
    [DllImport("msi.dll")] static extern IntPtr MsiGetLastErrorRecord();
    [DllImport("msi.dll", CharSet = CharSet.Unicode)] static extern uint MsiFormatRecord(IntPtr inst, IntPtr rec, StringBuilder buf, ref uint len);

    static IntPtr db;

    static void Check(uint rc, string what)
    {
        if (rc == 0) return;
        string extra = "";
        IntPtr er = MsiGetLastErrorRecord();
        if (er != IntPtr.Zero) { var sb = new StringBuilder(1024); uint len = 1024; MsiFormatRecord(IntPtr.Zero, er, sb, ref len); extra = sb.ToString(); MsiCloseHandle(er); }
        throw new Exception("MSI error " + rc + " in: " + what + " " + extra);
    }
    static void Exec(string sql)
    {
        IntPtr v; Check(MsiDatabaseOpenView(db, sql, out v), sql);
        Check(MsiViewExecute(v, IntPtr.Zero), sql);
        MsiViewClose(v); MsiCloseHandle(v);
    }
    static void Ins(string table, string cols, params object[] vals)
    {
        var names = cols.Split(',').Select(c => "`" + c.Trim() + "`");
        string sql = "INSERT INTO `" + table + "` (" + string.Join(",", names) + ") VALUES (" + string.Join(",", vals.Select(x => "?")) + ")";
        IntPtr rec = MsiCreateRecord((uint)vals.Length);
        for (int i = 0; i < vals.Length; i++)
        {
            object o = vals[i];
            uint f = (uint)(i + 1);
            if (o == null) continue;
            if (o is int) MsiRecordSetInteger(rec, f, (int)o);
            else if (o is FileInfo) Check(MsiRecordSetStream(rec, f, ((FileInfo)o).FullName), "stream");
            else MsiRecordSetString(rec, f, o.ToString());
        }
        IntPtr v; Check(MsiDatabaseOpenView(db, sql, out v), sql);
        Check(MsiViewExecute(v, rec), sql + " [" + string.Join("|", vals.Select(x => Convert.ToString(x))) + "]");
        MsiViewClose(v); MsiCloseHandle(v); MsiCloseHandle(rec);
    }

    static int Main(string[] args)
    {
        try
        {
            if (args[0] == "art") { Art(args[1]); return 0; }
            if (args[0] == "msi") { Build(args[1], args[2], args[3], args[4]); return 0; }
            Console.Error.WriteLine("usage: art <dir> | msi <out> <stage> <art> <version>");
            return 2;
        }
        catch (Exception ex) { Console.Error.WriteLine("ERROR: " + ex.Message); return 1; }
    }

    // ───────── Artwork ─────────
    static readonly Color Navy = Color.FromArgb(11, 16, 25), Navy2 = Color.FromArgb(26, 36, 64), Accent = Color.FromArgb(107, 124, 255), Violet = Color.FromArgb(155, 107, 255);

    static void Logo(Graphics g, float x, float y, float size)
    {
        var r = new RectangleF(x, y, size, size);
        float rad = size * 0.26f, d = rad * 2;
        using (var p = new GraphicsPath())
        {
            p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure();
            using (var b = new LinearGradientBrush(new RectangleF(r.X - 1, r.Y - 1, r.Width + 2, r.Height + 2), Accent, Violet, 45f)) g.FillPath(b, p);
        }
        using (var f = new Font("Segoe UI", size * 0.62f, FontStyle.Bold | FontStyle.Italic, GraphicsUnit.Pixel))
        using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            g.DrawString("N", f, Brushes.White, new RectangleF(r.X - size * 0.03f, r.Y - size * 0.02f, r.Width, r.Height), sf);
    }
    static Graphics G(Bitmap b)
    {
        var g = Graphics.FromImage(b);
        g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        return g;
    }

    static void Art(string dir)
    {
        Directory.CreateDirectory(dir);
        // Icon: BMP frames for small sizes, PNG for 256.
        var sizes = new[] { 16, 24, 32, 48, 64, 256 };
        var frames = new List<byte[]>();
        foreach (int s in sizes)
        {
            using (var bmp = new Bitmap(s, s, PixelFormat.Format32bppArgb))
            {
                using (var g = G(bmp)) { g.Clear(Color.Transparent); Logo(g, 0, 0, s); }
                frames.Add(s == 256 ? Png(bmp) : DibFrame(bmp));
            }
        }
        using (var ms = new MemoryStream())
        using (var w = new BinaryWriter(ms))
        {
            w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i])); w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                w.Write((byte)0); w.Write((byte)0); w.Write((short)1); w.Write((short)32);
                w.Write(frames[i].Length); w.Write(offset); offset += frames[i].Length;
            }
            foreach (var f in frames) w.Write(f);
            File.WriteAllBytes(Path.Combine(dir, "nova.ico"), ms.ToArray());
        }

        // Banner 493x58 (top of the folder / progress dialogs)
        using (var bmp = new Bitmap(493, 58, PixelFormat.Format24bppRgb))
        {
            using (var g = G(bmp))
            {
                using (var b = new LinearGradientBrush(new Rectangle(0, 0, 493, 58), Navy, Navy2, 0f)) g.FillRectangle(b, 0, 0, 493, 58);
                Logo(g, 440, 11, 36);
            }
            bmp.Save(Path.Combine(dir, "banner.bmp"), ImageFormat.Bmp);
        }
        // Welcome / finish background 493x312: brand panel on the left, white on the right.
        using (var bmp = new Bitmap(493, 312, PixelFormat.Format24bppRgb))
        {
            using (var g = G(bmp))
            {
                g.Clear(Color.White);
                using (var b = new LinearGradientBrush(new Rectangle(0, 0, 164, 312), Navy2, Navy, 90f)) g.FillRectangle(b, 0, 0, 164, 312);
                var rnd = new Random(3);
                using (var sb = new SolidBrush(Color.FromArgb(90, 159, 176, 255)))
                    for (int i = 0; i < 40; i++) g.FillEllipse(sb, rnd.Next(0, 164), rnd.Next(0, 312), 2, 2);
                Logo(g, 50, 92, 64);
                using (var f = new Font("Segoe UI Semibold", 15, GraphicsUnit.Pixel))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center })
                {
                    g.DrawString("Nova Optimizer", f, Brushes.White, new RectangleF(0, 170, 164, 24), sf);
                    using (var f2 = new Font("Segoe UI", 11, GraphicsUnit.Pixel))
                    using (var b2 = new SolidBrush(Color.FromArgb(150, 160, 190)))
                        g.DrawString("Windows optimization panel", f2, b2, new RectangleF(0, 194, 164, 20), sf);
                }
            }
            bmp.Save(Path.Combine(dir, "dialog.bmp"), ImageFormat.Bmp);
        }
    }
    static byte[] Png(Bitmap b) { using (var ms = new MemoryStream()) { b.Save(ms, ImageFormat.Png); return ms.ToArray(); } }
    static byte[] DibFrame(Bitmap b)
    {
        int w = b.Width, h = b.Height, maskRow = ((w + 31) / 32) * 4;
        using (var ms = new MemoryStream())
        using (var wr = new BinaryWriter(ms))
        {
            wr.Write(40); wr.Write(w); wr.Write(h * 2); wr.Write((short)1); wr.Write((short)32); wr.Write(0);
            wr.Write(w * h * 4 + maskRow * h); wr.Write(0); wr.Write(0); wr.Write(0); wr.Write(0);
            for (int y = h - 1; y >= 0; y--)
                for (int x = 0; x < w; x++) { var c = b.GetPixel(x, y); wr.Write(c.B); wr.Write(c.G); wr.Write(c.R); wr.Write(c.A); }
            wr.Write(new byte[maskRow * h]);
            return ms.ToArray();
        }
    }

    // ───────── MSI ─────────
    static string Guid() { return "{" + System.Guid.NewGuid().ToString().ToUpper() + "}"; }
    const string UpgradeCode = "{6E3B1F42-8C1D-4A57-9E0B-5B7F2A9C4D11}";
    const string MainComponentId = "{0B7A6C44-2E5D-4F1B-8A3C-9D2E1F4A7B60}";
    const string DesktopComponentId = "{C1D2E3F4-A5B6-4C7D-8E9F-0A1B2C3D4E5F}";

    static void Build(string outMsi, string stage, string art, string version)
    {
        if (File.Exists(outMsi)) File.Delete(outMsi);
        string work = Path.Combine(Path.GetTempPath(), "novamsi-" + System.Guid.NewGuid().ToString("N").Substring(0, 8));
        Directory.CreateDirectory(work);

        var files = new[]
        {
            new { Key = "NovaOptimizer.exe", Name = "NOVAOP~1.EXE|NovaOptimizer.exe" },
            new { Key = "engine.ps1", Name = "engine.ps1" },
            new { Key = "catalog.json", Name = "CATALO~1.JSO|catalog.json" },
        };

        // Cabinet (file names in the cab = File table keys)
        var ddf = new StringBuilder();
        ddf.AppendLine(".OPTION EXPLICIT");
        ddf.AppendLine(".Set CabinetNameTemplate=nova.cab");
        ddf.AppendLine(".Set DiskDirectoryTemplate=\"" + work + "\"");
        ddf.AppendLine(".Set Cabinet=on");
        ddf.AppendLine(".Set Compress=on");
        ddf.AppendLine(".Set CompressionType=MSZIP");
        ddf.AppendLine(".Set MaxDiskSize=0");
        ddf.AppendLine(".Set RptFileName=\"" + Path.Combine(work, "setup.rpt") + "\"");
        ddf.AppendLine(".Set InfFileName=\"" + Path.Combine(work, "setup.inf") + "\"");
        foreach (var f in files) ddf.AppendLine("\"" + Path.Combine(stage, f.Key) + "\" \"" + f.Key + "\"");
        string ddfPath = Path.Combine(work, "nova.ddf");
        File.WriteAllText(ddfPath, ddf.ToString(), Encoding.ASCII);
        var psi = new ProcessStartInfo("makecab.exe", "/F \"" + ddfPath + "\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, WorkingDirectory = work };
        using (var p = Process.Start(psi)) { p.StandardOutput.ReadToEnd(); p.WaitForExit(); if (p.ExitCode != 0) throw new Exception("makecab failed"); }
        string cab = Path.Combine(work, "nova.cab");

        Check(MsiOpenDatabase(outMsi, (IntPtr)3, out db), "create database");
        CreateTables();

        string productCode = Guid();
        // ── Properties ──
        var props = new Dictionary<string, string>
        {
            { "ProductCode", productCode }, { "ProductName", "Nova Optimizer" }, { "ProductVersion", version },
            { "ProductLanguage", "1033" }, { "Manufacturer", "Nova" }, { "UpgradeCode", UpgradeCode },
            { "ALLUSERS", "1" }, { "ARPNOMODIFY", "1" }, { "ARPNOREPAIR", "1" }, { "ARPPRODUCTICON", "NovaIcon.exe" },
            { "ARPCOMMENTS", "Windows optimization panel" }, { "DefaultUIFont", "DlgFont" }, { "ErrorDialog", "ErrorDlg" },
            { "INSTALLDESKTOPSHORTCUT", "1" }, { "_BrowseProperty", "INSTALLDIR" },
            { "SecureCustomProperties", "OLDERVERSIONFOUND;INSTALLDESKTOPSHORTCUT" },
        };
        foreach (var kv in props) Ins("Property", "Property,Value", kv.Key, kv.Value);

        // ── Directories ──
        Ins("Directory", "Directory,Directory_Parent,DefaultDir", "TARGETDIR", null, "SourceDir");
        Ins("Directory", "Directory,Directory_Parent,DefaultDir", "ProgramFiles64Folder", "TARGETDIR", "PFiles");
        Ins("Directory", "Directory,Directory_Parent,DefaultDir", "INSTALLDIR", "ProgramFiles64Folder", "NOVAOP~1|Nova Optimizer");
        Ins("Directory", "Directory,Directory_Parent,DefaultDir", "DesktopFolder", "TARGETDIR", "Desktop");
        Ins("Directory", "Directory,Directory_Parent,DefaultDir", "ProgramMenuFolder", "TARGETDIR", "Programs");

        // ── Feature / components / files ──
        Ins("Feature", "Feature,Feature_Parent,Title,Description,Display,Level,Directory_,Attributes", "Main", null, "Nova Optimizer", "The Nova Optimizer app", 1, 1, "INSTALLDIR", 0);
        Ins("Component", "Component,ComponentId,Directory_,Attributes,Condition,KeyPath", "MainExe", MainComponentId, "INSTALLDIR", 256, null, "NovaOptimizer.exe");
        Ins("Component", "Component,ComponentId,Directory_,Attributes,Condition,KeyPath", "DesktopShortcut", DesktopComponentId, "INSTALLDIR", 256 + 4, "INSTALLDESKTOPSHORTCUT", "RegDesktop");
        Ins("FeatureComponents", "Feature_,Component_", "Main", "MainExe");
        Ins("FeatureComponents", "Feature_,Component_", "Main", "DesktopShortcut");
        int seq = 1;
        foreach (var f in files)
        {
            var fi = new FileInfo(Path.Combine(stage, f.Key));
            string ver = f.Key.EndsWith(".exe") ? FileVersionInfo.GetVersionInfo(fi.FullName).FileVersion : null;
            Ins("File", "File,Component_,FileName,FileSize,Version,Language,Attributes,Sequence", f.Key, "MainExe", f.Name, (int)fi.Length, ver, ver != null ? "0" : null, 0, seq++);
        }
        Ins("Media", "DiskId,LastSequence,DiskPrompt,Cabinet,VolumeLabel,Source", 1, files.Length, null, "#nova.cab", null, null);
        Ins("_Streams", "Name,Data", "nova.cab", new FileInfo(cab));
        Ins("Registry", "Registry,Root,Key,Name,Value,Component_", "RegDesktop", 2, @"Software\Nova Optimizer", "DesktopShortcut", "1", "DesktopShortcut");
        Ins("Shortcut", "Shortcut,Directory_,Name,Component_,Target,Arguments,Description,Hotkey,Icon_,IconIndex,ShowCmd,WkDir",
            "DesktopSC", "DesktopFolder", "NOVAOP~1|Nova Optimizer", "DesktopShortcut", "[#NovaOptimizer.exe]", null, "Optimize Windows", null, null, null, null, "INSTALLDIR");
        Ins("Shortcut", "Shortcut,Directory_,Name,Component_,Target,Arguments,Description,Hotkey,Icon_,IconIndex,ShowCmd,WkDir",
            "StartMenuSC", "ProgramMenuFolder", "NOVAOP~1|Nova Optimizer", "MainExe", "[#NovaOptimizer.exe]", null, "Optimize Windows", null, null, null, null, "INSTALLDIR");
        Ins("Icon", "Name,Data", "NovaIcon.exe", new FileInfo(Path.Combine(stage, "NovaOptimizer.exe")));
        Ins("Binary", "Name,Data", "Banner", new FileInfo(Path.Combine(art, "banner.bmp")));
        Ins("Binary", "Name,Data", "DlgBg", new FileInfo(Path.Combine(art, "dialog.bmp")));

        // ── Upgrades: any earlier build is removed first ──
        Ins("Upgrade", "UpgradeCode,VersionMin,VersionMax,Language,Attributes,Remove,ActionProperty", UpgradeCode, "0.0.0", version, null, 256 + 512, null, "OLDERVERSIONFOUND");

        // ── Sequences ──
        var exec = new object[]
        {
            "FindRelatedProducts", null, 25, "LaunchConditions", null, 100, "CostInitialize", null, 800, "FileCost", null, 900,
            "CostFinalize", null, 1000, "MigrateFeatureStates", null, 1200, "InstallValidate", null, 1400, "RemoveExistingProducts", null, 1401,
            "InstallInitialize", null, 1500, "ProcessComponents", null, 1600, "UnpublishFeatures", null, 1800,
            "RemoveRegistryValues", null, 2600, "RemoveShortcuts", null, 3200, "RemoveFiles", null, 3500, "RemoveFolders", null, 3600,
            "CreateFolders", null, 3700, "InstallFiles", null, 4000, "CreateShortcuts", null, 4500, "WriteRegistryValues", null, 5000,
            "RegisterUser", null, 6000, "RegisterProduct", null, 6100, "PublishFeatures", null, 6300, "PublishProduct", null, 6400,
            "InstallFinalize", null, 6600,
        };
        for (int i = 0; i < exec.Length; i += 3) Ins("InstallExecuteSequence", "Action,Condition,Sequence", exec[i], exec[i + 1], exec[i + 2]);
        var ui = new object[]
        {
            "FindRelatedProducts", null, 25, "LaunchConditions", null, 100, "CostInitialize", null, 800, "FileCost", null, 900,
            "CostFinalize", null, 1000, "MigrateFeatureStates", null, 1200,
            "WelcomeDlg", "NOT Installed", 1297, "MaintenanceDlg", "Installed AND NOT REMOVE", 1298, "ProgressDlg", null, 1299,
            "ExecuteAction", null, 1300, "ExitDialog", null, -1, "UserExit", null, -2, "FatalError", null, -3,
        };
        for (int i = 0; i < ui.Length; i += 3) Ins("InstallUISequence", "Action,Condition,Sequence", ui[i], ui[i + 1], ui[i + 2]);
        var actionText = new[,]
        {
            { "InstallValidate", "Validating install", null }, { "RemoveExistingProducts", "Removing the previous version", null },
            { "InstallFiles", "Copying new files", "File: [1]" }, { "RemoveFiles", "Removing files", "File: [1]" },
            { "CreateShortcuts", "Creating shortcuts", "Shortcut: [1]" }, { "RemoveShortcuts", "Removing shortcuts", "Shortcut: [1]" },
            { "WriteRegistryValues", "Writing registry values", null }, { "RemoveRegistryValues", "Removing registry values", null },
            { "RegisterProduct", "Registering product", null }, { "PublishProduct", "Publishing product information", null },
            { "PublishFeatures", "Publishing features", null }, { "UnpublishFeatures", "Unpublishing features", null },
        };
        for (int i = 0; i < actionText.GetLength(0); i++) Ins("ActionText", "Action,Description,Template", actionText[i, 0], actionText[i, 1], actionText[i, 2]);

        BuildUi();

        // ── Summary information ──
        IntPtr si; Check(MsiGetSummaryInformation(db, null, 20, out si), "summary");
        long ft = DateTime.Now.ToFileTime();
        SetSum(si, 1, 2, 1252, null, ft);            // codepage
        SetSum(si, 2, 30, 0, "Installation Database", ft);
        SetSum(si, 3, 30, 0, "Nova Optimizer", ft);
        SetSum(si, 4, 30, 0, "Nova", ft);
        SetSum(si, 5, 30, 0, "Installer, Optimizer", ft);
        SetSum(si, 6, 30, 0, "Installs Nova Optimizer " + version, ft);
        SetSum(si, 7, 30, 0, "x64;1033", ft);
        SetSum(si, 9, 30, 0, Guid(), ft);            // package code
        SetSum(si, 12, 64, 0, null, ft);
        SetSum(si, 13, 64, 0, null, ft);
        SetSum(si, 14, 3, 200, null, ft);            // schema 200 (x64)
        SetSum(si, 15, 3, 2, null, ft);              // compressed, long names
        SetSum(si, 18, 30, 0, "Nova MSI Builder", ft);
        SetSum(si, 19, 3, 2, null, ft);
        Check(MsiSummaryInfoPersist(si), "persist summary");
        MsiCloseHandle(si);

        Check(MsiDatabaseCommit(db), "commit");
        MsiCloseHandle(db);
        try { Directory.Delete(work, true); } catch { }
        Console.WriteLine("Built " + outMsi + " (" + new FileInfo(outMsi).Length / 1024 + " KB)");
    }
    static void SetSum(IntPtr si, uint pid, uint type, int iv, string sv, long ft) { Check(MsiSummaryInfoSetProperty(si, pid, type, iv, ref ft, sv), "summary " + pid); }

    static void CreateTables()
    {
        Exec("CREATE TABLE `Property` (`Property` CHAR(72) NOT NULL, `Value` LONGCHAR NOT NULL LOCALIZABLE PRIMARY KEY `Property`)");
        Exec("CREATE TABLE `Directory` (`Directory` CHAR(72) NOT NULL, `Directory_Parent` CHAR(72), `DefaultDir` CHAR(255) NOT NULL LOCALIZABLE PRIMARY KEY `Directory`)");
        Exec("CREATE TABLE `Feature` (`Feature` CHAR(38) NOT NULL, `Feature_Parent` CHAR(38), `Title` CHAR(64) LOCALIZABLE, `Description` CHAR(255) LOCALIZABLE, `Display` SHORT, `Level` SHORT NOT NULL, `Directory_` CHAR(72), `Attributes` SHORT NOT NULL PRIMARY KEY `Feature`)");
        Exec("CREATE TABLE `Component` (`Component` CHAR(72) NOT NULL, `ComponentId` CHAR(38), `Directory_` CHAR(72) NOT NULL, `Attributes` SHORT NOT NULL, `Condition` CHAR(255), `KeyPath` CHAR(72) PRIMARY KEY `Component`)");
        Exec("CREATE TABLE `FeatureComponents` (`Feature_` CHAR(38) NOT NULL, `Component_` CHAR(72) NOT NULL PRIMARY KEY `Feature_`, `Component_`)");
        Exec("CREATE TABLE `File` (`File` CHAR(72) NOT NULL, `Component_` CHAR(72) NOT NULL, `FileName` CHAR(255) NOT NULL LOCALIZABLE, `FileSize` LONG NOT NULL, `Version` CHAR(72), `Language` CHAR(20), `Attributes` SHORT, `Sequence` SHORT NOT NULL PRIMARY KEY `File`)");
        Exec("CREATE TABLE `Media` (`DiskId` SHORT NOT NULL, `LastSequence` SHORT NOT NULL, `DiskPrompt` CHAR(64) LOCALIZABLE, `Cabinet` CHAR(255), `VolumeLabel` CHAR(32), `Source` CHAR(72) PRIMARY KEY `DiskId`)");
        Exec("CREATE TABLE `Registry` (`Registry` CHAR(72) NOT NULL, `Root` SHORT NOT NULL, `Key` CHAR(255) NOT NULL LOCALIZABLE, `Name` CHAR(255) LOCALIZABLE, `Value` LONGCHAR LOCALIZABLE, `Component_` CHAR(72) NOT NULL PRIMARY KEY `Registry`)");
        Exec("CREATE TABLE `Shortcut` (`Shortcut` CHAR(72) NOT NULL, `Directory_` CHAR(72) NOT NULL, `Name` CHAR(128) NOT NULL LOCALIZABLE, `Component_` CHAR(72) NOT NULL, `Target` CHAR(72) NOT NULL, `Arguments` CHAR(255), `Description` CHAR(255) LOCALIZABLE, `Hotkey` SHORT, `Icon_` CHAR(72), `IconIndex` SHORT, `ShowCmd` SHORT, `WkDir` CHAR(72) PRIMARY KEY `Shortcut`)");
        Exec("CREATE TABLE `Icon` (`Name` CHAR(72) NOT NULL, `Data` OBJECT NOT NULL PRIMARY KEY `Name`)");
        Exec("CREATE TABLE `Binary` (`Name` CHAR(72) NOT NULL, `Data` OBJECT NOT NULL PRIMARY KEY `Name`)");
        Exec("CREATE TABLE `Upgrade` (`UpgradeCode` CHAR(38) NOT NULL, `VersionMin` CHAR(20), `VersionMax` CHAR(20), `Language` CHAR(255), `Attributes` LONG NOT NULL, `Remove` CHAR(255), `ActionProperty` CHAR(72) NOT NULL PRIMARY KEY `UpgradeCode`, `VersionMin`, `VersionMax`, `Language`, `Attributes`)");
        Exec("CREATE TABLE `InstallExecuteSequence` (`Action` CHAR(72) NOT NULL, `Condition` CHAR(255), `Sequence` SHORT PRIMARY KEY `Action`)");
        Exec("CREATE TABLE `InstallUISequence` (`Action` CHAR(72) NOT NULL, `Condition` CHAR(255), `Sequence` SHORT PRIMARY KEY `Action`)");
        Exec("CREATE TABLE `ActionText` (`Action` CHAR(72) NOT NULL, `Description` CHAR(64) LOCALIZABLE, `Template` CHAR(128) LOCALIZABLE PRIMARY KEY `Action`)");
        Exec("CREATE TABLE `Dialog` (`Dialog` CHAR(72) NOT NULL, `HCentering` SHORT NOT NULL, `VCentering` SHORT NOT NULL, `Width` SHORT NOT NULL, `Height` SHORT NOT NULL, `Attributes` LONG, `Title` CHAR(128) LOCALIZABLE, `Control_First` CHAR(50) NOT NULL, `Control_Default` CHAR(50), `Control_Cancel` CHAR(50) PRIMARY KEY `Dialog`)");
        Exec("CREATE TABLE `Control` (`Dialog_` CHAR(72) NOT NULL, `Control` CHAR(50) NOT NULL, `Type` CHAR(20) NOT NULL, `X` SHORT NOT NULL, `Y` SHORT NOT NULL, `Width` SHORT NOT NULL, `Height` SHORT NOT NULL, `Attributes` LONG, `Property` CHAR(50), `Text` LONGCHAR LOCALIZABLE, `Control_Next` CHAR(50), `Help` CHAR(50) LOCALIZABLE PRIMARY KEY `Dialog_`, `Control`)");
        Exec("CREATE TABLE `ControlEvent` (`Dialog_` CHAR(72) NOT NULL, `Control_` CHAR(50) NOT NULL, `Event` CHAR(50) NOT NULL, `Argument` CHAR(255) NOT NULL, `Condition` CHAR(255), `Ordering` SHORT PRIMARY KEY `Dialog_`, `Control_`, `Event`, `Argument`, `Condition`)");
        Exec("CREATE TABLE `ControlCondition` (`Dialog_` CHAR(72) NOT NULL, `Control_` CHAR(50) NOT NULL, `Action` CHAR(50) NOT NULL, `Condition` CHAR(255) NOT NULL PRIMARY KEY `Dialog_`, `Control_`, `Action`, `Condition`)");
        Exec("CREATE TABLE `EventMapping` (`Dialog_` CHAR(72) NOT NULL, `Control_` CHAR(50) NOT NULL, `Event` CHAR(50) NOT NULL, `Attribute` CHAR(50) NOT NULL PRIMARY KEY `Dialog_`, `Control_`, `Event`)");
        Exec("CREATE TABLE `TextStyle` (`TextStyle` CHAR(72) NOT NULL, `FaceName` CHAR(32) NOT NULL, `Size` SHORT NOT NULL, `Color` LONG, `StyleBits` SHORT PRIMARY KEY `TextStyle`)");
        Exec("CREATE TABLE `UIText` (`Key` CHAR(72) NOT NULL, `Text` CHAR(255) LOCALIZABLE PRIMARY KEY `Key`)");
        Exec("CREATE TABLE `CheckBox` (`Property` CHAR(72) NOT NULL, `Value` CHAR(64) PRIMARY KEY `Property`)");
    }

    // ───────── Installer dialogs ─────────
    const int VIS = 1, EN = 2, SUNKEN = 4, INDIRECT = 8, TRANSPARENT = 65536, NOPREFIX = 131072;
    const int TXT = VIS | EN | TRANSPARENT | NOPREFIX;
    static void Dialog(string name, int w, int h, int attrs, string first, string def, string cancel)
    { Ins("Dialog", "Dialog,HCentering,VCentering,Width,Height,Attributes,Title,Control_First,Control_Default,Control_Cancel", name, 50, 50, w, h, attrs, "[ProductName] Setup", first, def, cancel); }
    static void Ctl(string dlg, string name, string type, int x, int y, int w, int h, int attrs, string prop, string text, string next)
    { Ins("Control", "Dialog_,Control,Type,X,Y,Width,Height,Attributes,Property,Text,Control_Next,Help", dlg, name, type, x, y, w, h, attrs, prop, text, next, null); }
    static void Ev(string dlg, string ctl, string ev, string arg, int order, string cond = "1")
    { Ins("ControlEvent", "Dialog_,Control_,Event,Argument,Condition,Ordering", dlg, ctl, ev, arg, cond, order); }
    static void Banner(string dlg, string title, string desc)
    {
        Ctl(dlg, "BannerBmp", "Bitmap", 0, 0, 370, 44, VIS, null, "Banner", null);
        Ctl(dlg, "BannerTitle", "Text", 15, 7, 290, 15, TXT, null, "{\\BannerTitle}" + title, null);
        Ctl(dlg, "BannerDesc", "Text", 22, 23, 290, 16, TXT, null, "{\\BannerText}" + desc, null);
        Ctl(dlg, "BannerLine", "Line", 0, 44, 370, 0, VIS, null, null, null);
        Ctl(dlg, "BottomLine", "Line", 0, 234, 370, 0, VIS, null, null, null);
    }

    static void BuildUi()
    {
        Ins("TextStyle", "TextStyle,FaceName,Size,Color,StyleBits", "DlgFont", "Segoe UI", 9, null, 0);
        Ins("TextStyle", "TextStyle,FaceName,Size,Color,StyleBits", "DlgTitle", "Segoe UI", 14, 0x401A0F, 1);
        Ins("TextStyle", "TextStyle,FaceName,Size,Color,StyleBits", "BannerTitle", "Segoe UI", 11, 0xFFFFFF, 1);
        Ins("TextStyle", "TextStyle,FaceName,Size,Color,StyleBits", "BannerText", "Segoe UI", 9, 0xE6D2C8, 0);
        var uiText = new[,]
        {
            { "AbsentPath", "" }, { "bytes", "bytes" }, { "KB", "KB" }, { "MB", "MB" }, { "GB", "GB" }, { "NewFolder", "Folder|New Folder" },
            { "TimeRemaining", "Time remaining: {[1] minutes }{[2] seconds}" }, { "VolumeCostAvailable", "Available" }, { "VolumeCostDifference", "Difference" },
            { "VolumeCostRequired", "Required" }, { "VolumeCostSize", "Disk Size" }, { "VolumeCostVolume", "Volume" },
        };
        for (int i = 0; i < uiText.GetLength(0); i++) Ins("UIText", "Key,Text", uiText[i, 0], uiText[i, 1]);
        Ins("CheckBox", "Property,Value", "INSTALLDESKTOPSHORTCUT", "1");

        // Welcome
        Dialog("WelcomeDlg", 370, 270, 3, "Next", "Next", "Cancel");
        Ctl("WelcomeDlg", "Bg", "Bitmap", 0, 0, 370, 234, VIS, null, "DlgBg", null);
        Ctl("WelcomeDlg", "Title", "Text", 135, 20, 220, 60, TXT, null, "{\\DlgTitle}Welcome to the Nova Optimizer Setup", null);
        Ctl("WelcomeDlg", "Desc", "Text", 135, 80, 220, 120, TXT, null,
            "This will install Nova Optimizer on your computer.\r\n\r\nYou can choose the install folder on the next page. A shortcut will be added to your desktop and the Start menu.\r\n\r\nClick Next to continue.", null);
        Ctl("WelcomeDlg", "BottomLine", "Line", 0, 234, 370, 0, VIS, null, null, null);
        Ctl("WelcomeDlg", "Back", "PushButton", 180, 243, 56, 17, VIS, null, "&Back", "Next");
        Ctl("WelcomeDlg", "Next", "PushButton", 236, 243, 56, 17, VIS | EN, null, "&Next", "Cancel");
        Ctl("WelcomeDlg", "Cancel", "PushButton", 304, 243, 56, 17, VIS | EN, null, "Cancel", "Back");
        Ev("WelcomeDlg", "Next", "NewDialog", "InstallDirDlg", 1);
        Ev("WelcomeDlg", "Cancel", "SpawnDialog", "CancelDlg", 1);

        // Install folder
        Dialog("InstallDirDlg", 370, 270, 3, "Folder", "Next", "Cancel");
        Banner("InstallDirDlg", "Choose install folder", "Pick where Nova Optimizer should be installed.");
        Ctl("InstallDirDlg", "FolderLabel", "Text", 20, 60, 330, 12, TXT, null, "Install Nova Optimizer to:", null);
        Ctl("InstallDirDlg", "Folder", "PathEdit", 20, 74, 330, 18, VIS | EN | INDIRECT, "_BrowseProperty", null, "ChangeFolder");
        Ctl("InstallDirDlg", "ChangeFolder", "PushButton", 20, 97, 70, 17, VIS | EN, null, "&Change...", "Desktop");
        Ctl("InstallDirDlg", "Desktop", "CheckBox", 20, 130, 330, 17, VIS | EN, "INSTALLDESKTOPSHORTCUT", "Create a &desktop shortcut", "Back");
        Ctl("InstallDirDlg", "StartMenuNote", "Text", 20, 150, 330, 24, TXT, null, "A Start menu shortcut is always added. Nova needs administrator rights when it runs.", null);
        Ctl("InstallDirDlg", "Back", "PushButton", 180, 243, 56, 17, VIS | EN, null, "&Back", "Next");
        Ctl("InstallDirDlg", "Next", "PushButton", 236, 243, 56, 17, VIS | EN, null, "&Install", "Cancel");
        Ctl("InstallDirDlg", "Cancel", "PushButton", 304, 243, 56, 17, VIS | EN, null, "Cancel", "Folder");
        Ev("InstallDirDlg", "Back", "NewDialog", "WelcomeDlg", 1);
        Ev("InstallDirDlg", "ChangeFolder", "SpawnDialog", "BrowseDlg", 1);
        Ev("InstallDirDlg", "Next", "SetTargetPath", "[_BrowseProperty]", 1);
        Ev("InstallDirDlg", "Next", "EndDialog", "Return", 2);
        Ev("InstallDirDlg", "Cancel", "SpawnDialog", "CancelDlg", 1);

        // Browse for folder
        Dialog("BrowseDlg", 370, 270, 3, "PathEdit", "OK", "Cancel");
        Banner("BrowseDlg", "Change install folder", "Browse to the folder you want to install to.");
        Ctl("BrowseDlg", "ComboLabel", "Text", 20, 58, 44, 10, TXT, null, "Look in:", null);
        Ctl("BrowseDlg", "DirectoryCombo", "DirectoryCombo", 62, 55, 222, 80, VIS | EN | INDIRECT | 65536 | 131072 | 262144, "_BrowseProperty", null, "Up");
        Ctl("BrowseDlg", "Up", "PushButton", 288, 55, 24, 17, VIS | EN, null, "Up", "NewFolder");
        Ctl("BrowseDlg", "NewFolder", "PushButton", 315, 55, 35, 17, VIS | EN, null, "New", "DirectoryList");
        Ctl("BrowseDlg", "DirectoryList", "DirectoryList", 20, 78, 330, 110, VIS | EN | SUNKEN | INDIRECT, "_BrowseProperty", null, "PathEdit");
        Ctl("BrowseDlg", "PathLabel", "Text", 20, 194, 80, 10, TXT, null, "Folder name:", null);
        Ctl("BrowseDlg", "PathEdit", "PathEdit", 20, 206, 330, 18, VIS | EN | INDIRECT, "_BrowseProperty", null, "OK");
        Ctl("BrowseDlg", "OK", "PushButton", 236, 243, 56, 17, VIS | EN, null, "OK", "Cancel");
        Ctl("BrowseDlg", "Cancel", "PushButton", 304, 243, 56, 17, VIS | EN, null, "Cancel", "DirectoryCombo");
        Ev("BrowseDlg", "Up", "DirectoryListUp", "0", 1);
        Ev("BrowseDlg", "NewFolder", "DirectoryListNew", "0", 1);
        Ev("BrowseDlg", "OK", "SetTargetPath", "[_BrowseProperty]", 1);
        Ev("BrowseDlg", "OK", "EndDialog", "Return", 2);
        Ev("BrowseDlg", "Cancel", "Reset", "0", 1);
        Ev("BrowseDlg", "Cancel", "EndDialog", "Return", 2);

        // Already installed -> remove
        Dialog("MaintenanceDlg", 370, 270, 3, "Remove", "Remove", "Cancel");
        Banner("MaintenanceDlg", "Nova Optimizer is installed", "You can remove it from this computer.");
        Ctl("MaintenanceDlg", "Info", "Text", 20, 60, 330, 60, TXT, null,
            "Click Remove to uninstall Nova Optimizer.\r\n\r\nYour backups in C:\\ProgramData\\NovaOptimizer are kept, so if you reinstall later you can still revert tweaks you applied.", null);
        Ctl("MaintenanceDlg", "Back", "PushButton", 180, 243, 56, 17, VIS, null, "&Back", "Remove");
        Ctl("MaintenanceDlg", "Remove", "PushButton", 236, 243, 56, 17, VIS | EN, null, "&Remove", "Cancel");
        Ctl("MaintenanceDlg", "Cancel", "PushButton", 304, 243, 56, 17, VIS | EN, null, "Cancel", "Back");
        Ev("MaintenanceDlg", "Remove", "Remove", "ALL", 1);
        Ev("MaintenanceDlg", "Remove", "EndDialog", "Return", 2);
        Ev("MaintenanceDlg", "Cancel", "SpawnDialog", "CancelDlg", 1);

        // Progress (modeless)
        Dialog("ProgressDlg", 370, 270, 5, "Cancel", "Cancel", "Cancel");
        Banner("ProgressDlg", "Working...", "Please wait while Setup configures Nova Optimizer.");
        Ctl("ProgressDlg", "Status", "Text", 20, 65, 330, 12, TXT, null, "Status:", null);
        Ctl("ProgressDlg", "ActionText", "Text", 20, 80, 330, 12, VIS | EN | NOPREFIX, null, null, null);
        Ctl("ProgressDlg", "ProgressBar", "ProgressBar", 20, 96, 330, 12, VIS | 65536, null, "Progress done", null);
        Ctl("ProgressDlg", "Back", "PushButton", 180, 243, 56, 17, VIS, null, "&Back", null);
        Ctl("ProgressDlg", "Next", "PushButton", 236, 243, 56, 17, VIS, null, "&Next", null);
        Ctl("ProgressDlg", "Cancel", "PushButton", 304, 243, 56, 17, VIS | EN, null, "Cancel", null);
        Ev("ProgressDlg", "Cancel", "SpawnDialog", "CancelDlg", 1);
        Ins("EventMapping", "Dialog_,Control_,Event,Attribute", "ProgressDlg", "ActionText", "ActionText", "Text");
        Ins("EventMapping", "Dialog_,Control_,Event,Attribute", "ProgressDlg", "ProgressBar", "SetProgress", "Progress");

        // Cancel confirmation
        Dialog("CancelDlg", 260, 85, 3, "No", "No", "No");
        Ctl("CancelDlg", "Text", "Text", 20, 15, 220, 30, TXT, null, "Are you sure you want to cancel Nova Optimizer setup?", null);
        Ctl("CancelDlg", "Yes", "PushButton", 72, 57, 56, 17, VIS | EN, null, "&Yes", "No");
        Ctl("CancelDlg", "No", "PushButton", 132, 57, 56, 17, VIS | EN, null, "&No", "Yes");
        Ev("CancelDlg", "Yes", "EndDialog", "Exit", 1);
        Ev("CancelDlg", "No", "EndDialog", "Return", 1);

        // Error message box
        Dialog("ErrorDlg", 270, 105, 65543, "ErrorText", null, null); // Visible|Modal|Minimize|Error
        Ctl("ErrorDlg", "ErrorText", "Text", 48, 15, 205, 60, VIS | EN | NOPREFIX, null, "Information text", null);
        foreach (var b in new[] { new { N = "A", T = "&Abort", X = 100 }, new { N = "C", T = "&Cancel", X = 100 }, new { N = "I", T = "&Ignore", X = 100 },
                                  new { N = "N", T = "&No", X = 100 }, new { N = "O", T = "&OK", X = 100 }, new { N = "R", T = "&Retry", X = 100 }, new { N = "Y", T = "&Yes", X = 100 } })
        {
            Ctl("ErrorDlg", b.N, "PushButton", b.X, 80, 56, 17, VIS | EN, null, b.T, null);
            Ev("ErrorDlg", b.N, "EndDialog", "Error" + (b.N == "A" ? "Abort" : b.N == "C" ? "Cancel" : b.N == "I" ? "Ignore" : b.N == "N" ? "No" : b.N == "O" ? "Ok" : b.N == "R" ? "Retry" : "Yes"), 1);
        }

        // Finish / interrupted / failed
        FinishDialog("ExitDialog", "Nova Optimizer is installed",
            "Setup finished. Open Nova Optimizer from the shortcut on your desktop or from the Start menu.", "Return", true);
        FinishDialog("UserExit", "Setup was interrupted", "Nova Optimizer was not installed. Run Setup again to install it.", "Exit", false);
        FinishDialog("FatalError", "Setup ended because of an error", "Nova Optimizer was not installed. Nothing on your computer was changed.", "Exit", false);
    }

    static void FinishDialog(string name, string title, string text, string endArg, bool exitDlg)
    {
        Dialog(name, 370, 270, 3, "Finish", "Finish", "Finish");
        Ctl(name, "Bg", "Bitmap", 0, 0, 370, 234, VIS, null, "DlgBg", null);
        Ctl(name, "Title", "Text", 135, 20, 220, 60, TXT, null, "{\\DlgTitle}" + title, null);
        Ctl(name, "Desc", "Text", 135, 80, 220, 100, TXT, null, text, null);
        if (exitDlg)
        {
            Ctl(name, "DescRemoved", "Text", 135, 80, 220, 100, VIS | EN | TRANSPARENT | NOPREFIX, null, "Nova Optimizer was removed from this computer.", null);
            Ins("ControlCondition", "Dialog_,Control_,Action,Condition", name, "Desc", "Hide", "REMOVE=\"ALL\"");
            Ins("ControlCondition", "Dialog_,Control_,Action,Condition", name, "DescRemoved", "Hide", "NOT REMOVE=\"ALL\"");
            Ctl(name, "TitleRemoved", "Text", 135, 20, 220, 60, TXT, null, "{\\DlgTitle}Nova Optimizer was removed", null);
            Ins("ControlCondition", "Dialog_,Control_,Action,Condition", name, "Title", "Hide", "REMOVE=\"ALL\"");
            Ins("ControlCondition", "Dialog_,Control_,Action,Condition", name, "TitleRemoved", "Hide", "NOT REMOVE=\"ALL\"");
        }
        Ctl(name, "BottomLine", "Line", 0, 234, 370, 0, VIS, null, null, null);
        Ctl(name, "Back", "PushButton", 180, 243, 56, 17, VIS, null, "&Back", null);
        Ctl(name, "Finish", "PushButton", 236, 243, 56, 17, VIS | EN, null, "&Finish", null);
        Ctl(name, "Cancel", "PushButton", 304, 243, 56, 17, VIS, null, "Cancel", null);
        Ev(name, "Finish", "EndDialog", endArg, 1);
    }
}
