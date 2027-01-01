// Helium-Setup.exe et Uninstall.exe : meme source, le second est compile avec UNINSTALL et sans archive.
// Compile par build.ps1 avec le compilateur fourni avec Windows (C# 5, .NET Framework 4.8).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Helium")]
[assembly: AssemblyProduct("Helium")]

static class Setup
{
    const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Helium";
    const string ListName = "fichiers.txt";
    /// Dossier d'essai : rien n'est alors ecrit hors de ce dossier et d'une cle HKCU jetable.
    public static string Test;
    /// Francais si Windows l'est, anglais sinon.
    public static bool French = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fr";
    public static string T(string fr, string en) { return French ? fr : en; }

    public static string Dir { get { return Test != null ? Path.Combine(Test, "Helium") : Path.Combine(Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Helium"); } }
    public static string Exe { get { return Path.Combine(Dir, "Helium.exe"); } }
    static string Menu { get { return Path.Combine(Test ?? Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "Helium.lnk"); } }
    static string Desktop { get { return Path.Combine(Test != null ? Path.Combine(Test, "bureau") : Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), "Helium.lnk"); } }
    static RegistryKey Root { get { return Test != null ? Registry.CurrentUser.CreateSubKey(@"Software\HeliumSetupTest") : RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64); } }

    public static string Version { get { return Assembly.GetExecutingAssembly().GetName().Version.ToString(3); } }
    public static string Installed
    {
        get { using (RegistryKey r = Root) using (RegistryKey k = r.OpenSubKey(UninstallKey)) return k == null || !File.Exists(Exe) ? null : k.GetValue("DisplayVersion") as string; }
    }

    /// Demande a Helium de se fermer, sans jamais le tuer. Faux s'il est toujours ouvert.
    public static bool CloseHelium()
    {
        string suffix = Environment.GetEnvironmentVariable("HELIUM_ESSAI");
        EventWaitHandle quit;
        if (EventWaitHandle.TryOpenExisting(@"Local\Helium-Quit" + suffix, out quit)) using (quit) quit.Set();
        for (int i = 0; i < 40; i++)
        {
            Mutex m;
            if (!Mutex.TryOpenExisting(@"Local\Helium-Running" + suffix, out m)) return true;
            m.Dispose();
            Thread.Sleep(250);
        }
        return false;
    }

    public static void Install(bool desktop, Action<int> progress)
    {
        if (!CloseHelium()) throw new ApplicationException(T("Helium est ouvert. Quitte-le depuis la zone de notification (clic droit, Quitter), puis réessaie.", "Helium is open. Quit it from the notification area (right-click, Quit), then try again."));
        Directory.CreateDirectory(Dir);
        string list = Path.Combine(Dir, ListName);
        HashSet<string> old = new HashSet<string>(File.Exists(list) ? File.ReadAllLines(list).Where(Safe) : new string[0], StringComparer.OrdinalIgnoreCase);
        List<string> names = new List<string>();
        // une installation coupee net a pu laisser une ancienne version de cote : elle revient d'abord
        foreach (string n in old) { string p = Path.Combine(Dir, n); if (File.Exists(p + Aside)) { if (File.Exists(p)) TryDelete(p + Aside); else File.Move(p + Aside, p); } }
        using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.zip"))
        using (ZipArchive zip = new ZipArchive(s))
        {
            long total = zip.Entries.Sum(e => e.Length), at = 0;
            // tout est ecrit a cote avant de remplacer quoi que ce soit : un disque plein laisse l'ancienne version intacte
            try
            {
                foreach (ZipArchiveEntry e in zip.Entries)
                {
                    if (!Safe(e.FullName)) throw new IOException(T("Archive invalide.", "Invalid archive."));
                    names.Add(e.FullName);
                    using (Stream i = e.Open()) using (Stream o = File.Create(Path.Combine(Dir, e.FullName + ".nouveau")))
                    {
                        byte[] b = new byte[1 << 17]; int n;
                        while ((n = i.Read(b, 0, b.Length)) > 0) { o.Write(b, 0, n); at += n; progress((int)(at * 95 / total)); }
                    }
                }
            }
            catch { foreach (string n in names) File.Delete(Path.Combine(Dir, n + ".nouveau")); throw; }
        }
        File.WriteAllLines(list, old.Union(names)); // couvre aussi une coupure au milieu du remplacement
        Replace(names);
        foreach (string n in old.Except(names, StringComparer.OrdinalIgnoreCase)) File.Delete(Path.Combine(Dir, n));
        File.WriteAllLines(list, names);

        Link(Menu);
        if (desktop) Link(Desktop); else File.Delete(Desktop);
        using (RegistryKey r = Root) using (RegistryKey k = r.CreateSubKey(UninstallKey))
        {
            k.SetValue("DisplayName", "Helium");
            k.SetValue("DisplayVersion", Version);
            k.SetValue("Publisher", "kirawssss");
            k.SetValue("DisplayIcon", Exe);
            k.SetValue("InstallLocation", Dir);
            k.SetValue("UninstallString", "\"" + Path.Combine(Dir, "Uninstall.exe") + "\"");
            k.SetValue("EstimatedSize", (int)(names.Sum(n => new FileInfo(Path.Combine(Dir, n)).Length) / 1024), RegistryValueKind.DWord);
            k.SetValue("NoModify", 1); k.SetValue("NoRepair", 1);
        }
        progress(100);
    }

    public static void Open()
    {
        if (Test != null) { Process.Start(Exe, "--tray"); return; }
        Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), "\"" + Exe + "\"") { UseShellExecute = false });
    }
    const string Aside = ".ancien";
    static void TryDelete(string p) { try { File.Delete(p); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    /// Seulement des renommages : tout passe, ou l'ancienne version revient entiere.
    static void Replace(List<string> names)
    {
        List<string> moved = new List<string>(), placed = new List<string>();
        try
        {
            foreach (string n in names) { string p = Path.Combine(Dir, n); if (File.Exists(p)) { TryDelete(p + Aside); File.Move(p, p + Aside); moved.Add(p); } }
            foreach (string n in names) { string p = Path.Combine(Dir, n); File.Move(p + ".nouveau", p); placed.Add(p); }
        }
        catch (Exception e)
        {
            foreach (string p in placed) TryDelete(p);
            foreach (string p in moved) File.Move(p + Aside, p);
            foreach (string n in names) TryDelete(Path.Combine(Dir, n + ".nouveau"));
            if (e is IOException || e is UnauthorizedAccessException) throw new ApplicationException(T("Un fichier de Helium est utilisé par un autre programme. L'ancienne version est restée en place, réessaie dans un instant.", "A Helium file is in use by another program. The previous version is still in place. Try again in a moment."));
            throw;
        }
        foreach (string p in moved) TryDelete(p + Aside);
    }
    public static bool HasDesktop { get { return File.Exists(Desktop); } }
    static bool Safe(string n) { return n.Length > 0 && n == Path.GetFileName(n) && n != "." && n != ".."; }

    static void Link(string at)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(at));
        dynamic l = ((dynamic)Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"))).CreateShortcut(at);
        l.TargetPath = Exe; l.WorkingDirectory = Dir; l.Description = T("Optimiser et personnaliser Windows", "Optimize and customize Windows"); l.Save();
    }

    public static void Uninstall(bool undo)
    {
        if (!CloseHelium()) throw new ApplicationException(T("Helium est ouvert. Quitte-le depuis la zone de notification (clic droit, Quitter), puis réessaie.", "Helium is open. Quit it from the notification area (right-click, Quit), then try again."));
        if (undo && !File.Exists(Exe)) throw new ApplicationException(T("Helium.exe a disparu : sans lui, tes anciens réglages ne peuvent pas être remis. Réinstalle Helium puis réessaie, ou décoche la case pour le retirer sans rien remettre.", "Helium.exe is missing: without it, your previous settings cannot be put back. Reinstall Helium and try again, or clear the box to remove it without putting anything back."));
        if (Test == null && File.Exists(Exe))
        {
            ProcessStartInfo i = new ProcessStartInfo(Exe, "--uninstall" + (undo ? " undo" : ""));
            i.UseShellExecute = false; i.WorkingDirectory = Dir;
            using (Process p = Process.Start(i))
            {
                p.WaitForExit();
                if (p.ExitCode != 0) throw new ApplicationException(T("Certains réglages n'ont pas pu être annulés, Helium reste donc installé. La liste est dans ", "Some settings could not be undone, so Helium stays installed. The list is in ") + Path.Combine(Path.GetTempPath(), "helium-annulation.txt"));
            }
        }
        string list = Path.Combine(Dir, ListName), self = Path.GetFileName(Application.ExecutablePath);
        // seulement les fichiers poses par l'installeur : tout autre fichier du dossier reste
        if (File.Exists(list))
            foreach (string n in File.ReadAllLines(list).Where(Safe)) { TryDelete(Path.Combine(Dir, n + Aside)); if (!n.Equals(self, StringComparison.OrdinalIgnoreCase)) File.Delete(Path.Combine(Dir, n)); }
        File.Delete(list); File.Delete(Menu); File.Delete(Desktop);
        using (RegistryKey r = Root) r.DeleteSubKeyTree(UninstallKey, false);
    }

    /// Un programme ne peut pas s'effacer lui-meme : une commande attend sa fin, puis retire le dossier s'il est vide.
    public static void RemoveSelf()
    {
        string me = Application.ExecutablePath;
        if (!string.Equals(Path.GetDirectoryName(me), Dir, StringComparison.OrdinalIgnoreCase)) return;
        ProcessStartInfo i = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d /c ping -n 3 127.0.0.1 >nul & del \"" + me + "\" & rmdir \"" + Dir + "\"");
        i.UseShellExecute = false; i.CreateNoWindow = true; i.WorkingDirectory = Environment.SystemDirectory;
        Process.Start(i);
    }
}

class SetupForm : Form
{
    static readonly Color Back = Color.FromArgb(16, 11, 13), Ink = Color.FromArgb(247, 238, 234), Soft = Color.FromArgb(189, 173, 169), A = Color.FromArgb(255, 184, 146), B = Color.FromArgb(255, 125, 88), Dark = Color.FromArgb(29, 15, 12);
    readonly CheckBox option = new CheckBox();
    readonly Button go = new Button();
    readonly Label text = new Label();
    readonly bool remove;
    int percent = -1;
    readonly bool update;
    bool done, busy;

    static string T(string fr, string en) { return Setup.T(fr, en); }

    public SetupForm(bool remove, bool update)
    {
        // lance par Helium apres accord : installe tout de suite, puis rouvre Helium
        if (update) Shown += delegate { Go(); };
        this.update = update;
        this.remove = remove;
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96, 96); AutoScaleMode = AutoScaleMode.Dpi;
        Text = remove ? T("Désinstallation de Helium", "Uninstall Helium") : T("Installation de Helium", "Install Helium");
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        ClientSize = new Size(480, 380); FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false; StartPosition = FormStartPosition.CenterScreen;
        BackColor = Back; ForeColor = Ink; Font = new Font("Segoe UI", 10f); DoubleBuffered = true;
        string had = remove ? null : Setup.Installed;
        text.BackColor = Color.Transparent; text.ForeColor = Soft; text.SetBounds(40, 168, 400, 68);
        text.Text = remove ? T("Tes thèmes et préférences restent dans ton dossier AppData, pour le cas où tu reviendrais.", "Your themes and preferences stay in your AppData folder, in case you come back.")
            : had == null ? T("Helium s'installe dans Program Files. Il ne change aucun réglage de Windows tant que tu ne le demandes pas.", "Helium installs in Program Files. It does not change any Windows setting until you ask it to.")
            : had == Setup.Version ? T("La version ", "Version ") + had + T(" est déjà là. Tu peux la réinstaller, tes réglages restent.", " is already here. You can reinstall it, your settings stay.")
            : T("Passage de la version ", "Updating from version ") + had + T(" à la ", " to ") + Setup.Version + T(". Tes réglages restent.", ". Your settings stay.");
        option.Text = remove ? T("Remettre aussi Windows comme avant Helium", "Also put Windows back as it was before Helium") : T("Mettre un raccourci sur le bureau", "Put a shortcut on the desktop");
        option.Checked = remove || had == null || Setup.HasDesktop; option.BackColor = Color.Transparent; option.SetBounds(40, 240, 400, 28);
        go.Text = remove ? T("Désinstaller", "Uninstall") : had == null ? T("Installer", "Install") : had == Setup.Version ? T("Réinstaller", "Reinstall") : T("Mettre à jour", "Update");
        go.SetBounds(40, 296, 400, 46); go.BackColor = A; go.ForeColor = Dark; go.FlatStyle = FlatStyle.Flat; go.FlatAppearance.BorderSize = 0; go.Font = new Font("Segoe UI Semibold", 11.5f); go.Cursor = Cursors.Hand;
        go.Click += delegate { Go(); };
        Controls.AddRange(new Control[] { text, option, go });
        AcceptButton = go;
        FormClosing += delegate(object o, FormClosingEventArgs e) { if (busy) e.Cancel = true; };
        ResumeLayout(false); PerformAutoScale();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; float k = ClientSize.Width / 480f;
        g.ScaleTransform(k, k); g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        using (GraphicsPath p = new GraphicsPath())
        {
            p.AddEllipse(-60, -250, 600, 470);
            using (PathGradientBrush b = new PathGradientBrush(p)) { b.CenterColor = Color.FromArgb(120, B); b.SurroundColors = new[] { Color.FromArgb(0, B) }; g.FillPath(b, p); }
        }
        using (GraphicsPath p = Round(new RectangleF(40, 52, 76, 76), 17))
        using (LinearGradientBrush b = new LinearGradientBrush(new RectangleF(40, 52, 76, 76), A, B, 60f)) g.FillPath(b, p);
        using (Font he = new Font("Bahnschrift", 41f, FontStyle.Bold, GraphicsUnit.Pixel)) using (Font two = new Font("Bahnschrift", 19f, GraphicsUnit.Pixel)) using (Font name = new Font("Bahnschrift Light", 44f, GraphicsUnit.Pixel)) using (Font ver = new Font("Segoe UI", 13.5f, GraphicsUnit.Pixel))
        using (Brush d = new SolidBrush(Dark)) using (Brush i = new SolidBrush(Ink)) using (Brush s = new SolidBrush(Soft))
        {
            g.DrawString("2", two, d, 45, 54); g.DrawString("He", he, d, 47, 77);
            g.DrawString("Helium", name, i, 130, 55); g.DrawString("Version " + Setup.Version, ver, s, 135, 106);
        }
        if (percent >= 0)
        {
            using (GraphicsPath p = Round(new RectangleF(40, 249, 400, 10), 5)) using (Brush b = new SolidBrush(Color.FromArgb(60, 48, 48))) g.FillPath(b, p);
            if (percent > 2) using (GraphicsPath p = Round(new RectangleF(40, 249, 4f * percent, 10), 5)) using (LinearGradientBrush b = new LinearGradientBrush(new RectangleF(39, 249, 402, 10), B, A, 0f)) g.FillPath(b, p);
        }
    }
    static GraphicsPath Round(RectangleF r, float c)
    {
        GraphicsPath p = new GraphicsPath(); c *= 2; c = Math.Min(c, Math.Min(r.Width, r.Height));
        p.AddArc(r.X, r.Y, c, c, 180, 90); p.AddArc(r.Right - c, r.Y, c, c, 270, 90); p.AddArc(r.Right - c, r.Bottom - c, c, c, 0, 90); p.AddArc(r.X, r.Bottom - c, c, c, 90, 90); p.CloseFigure(); return p;
    }

    void Go()
    {
        if (done)
        {
            // par l'Explorateur : Helium demarre avec les droits ordinaires, pas ceux de l'installeur
            if (!remove) Setup.Open();
            Close(); return;
        }
        bool opt = option.Checked; string label = go.Text, before = text.Text;
        busy = true; go.Enabled = option.Enabled = false; go.Text = T("En cours…", "Working…"); go.BackColor = Color.FromArgb(70, 52, 48);
        if (!remove) { option.Visible = false; percent = 0; Invalidate(); }
        Thread t = new Thread(delegate()
        {
            string error = null;
            try { if (remove) Setup.Uninstall(opt); else Setup.Install(opt, delegate(int v) { if (v != percent) { percent = v; BeginInvoke((Action)Invalidate); } }); }
            catch (Exception e) { error = e.Message; }
            BeginInvoke((Action)delegate
            {
                busy = false; go.Enabled = true; go.BackColor = A;
                if (error != null)
                {
                    percent = -1; option.Visible = option.Enabled = true; go.Text = label; text.Text = before; Invalidate();
                    MessageBox.Show(this, error, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); return;
                }
                done = true; option.Visible = false; go.Text = remove ? T("Fermer", "Close") : T("Ouvrir Helium", "Open Helium");
                text.Text = remove ? T("Helium est désinstallé.", "Helium is uninstalled.") + (opt ? T(" Windows a retrouvé ses réglages d'avant. Certains seront visibles après un redémarrage.", " Windows has its previous settings back. Some will show after a restart.") : "") : T("Helium est prêt. Tu le retrouves dans le menu Démarrer.", "Helium is ready. You can find it in the Start menu.");
                if (update) Go();
            });
        }) { IsBackground = true }; t.SetApartmentState(ApartmentState.STA); t.Start();
    }

    public void Shot(string file) { Show(); Application.DoEvents(); using (Bitmap b = new Bitmap(Width, Height)) { DrawToBitmap(b, new Rectangle(0, 0, Width, Height)); b.Save(file); } Close(); }
}

static class Program
{
    [STAThread]
    static int Main(string[] a)
    {
#if UNINSTALL
        bool remove = true;
#else
        bool remove = false;
#endif
        Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
        // essai : « /test DOSSIER » sans fenetre, « /test DOSSIER image.png » pour une capture
        if (a.Length >= 2 && a[0] == "/test")
        {
            Setup.Test = Path.GetFullPath(a[1]);
            if (a.Length > 2 && a[2] == "/update") { Application.Run(new SetupForm(false, true)); return 0; }
            if (a.Length > 3 && a[3] == "en") Setup.French = false;
            bool undo = a.Length > 2 && a[2] == "undo";
            if (a.Length > 2 && !undo) { new SetupForm(remove, false).Shot(a[2]); return 0; }
            try { if (remove) { Setup.Uninstall(undo); Setup.RemoveSelf(); } else Setup.Install(true, delegate { }); return 0; }
            catch (Exception e) { File.WriteAllText(Path.Combine(Setup.Test, "erreur.txt"), e.ToString()); return 1; }
        }
        SetupForm f = new SetupForm(remove, !remove && a.Length == 1 && a[0] == "/update");
        Application.Run(f);
        if (remove && Setup.Installed == null) Setup.RemoveSelf();
        return 0;
    }
}
