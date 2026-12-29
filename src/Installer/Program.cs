using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Win32;

static class Mod
{
    const string Exe = "Wanba Warriors.exe", Dll = @"BepInEx\plugins\WanbaRollback.dll";
    static readonly string[] Loader = { "BepInEx", "corlibs", "winhttp.dll", "doorstop_config.ini" };

    public static string Find()
    {
        var roots = new List<string>();
        foreach (var k in new[] { @"HKEY_CURRENT_USER\Software\Valve\Steam|SteamPath", @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam|InstallPath" })
        {
            var s = Registry.GetValue(k.Split('|')[0], k.Split('|')[1], null) as string; if (string.IsNullOrEmpty(s)) continue;
            roots.Add(s); var vdf = Path.Combine(s, @"steamapps\libraryfolders.vdf");
            if (File.Exists(vdf)) foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\"")) roots.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
        }
        return roots.Select(r => Path.GetFullPath(Path.Combine(r, @"steamapps\common\Wanba Warriors"))).FirstOrDefault(IsGame) ?? "";
    }
    public static bool IsGame(string d) => !string.IsNullOrEmpty(d) && File.Exists(Path.Combine(d, Exe));
    public static bool Installed(string d) => File.Exists(Path.Combine(d, Dll));

    static void Check(string d)
    {
        if (!IsGame(d)) throw new Exception("\"" + Exe + "\" is not in that folder.");
        foreach (var p in Process.GetProcessesByName("Wanba Warriors")) { string f = null; try { f = p.MainModule.FileName; } catch { } if (f == null || string.Equals(Path.GetDirectoryName(f), Path.GetFullPath(d).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) throw new Exception("Close Wanba Warriors first."); }
    }
    static ZipArchive Zip() => new ZipArchive(Assembly.GetExecutingAssembly().GetManifestResourceStream("mod.zip"));

    public static void Install(string d)
    {
        Check(d);
        if (!Installed(d) && Loader.Any(f => Exists(Path.Combine(d, f)))) throw new Exception("Another mod loader is already in the game folder. Remove it first, so that nothing of yours is overwritten.");
        using (var z = Zip()) foreach (var e in z.Entries)
        {
            if (e.Name == "") continue; var t = Path.Combine(d, e.FullName.Replace('/', '\\')); Directory.CreateDirectory(Path.GetDirectoryName(t));
            using (var i = e.Open()) using (var o = File.Create(t)) i.CopyTo(o);
        }
    }

    // The unmodified game refuses to start while unknown files are in its folder, so everything we added has to go.
    public static string Uninstall(string d)
    {
        Check(d); if (!Installed(d)) throw new Exception("The mod is not installed there.");
        List<string> ours; using (var z = Zip()) ours = z.Entries.Where(e => e.Name != "").Select(e => e.FullName.Replace('/', '\\')).ToList();
        foreach (var f in ours) { var p = Path.Combine(d, f); if (File.Exists(p)) File.Delete(p); }
        var bep = Path.Combine(d, "BepInEx"); string note = "";
        foreach (var f in new[] { @"config\BepInEx.cfg" }) if (File.Exists(Path.Combine(bep, f))) File.Delete(Path.Combine(bep, f));
        if (Directory.Exists(bep)) { foreach (var f in Directory.GetFiles(bep, "LogOutput.log*")) File.Delete(f); if (Directory.Exists(Path.Combine(bep, "cache"))) Directory.Delete(Path.Combine(bep, "cache"), true); }
        foreach (var f in Directory.GetFiles(d, "preloader_*.log")) File.Delete(f);
        foreach (var top in new[] { "BepInEx", "corlibs" })
        {
            var p = Path.Combine(d, top); if (!Directory.Exists(p)) continue;
            if (Directory.GetFiles(p, "*", SearchOption.AllDirectories).Length > 0) // files from other mods: keep them, outside the game folder
            {
                var to = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Wanba mod files " + DateTime.Now.ToString("yyyy-MM-dd HHmmss"), top); Copy(p, to); note += "\nOther mod files were moved to:\n" + to;
            }
            Directory.Delete(p, true);
        }
        return note;
    }
    static bool Exists(string p) => File.Exists(p) || Directory.Exists(p);
    static void Copy(string a, string b) { Directory.CreateDirectory(b); foreach (var f in Directory.GetFiles(a)) File.Copy(f, Path.Combine(b, Path.GetFileName(f))); foreach (var s in Directory.GetDirectories(a)) Copy(s, Path.Combine(b, Path.GetFileName(s))); }
}

class Setup : Form
{
    readonly TextBox box = new TextBox { Left = 15, Top = 62, Width = 400 }; readonly Label state = new Label { Left = 15, Top = 95, Width = 490, Height = 20 };
    readonly Button ins = new Button { Text = "Install", Left = 15, Top = 125, Width = 110, Height = 30 }, rem = new Button { Text = "Uninstall", Left = 135, Top = 125, Width = 110, Height = 30 };
    Setup()
    {
        Text = "Wanba Warriors Rollback 0.1.0"; ClientSize = new Size(520, 170); FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; StartPosition = FormStartPosition.CenterScreen;
        var b = new Button { Text = "Browse...", Left = 422, Top = 60, Width = 83, Height = 25 };
        Controls.AddRange(new Control[] { new Label { Text = "Rollback netcode for 1v1 online matches (test release).\nBoth players need the same version. Game folder:", Left = 15, Top = 15, Width = 490, Height = 40 }, box, b, state, ins, rem });
        b.Click += (s, e) => { using (var f = new FolderBrowserDialog { SelectedPath = box.Text }) if (f.ShowDialog() == DialogResult.OK) box.Text = f.SelectedPath; };
        box.TextChanged += (s, e) => Refresh2(); box.Text = Mod.Find(); Refresh2();
        ins.Click += (s, e) => Run(false); rem.Click += (s, e) => Run(true);
    }
    void Refresh2()
    {
        bool g = Mod.IsGame(box.Text), i = g && Mod.Installed(box.Text); ins.Enabled = g; rem.Enabled = i; ins.Text = i ? "Update / repair" : "Install";
        state.Text = !g ? "Game not found here. Use Browse to pick the folder with \"Wanba Warriors.exe\"." : i ? "The mod is installed." : "Game found. The mod is not installed.";
    }
    void Run(bool remove)
    {
        try { var n = remove ? Mod.Uninstall(box.Text) : ""; if (!remove) Mod.Install(box.Text); MessageBox.Show(this, remove ? "Uninstalled." + n : "Installed. Start the game from Steam as usual.", Text); }
        catch (UnauthorizedAccessException) { MessageBox.Show(this, "Windows did not allow writing to that folder. Right-click this installer and choose \"Run as administrator\".", Text); }
        catch (Exception e) { MessageBox.Show(this, e.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        Refresh2();
    }
    [STAThread]
    static int Main(string[] a)
    {
        if (a.Length == 2 && (a[0] == "/install" || a[0] == "/uninstall" || a[0] == "/find")) // silent: exit code 0 = done, 1 = failed, reason in the given log
        {
            try { if (a[0] == "/find") File.WriteAllText(a[1], Mod.Find()); else if (a[0] == "/install") Mod.Install(a[1]); else Mod.Uninstall(a[1]); return 0; }
            catch (Exception e) { File.WriteAllText(Path.Combine(Path.GetTempPath(), "WanbaRollbackSetup.log"), e.Message); return 1; }
        }
        Application.EnableVisualStyles(); Application.Run(new Setup()); return 0;
    }
}
