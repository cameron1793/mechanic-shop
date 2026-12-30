using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

class Launcher {
    static string Root {
        get {
#if UPDATETEST
            return Environment.GetEnvironmentVariable("MECHSHOP_ROOT");
#else
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MechanicShop");
#endif
        }
    }
    [STAThread]
    static void Main() {
        try { OpenApp(); }
        catch (Exception e) { MessageBox.Show("Could not start Mechanic Shop:\n" + e.Message, "Mechanic Shop"); return; }
        // The app window is already open. Looking for an update happens after, and problems with it are ignored.
        try { OfferUpdate(); } catch { }
    }
    static void OpenApp() {
        string dir = Root;
        Directory.CreateDirectory(dir);
        string html = Path.Combine(dir, "MechanicShop.html");
        using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("MechanicShop.html"))
        using (FileStream f = File.Create(html)) { s.CopyTo(f); }
#if UPDATETEST
        return; // practice builds don't open the browser
#else
        string url = new Uri(html).AbsoluteUri;
        string[] browsers = {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Microsoft\Edge\Application\msedge.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Microsoft\Edge\Application\msedge.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Google\Chrome\Application\chrome.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Google\Chrome\Application\chrome.exe")
        };
        foreach (string b in browsers) {
            if (File.Exists(b)) {
                Process.Start(b, "--app=\"" + url + "\" --window-size=1200,850");
                return;
            }
        }
        Process.Start(html);
#endif
    }

    static void OfferUpdate() {
        bool first; using (Mutex one = new Mutex(true, "MechanicShopUpdater", out first)) {
            if (!first) return; // another copy is already asking
            Updater.CleanUp();
            string later = Path.Combine(Root, "update-later.txt");
            if (File.Exists(later) && DateTime.UtcNow - File.GetLastWriteTimeUtc(later) < TimeSpan.FromDays(1)) return;
            UpdateInfo u;
            try { u = Updater.Check("Mechanic-Shop.exe"); } catch (Exception e) { Note("check failed: " + e.Message); return; }
            if (u == null) { Note("up to date"); return; }
            Application.EnableVisualStyles();
            if (!Ask(u)) { File.WriteAllText(later, "Asked about version " + Updater.Show(u.Ver)); return; }
            try {
                string file = Updater.Download(u, Root, null);
                Updater.Swap(file, Root);
                Tell("Updated to version " + Updater.Show(u.Ver) + ".\n\nWhen you're done with what you're working on, close Mechanic Shop and open it again to use the new version. Your customers and invoices are right where you left them.", false);
            } catch (Exception e) {
                Tell("The update didn't finish: " + e.Message + "\n\nNothing was changed, and you can keep using Mechanic Shop. You can also download the new version from:\n" + Updater.ReleasesPage, true);
            }
        }
    }
    static bool Ask(UpdateInfo u) {
#if UPDATETEST
        Note("offered " + Updater.Show(u.Ver)); return Environment.GetEnvironmentVariable("MECHSHOP_ANSWER") != "later";
#else
        using (Form f = new Form { Text = "Mechanic Shop update", ClientSize = new Size(520, 380), FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, StartPosition = FormStartPosition.CenterScreen, TopMost = true, Font = new Font("Segoe UI", 10f), BackColor = Color.White }) {
            try { f.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            Label h = new Label { Text = "Version " + Updater.Show(u.Ver) + " is available", Font = new Font("Segoe UI", 13f, FontStyle.Bold), Left = 18, Top = 14, Width = 480, Height = 28 };
            TextBox n = new TextBox { Text = u.Notes, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Left = 20, Top = 50, Width = 480, Height = 210, BackColor = Color.White, TabStop = false };
            Label s = new Label { Text = "Your saved customers and invoices aren't touched. You can keep working while it updates.", ForeColor = Color.FromArgb(90, 100, 112), Left = 18, Top = 270, Width = 484, Height = 44 };
            Button y = new Button { Text = "Update now", DialogResult = DialogResult.Yes, Left = 270, Top = 326, Width = 120, Height = 36, BackColor = Color.FromArgb(46, 125, 79), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
            Button l = new Button { Text = "Later", DialogResult = DialogResult.Cancel, Left = 400, Top = 326, Width = 100, Height = 36 };
            f.Controls.AddRange(new Control[] { y, l, h, n, s }); f.CancelButton = l;
            return f.ShowDialog() == DialogResult.Yes;
        }
#endif
    }
    static void Tell(string text, bool problem) {
#if UPDATETEST
        Note((problem ? "problem: " : "done: ") + text.Replace("\n", " "));
#else
        MessageBox.Show(text, "Mechanic Shop", MessageBoxButtons.OK, problem ? MessageBoxIcon.Warning : MessageBoxIcon.Information, MessageBoxDefaultButton.Button1, MessageBoxOptions.DefaultDesktopOnly);
#endif
    }
    static void Note(string s) {
#if UPDATETEST
        File.AppendAllText(Path.Combine(Root, "test-log.txt"), "v" + Updater.Show(Updater.Current) + " " + s + "\r\n");
#endif
    }
}
