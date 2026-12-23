using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

class Launcher {
    [STAThread]
    static void Main() {
        try {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MechanicShop");
            Directory.CreateDirectory(dir);
            string html = Path.Combine(dir, "MechanicShop.html");
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("MechanicShop.html"))
            using (FileStream f = File.Create(html)) { s.CopyTo(f); }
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
        } catch (Exception e) {
            MessageBox.Show("Could not start Mechanic Shop:\n" + e.Message, "Mechanic Shop");
        }
    }
}
