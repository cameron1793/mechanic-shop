// Mechanic Shop AI - tabbed window: the shop app plus built-in browser tabs for parts stores.
The WebView2 DLLs are embedded and unpacked to %LOCALAPPDATA%\MechanicShopAI\bin.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Net;
using System.Web.Script.Serialization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

static class Program {
    public static string Root, Bin;
    [STAThread]
    static void Main(string[] args) {
        try {
            Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MechanicShopAI");
            Bin = Path.Combine(Root, "bin");
            Directory.CreateDirectory(Bin);
            foreach (string name in new[] { "Microsoft.Web.WebView2.Core.dll", "Microsoft.Web.WebView2.WinForms.dll", "WebView2Loader.dll", "MechanicShopAI.html" })
                Unpack(name, Path.Combine(name.EndsWith(".html") ? Root : Bin, name));
            AppDomain.CurrentDomain.AssemblyResolve += (s, e) => {
                string f = Path.Combine(Bin, new AssemblyName(e.Name).Name + ".dll");
                return File.Exists(f) ? Assembly.LoadFrom(f) : null;
            };
            Application.EnableVisualStyles();
            Run(args);
        } catch (Exception e) {
            MessageBox.Show("Could not start Mechanic Shop AI:\n" + e.Message, "Mechanic Shop AI");
        }
    }
    static void Unpack(string res, string path) {
        using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(res)) {
            byte[] b = new byte[s.Length]; s.Read(b, 0, b.Length);
            // DLLs in use by an already-open window cannot be replaced; same bytes are fine
            if (File.Exists(path) && new FileInfo(path).Length == b.Length && !path.EndsWith(".html")) return;
            File.WriteAllBytes(path, b);
        }
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run(string[] args) { Application.Run(new ShopForm(args.Contains("--selftest"))); }
}

class ShopForm : Form {
    TabControl tabs = new TabControl();
    WebView2 shop;
    CoreWebView2Environment env;
    bool selfTest; StringBuilder log = new StringBuilder();
    StatusStrip status = new StatusStrip { SizingGrip = false };
    ToolStripStatusLabel aiLabel = new ToolStripStatusLabel("");
    ToolStripProgressBar aiBar = new ToolStripProgressBar();
    ToolStripButton aiSetupBtn = new ToolStripButton("Set up free AI") { ForeColor = Color.FromArgb(107, 79, 187), Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) };
    const string Model = "llama3.1:8b";
    bool setupRunning;

    // Parts store tabs. The list is saved in stores.json and managed from Settings → Parts Store Tabs.
    class Store { public string Id, Name, Home; public bool AutoName; public WebView2 View; public TextBox Address; public TabPage Page; }
    List<Store> stores = new List<Store>();
    string StoresFile { get { return Path.Combine(Program.Root, "stores.json"); } }
    void LoadStores() {
        try {
            if (File.Exists(StoresFile)) {
                var list = new JavaScriptSerializer().Deserialize<List<Dictionary<string, object>>>(File.ReadAllText(StoresFile, Encoding.UTF8));
                foreach (var d in list)
                    stores.Add(new Store { Id = Convert.ToString(d["id"]), Name = Convert.ToString(d["name"]), Home = Convert.ToString(d["url"]), AutoName = d.ContainsKey("auto") && Convert.ToBoolean(d["auto"]) });
                return;
            }
        } catch { stores.Clear(); }
        stores.Add(new Store { Id = "napa", Name = "NAPA PROLink", Home = "https://www.napaprolink.com/" });
        // WORLDPAC speedDIAL sign-in (Autopart International's pro site); after signing in it goes on to speedDIAL
        stores.Add(new Store { Id = "api", Name = "Autopart International", Home = "https://auth.worldpac.com/sdpLogin?startURL=%2Fservices%2Foauth2%2Fauthorize%3Fresponse_type%3Dcode%26client_id%3D3MVG9CVKiXR7Ri5qLpWhM_CVlizZjtb2A3hPnPWL8xuLsnT4YbMl28ZQNkvnOj6DrGo3RMyeCZajtGOLrMn7D%26redirect_uri%3Dhttps%253A%252F%252Fspeeddial.worldpac.com%252Fv3%252FsfAuthCallback%26scope%3Dapi%2520profile%2520email%2520openid%26state%3D%257B%2522sdproEnv%2522%253A%2522PROD%2522%257D&clientEnv=PROD" });
        // a Home set with the older "Make this Home" button carries over
        foreach (Store st in stores) {
            string old = Path.Combine(Program.Root, "home-" + st.Name.Replace(" ", "") + ".txt");
            if (File.Exists(old)) { st.Home = File.ReadAllText(old).Trim(); try { File.Delete(old); } catch { } }
        }
        SaveStores();
    }
    void SaveStores() {
        var list = stores.Select(s => new Dictionary<string, object> { { "id", s.Id }, { "name", s.Name }, { "url", s.Home }, { "auto", s.AutoName } }).ToList();
        File.WriteAllText(StoresFile, new JavaScriptSerializer().Serialize(list), Encoding.UTF8);
    }
    // tell the Settings page what tabs there are
    void SendStores() {
        if (shop == null || shop.CoreWebView2 == null) return;
        var list = stores.Select(s => new Dictionary<string, object> { { "id", s.Id }, { "name", s.Name }, { "url", s.Home } }).ToList();
        try { shop.CoreWebView2.PostWebMessageAsJson(new JavaScriptSerializer().Serialize(new Dictionary<string, object> { { "kind", "stores" }, { "list", list } })); } catch { }
    }
    static string FixUrl(string url) {
        url = (url ?? "").Trim();
        if (url == "") return null;
        if (!url.Contains("://")) url = "https://" + url;
        Uri u; return Uri.TryCreate(url, UriKind.Absolute, out u) && (u.Scheme == "https" || u.Scheme == "http") && u.Host.Contains(".") ? u.AbsoluteUri : null;
    }
    // "www.oreillyauto.com" -> "Oreillyauto"
    static string NameFromHost(string url) {
        Uri u; if (!Uri.TryCreate(url, UriKind.Absolute, out u)) return "Store";
        string[] parts = u.Host.Split('.');
        string main = parts.Length >= 2 ? parts[parts.Length - 2] : parts[0];
        if (main.Length <= 3 && parts.Length >= 3 && (parts[parts.Length - 1].Length == 2)) main = parts[parts.Length - 3]; // e.g. shop.co.uk
        return main.Length == 0 ? "Store" : char.ToUpper(main[0]) + main.Substring(1);
    }
    // "O'Reilly Auto Parts - Shop Online | Free Pickup" -> "O'Reilly Auto Parts"; login pages fall back to the web address
    static string NameFromTitle(string title, string url) {
        string t = (title ?? "").Trim();
        foreach (string sep in new[] { " | ", " - ", " – ", " — ", ": ", " · " }) { int i = t.IndexOf(sep); if (i > 0) t = t.Substring(0, i).Trim(); }
        string low = t.ToLowerInvariant();
        if (t.Length < 3 || t.Length > 30 || t.Contains("/") || t.Contains("http") || low.Contains("sign in") || low.Contains("signin") || low.Contains("log in") || low.Contains("login") || low == "home" || low.StartsWith("welcome") || low.Contains(".com"))
            return NameFromHost(url);
        return t;
    }
    void RenameStore(Store st, string name) {
        string n = (name ?? "").Trim(); if (n == "") return;
        st.Name = n; st.AutoName = false; st.Page.Text = "  " + n + "  ";
        SaveStores(); SendStores();
    }
    void RemoveStore(Store st) {
        stores.Remove(st); tabs.TabPages.Remove(st.Page); try { st.View.Dispose(); } catch { }
        SaveStores(); SendStores();
    }
    bool ConfirmRemove(Store st) {
        return MessageBox.Show(this, "Remove the \"" + st.Name + "\" tab?\n\nYou can add it back any time in Settings → Parts Store Tabs (you may need to log in again).",
            "Remove tab", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
    }
    // small "type a name" box for renaming from the tab itself
    string AskName(string current) {
        using (Form f = new Form { Text = "Rename tab", FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(340, 110), MaximizeBox = false, MinimizeBox = false, Font = new Font("Segoe UI", 10f) }) {
            TextBox tb = new TextBox { Text = current, Left = 12, Top = 14, Width = 316 };
            Button ok = new Button { Text = "Rename", DialogResult = DialogResult.OK, Left = 150, Top = 60, Width = 85, Height = 32 };
            Button cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Left = 243, Top = 60, Width = 85, Height = 32 };
            f.Controls.AddRange(new Control[] { tb, ok, cancel }); f.AcceptButton = ok; f.CancelButton = cancel;
            return f.ShowDialog(this) == DialogResult.OK ? tb.Text : null;
        }
    }
    void AddStore(string url, string name) {
        url = FixUrl(url); if (url == null) { MessageBox.Show(this, "That doesn't look like a web address. Try something like oreillyauto.com", "Add store tab"); return; }
        bool auto = string.IsNullOrWhiteSpace(name);
        Store st = new Store { Id = Guid.NewGuid().ToString("N").Substring(0, 8), Name = auto ? NameFromHost(url) : name.Trim(), Home = url, AutoName = auto };
        stores.Add(st); SaveStores();
        tabs.TabPages.Add(MakeStoreTab(st));
        var _ = SetupStoreView(st, true);
        SendStores();
    }

    public ShopForm(bool selfTest) {
        this.selfTest = selfTest;
        Text = "Mechanic Shop AI";
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        Size = new Size(1280, 900); StartPosition = FormStartPosition.CenterScreen;
        tabs.Dock = DockStyle.Fill; tabs.Font = new Font("Segoe UI", 10.5f); tabs.Padding = new Point(18, 6);
        Controls.Add(tabs);
        // status bar for the one-time local AI setup
        aiLabel.Spring = true; aiLabel.TextAlign = ContentAlignment.MiddleLeft;
        aiBar.Visible = false; aiBar.Size = new Size(260, 16);
        aiSetupBtn.Visible = false; aiSetupBtn.Click += async (s, e) => await EnsureLocalAI(true);
        status.Items.AddRange(new ToolStripItem[] { aiLabel, aiBar, aiSetupBtn }); status.Font = new Font("Segoe UI", 9.5f);
        Controls.Add(status);

        TabPage sp = new TabPage("  Shop  "); shop = new WebView2 { Dock = DockStyle.Fill }; sp.Controls.Add(shop); tabs.TabPages.Add(sp);
        LoadStores();
        foreach (Store st in stores) tabs.TabPages.Add(MakeStoreTab(st));
        // right-click a store tab to rename or remove it (the Shop tab can't be removed)
        tabs.MouseUp += (s, e) => {
            if (e.Button != MouseButtons.Right) return;
            for (int i = 0; i < tabs.TabCount; i++) {
                if (!tabs.GetTabRect(i).Contains(e.Location)) continue;
                Store st = stores.FirstOrDefault(x => x.Page == tabs.TabPages[i]); if (st == null) return;
                ContextMenuStrip menu = new ContextMenuStrip { Font = new Font("Segoe UI", 10f) };
                menu.Items.Add("Rename tab…", null, (a, b) => { string n = AskName(st.Name); if (n != null) RenameStore(st, n); });
                menu.Items.Add("Remove tab", null, (a, b) => { if (ConfirmRemove(st)) RemoveStore(st); });
                menu.Show(tabs, e.Location); return;
            }
        };
        Load += async (s, e) => await Init();
    }

    TabPage MakeStoreTab(Store st) {
        st.Page = new TabPage("  " + st.Name + "  ");
        st.View = new WebView2 { Dock = DockStyle.Fill };
        Panel bar = new Panel { Dock = DockStyle.Top, Height = 44, Padding = new Padding(6), BackColor = Color.FromArgb(31, 45, 61) };
        FlowLayoutPanel left = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Color.Transparent };
        left.Controls.Add(Btn("<", 36, (s, e) => { if (st.View.CanGoBack) st.View.GoBack(); }));
        left.Controls.Add(Btn(">", 36, (s, e) => { if (st.View.CanGoForward) st.View.GoForward(); }));
        left.Controls.Add(Btn("Reload", 70, (s, e) => st.View.Reload()));
        left.Controls.Add(Btn("Home", 60, (s, e) => Go(st, HomeOf(st))));
        Button pull = Btn("Pull to Invoice", 150, async (s, e) => await Pull(st));
        pull.BackColor = Color.FromArgb(107, 79, 187); pull.ForeColor = Color.White; pull.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
        FlowLayoutPanel right = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, BackColor = Color.Transparent };
        right.Controls.Add(Btn("Make this Home", 145, (s, e) => {
            if (st.View.Source != null) { st.Home = st.View.Source.AbsoluteUri; SaveStores(); SendStores(); MessageBox.Show("This page will now open when you click Home.", st.Name); }
        }));
        right.Controls.Add(pull);
        Button rm = Btn("✕ Remove Tab", 120, (s, e) => { if (ConfirmRemove(st)) RemoveStore(st); });
        rm.BackColor = Color.FromArgb(214, 69, 69); rm.ForeColor = Color.White;
        right.Controls.Add(rm);
        st.Address = new TextBox { Dock = DockStyle.Fill, Font = new Font("Segoe UI", 11f) };
        st.Address.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Go(st, st.Address.Text.Trim()); } };
        Panel mid = new Panel { Dock = DockStyle.Fill, Padding = new Padding(6, 5, 6, 0), BackColor = Color.Transparent }; mid.Controls.Add(st.Address);
        bar.Controls.Add(mid); bar.Controls.Add(left); bar.Controls.Add(right);
        st.Page.Controls.Add(st.View); st.Page.Controls.Add(bar);
        return st.Page;
    }
    Button Btn(string text, int w, EventHandler click) {
        Button b = new Button { Text = text, Width = w, Height = 32, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(232, 236, 241), Margin = new Padding(2, 0, 2, 0) };
        b.FlatAppearance.BorderSize = 0; b.Click += click; return b;
    }
    string HomeOf(Store st) { return st.Home; }
    void Go(Store st, string url) {
        if (string.IsNullOrEmpty(url)) return;
        if (!url.Contains("://")) url = url.Contains(".") && !url.Contains(" ") ? "https://" + url : "https://www.google.com/search?q=" + Uri.EscapeDataString(url);
        try { st.View.CoreWebView2.Navigate(url); } catch { }
    }

    async Task Init() {
        CoreWebView2Environment.SetLoaderDllFolderPath(Program.Bin);
        env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Program.Root, "WebData"));
        await shop.EnsureCoreWebView2Async(env);
        shop.CoreWebView2.Settings.IsStatusBarEnabled = false;
        shop.CoreWebView2.NewWindowRequested += (s, e) => { e.Handled = true; System.Diagnostics.Process.Start(e.Uri); };
        // The shop page asks the app to talk to the local AI (Ollama) for it. Only Ollama's /api/ on this computer is allowed.
        shop.CoreWebView2.WebMessageReceived += async (s, e) => {
            JavaScriptSerializer ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            Dictionary<string, object> m;
            try { m = ser.Deserialize<Dictionary<string, object>>(e.WebMessageAsJson); } catch { return; }
            string kind = m != null && m.ContainsKey("kind") ? m["kind"] as string : null;
            Func<string, string> arg = k => m.ContainsKey(k) ? Convert.ToString(m[k]) : null;
            if (kind == "store-list") { SendStores(); return; }
            if (kind == "store-add") { AddStore(arg("url"), arg("name")); return; }
            if (kind == "store-rename" || kind == "store-remove") {
                Store st = stores.FirstOrDefault(x => x.Id == arg("id")); if (st == null) return;
                if (kind == "store-rename") RenameStore(st, arg("name")); else RemoveStore(st);
                return;
            }
            if (kind != "ollama") return;
            string id = m["id"] as string, path = m["path"] as string, body = m.ContainsKey("body") ? m["body"] as string : null;
            int timeout = m.ContainsKey("timeout") ? Convert.ToInt32(m["timeout"]) : 300;
            if (id == null || path == null || !path.StartsWith("/api/") || path.Contains("..")) return;
            Tuple<int, string> res = await Task.Run(() => Ollama(path, body, timeout));
            try { shop.CoreWebView2.PostWebMessageAsJson(ser.Serialize(new Dictionary<string, object> { { "id", id }, { "status", res.Item1 }, { "text", res.Item2 } })); } catch { }
        };
        bool firstShopLoad = true;
        shop.CoreWebView2.NavigationCompleted += async (s, e) => {
            if (!firstShopLoad) return; firstShopLoad = false;
            await MoveOldDataIn();
            if (selfTest) await SelfTest(); else await EnsureLocalAI(false);
        };
        // the ?v= stamp makes sure an updated app never shows an old cached copy of the page (saved data is unaffected)
        shop.CoreWebView2.Navigate(new Uri(Path.Combine(Program.Root, "MechanicShopAI.html")).AbsoluteUri + "?v=" + File.GetLastWriteTimeUtc(Application.ExecutablePath).Ticks);

        foreach (Store st in stores.ToList()) await SetupStoreView(st, !selfTest);
    }

    async Task SetupStoreView(Store me, bool navigate) {
        await me.View.EnsureCoreWebView2Async(env);
        me.View.CoreWebView2.NewWindowRequested += (s, e) => { e.Handled = true; me.View.CoreWebView2.Navigate(e.Uri); };
        me.View.CoreWebView2.SourceChanged += (s, e) => { me.Address.Text = me.View.Source.AbsoluteUri; };
        // a newly added tab names itself from the site the first time it loads
        me.View.CoreWebView2.NavigationCompleted += (s, e) => {
            if (!me.AutoName || !e.IsSuccess) return;
            me.AutoName = false;
            me.Name = NameFromTitle(me.View.CoreWebView2.DocumentTitle, me.Home);
            me.Page.Text = "  " + me.Name + "  ";
            SaveStores(); SendStores();
        };
        if (navigate) me.View.CoreWebView2.Navigate(HomeOf(me));
    }

    // ---------- one-time local AI setup: install Ollama (free, open source) and download the AI model ----------
    static string OllamaDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Ollama"); } }
    static bool OllamaUp() { return Ollama("/api/tags", null, 3).Item1 == 200; }
    void Status(string text, int percent) {
        if (InvokeRequired) { BeginInvoke((Action)(() => Status(text, percent))); return; }
        aiLabel.Text = text;
        aiBar.Visible = percent >= 0; if (percent >= 0) aiBar.Value = Math.Max(0, Math.Min(100, percent));
    }
    async Task EnsureLocalAI(bool userAsked) {
        if (setupRunning) return; setupRunning = true; aiSetupBtn.Visible = false;
        try {
            Status("Checking the free local AI…", -1);
            if (!await Task.Run(() => OllamaUp())) {
                string tray = Path.Combine(OllamaDir, "ollama app.exe");
                if (!File.Exists(tray)) {
                    if (!userAsked && MessageBox.Show(this,
                        "Mechanic Shop AI uses a free AI that runs right on this computer (no account, no fees, works offline).\n\n" +
                        "Set it up now? It's a one-time download of about 6.6 GB and can take 15 to 45 minutes. You can keep using the app while it downloads.",
                        "Set up free AI", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) {
                        Status("The free AI isn't set up yet. The AI buttons won't work until it is.", -1); aiSetupBtn.Visible = true; return;
                    }
                    await InstallOllama();
                    userAsked = true;
                }
                if (!await Task.Run(() => OllamaUp())) {
                    Status("Starting the free AI…", -1);
                    if (File.Exists(tray)) System.Diagnostics.Process.Start(tray);
                    for (int i = 0; i < 40 && !await Task.Run(() => OllamaUp()); i++) await Task.Delay(1000);
                    if (!await Task.Run(() => OllamaUp())) throw new Exception("the AI program didn't start. Try restarting the computer.");
                }
            }
            if (!await Task.Run(() => HasModel())) {
                if (!userAsked && MessageBox.Show(this, "The free AI needs to download its model (about 4.6 GB, one time). Download it now?",
                    "Set up free AI", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) {
                    Status("The AI model isn't downloaded yet.", -1); aiSetupBtn.Visible = true; return;
                }
                await Task.Run(() => PullModel());
            }
            Status("✅ Free local AI is ready.", -1);
            try { await shop.CoreWebView2.ExecuteScriptAsync("window.aiCheckLocal&&aiCheckLocal(true)"); } catch { }
        } catch (Exception e) {
            Status("❌ AI setup didn't finish: " + e.Message + " Click to try again →", -1); aiSetupBtn.Visible = true;
        } finally { setupRunning = false; }
    }
    static bool HasModel() {
        Tuple<int, string> r = Ollama("/api/tags", null, 5);
        return r.Item1 == 200 && r.Item2.Contains("\"" + Model + "\"");
    }
    async Task InstallOllama() {
        string setup = Path.Combine(Path.GetTempPath(), "OllamaSetup.exe");
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        using (WebClient wc = new WebClient()) {
            wc.DownloadProgressChanged += (s, e) => Status("Downloading the free AI program… " + (e.BytesReceived / 1048576) + " of " + (e.TotalBytesToReceive / 1048576) + " MB", e.ProgressPercentage);
            await wc.DownloadFileTaskAsync(new Uri("https://ollama.com/download/OllamaSetup.exe"), setup);
        }
        Status("Checking the download is genuine…", -1);
        string sig = await Task.Run(() => SignatureOf(setup));
        if (!sig.StartsWith("Valid|") || sig.IndexOf("Ollama", StringComparison.OrdinalIgnoreCase) < 0) {
            try { File.Delete(setup); } catch { }
            throw new Exception("the download wasn't signed by Ollama, so it was not installed.");
        }
        Status("Installing the free AI program…", -1);
        var p = System.Diagnostics.Process.Start(setup, "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART");
        await Task.Run(() => p.WaitForExit());
        try { File.Delete(setup); } catch { }
        if (!File.Exists(Path.Combine(OllamaDir, "ollama app.exe")) && !File.Exists(Path.Combine(OllamaDir, "ollama.exe")))
            throw new Exception("the installer finished but the AI program wasn't found.");
    }
    // Windows' own check of a file's digital signature ("Valid|<signer>")
    static string SignatureOf(string file) {
        var psi = new System.Diagnostics.ProcessStartInfo("powershell.exe",
            "-NoProfile -NonInteractive -Command \"$s=Get-AuthenticodeSignature -LiteralPath '" + file.Replace("'", "''") + "'; '' + $s.Status + '|' + $s.SignerCertificate.Subject\"")
            { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
        using (var p = System.Diagnostics.Process.Start(psi)) { string o = p.StandardOutput.ReadToEnd().Trim(); p.WaitForExit(); return o; }
    }
    void PullModel() {
        HttpWebRequest req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:11434/api/pull");
        req.Method = "POST"; req.ContentType = "application/json"; req.Proxy = null; req.Timeout = req.ReadWriteTimeout = 30 * 60 * 1000;
        byte[] b = Encoding.UTF8.GetBytes("{\"model\":\"" + Model + "\",\"stream\":true}");
        using (Stream st = req.GetRequestStream()) st.Write(b, 0, b.Length);
        JavaScriptSerializer ser = new JavaScriptSerializer();
        using (HttpWebResponse r = (HttpWebResponse)req.GetResponse())
        using (StreamReader sr = new StreamReader(r.GetResponseStream(), Encoding.UTF8)) {
            string line;
            while ((line = sr.ReadLine()) != null) {
                if (line.Trim() == "") continue;
                Dictionary<string, object> m; try { m = ser.Deserialize<Dictionary<string, object>>(line); } catch { continue; }
                if (m.ContainsKey("error")) throw new Exception(Convert.ToString(m["error"]));
                string stt = m.ContainsKey("status") ? Convert.ToString(m["status"]) : "";
                if (m.ContainsKey("total") && m.ContainsKey("completed")) {
                    double tot = Convert.ToDouble(m["total"]), done = Convert.ToDouble(m["completed"]);
                    if (tot > 50e6) Status("Downloading the AI model… " + (long)(done / 1048576) + " of " + (long)(tot / 1048576) + " MB", (int)(done * 100 / tot));
                } else if (stt != "") Status("Setting up the AI model: " + stt + "…", -1);
                if (stt == "success") return;
            }
        }
        if (!HasModel()) throw new Exception("the model download stopped early.");
    }

    static Tuple<int, string> Ollama(string path, string body, int timeoutSec) {
        try {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:11434" + path);
            req.Timeout = req.ReadWriteTimeout = Math.Max(5, timeoutSec) * 1000; req.Proxy = null;
            if (body != null) {
                req.Method = "POST"; req.ContentType = "application/json";
                byte[] b = Encoding.UTF8.GetBytes(body); req.ContentLength = b.Length;
                using (Stream st = req.GetRequestStream()) st.Write(b, 0, b.Length);
            }
            using (HttpWebResponse r = (HttpWebResponse)req.GetResponse())
            using (StreamReader sr = new StreamReader(r.GetResponseStream(), Encoding.UTF8))
                return Tuple.Create((int)r.StatusCode, sr.ReadToEnd());
        } catch (WebException we) {
            HttpWebResponse r = we.Response as HttpWebResponse;
            if (r != null) using (StreamReader sr = new StreamReader(r.GetResponseStream(), Encoding.UTF8)) return Tuple.Create((int)r.StatusCode, sr.ReadToEnd());
            return Tuple.Create(0, we.Message);
        } catch (Exception ex) { return Tuple.Create(0, ex.Message); }
    }

    // One time: bring in the customers and invoices from the old AI app (exported to a backup file on the Desktop).
    // Only ever fills an EMPTY app; it never overwrites data that is already here.
    async Task MoveOldDataIn() {
        string flag = Path.Combine(Program.Root, "data-moved.txt");
        if (File.Exists(flag)) { log.AppendLine("move: already done"); return; }
        string desk = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        FileInfo seed = new DirectoryInfo(desk).GetFiles("Mechanic Shop backup*.json").OrderByDescending(f => f.LastWriteTime).FirstOrDefault();
        if (seed == null) { log.AppendLine("move: no backup file"); File.WriteAllText(flag, "no backup file found"); return; }
        string json = File.ReadAllText(seed.FullName, Encoding.UTF8);
        string js = "(function(){var d=" + JsString(json) + ";try{var o=JSON.parse(d);if(!o||!o.customers||!o.invoices)return 'bad';}catch(x){return 'bad';}" +
                    "if(localStorage.getItem('mechanicShopData'))return 'has';localStorage.setItem('mechanicShopData',d);setTimeout(function(){location.reload();},50);return 'moved';})()";
        string r = await shop.CoreWebView2.ExecuteScriptAsync(js);
        log.AppendLine("move: " + r + " from " + seed.Name);
        if (r.Contains("moved") || r.Contains("has")) File.WriteAllText(flag, r + " from " + seed.FullName + " at " + DateTime.Now);
        if (r.Contains("moved")) await Task.Delay(1500);
    }
    static string JsString(string s) {
        StringBuilder b = new StringBuilder("\"");
        foreach (char c in s) {
            switch (c) {
                case '\\': b.Append("\\\\"); break; case '"': b.Append("\\\""); break;
                case '\n': b.Append("\\n"); break; case '\r': b.Append("\\r"); break; case '\t': b.Append("\\t"); break;
                default: if (c < 32 || c == '\u2028' || c == '\u2029' || c == '<') b.Append("\\u" + ((int)c).ToString("x4")); else b.Append(c); break;
            }
        }
        return b.Append('"').ToString();
    }

    // Grab the visible text of the store page and hand it to the shop's Paste reader.
    async Task Pull(Store st) {
        if (st.View.CoreWebView2 == null) return;
        string text = await st.View.CoreWebView2.ExecuteScriptAsync("document.body?document.body.innerText:''");
        if (text == "\"\"" || text == "null") { MessageBox.Show("This page has no text to pull yet.", st.Name); return; }
        tabs.SelectedIndex = 0;
        await shop.CoreWebView2.ExecuteScriptAsync("aiReceivePaste(" + text + "," + JsString(st.Name) + ",true)");
    }

    async Task SelfTest() {
        try {
            string counts = await shop.CoreWebView2.ExecuteScriptAsync("JSON.stringify({customers:db.customers.length,invoices:db.invoices.length,name:!!db.settings.name,ai:typeof aiReceivePaste})");
            log.AppendLine("shop: " + counts);
            Store st = stores[0];
            var done = new TaskCompletionSource<bool>();
            EventHandler<CoreWebView2NavigationCompletedEventArgs> h = (s, e) => { log.AppendLine("napa load ok=" + e.IsSuccess + " status=" + e.WebErrorStatus); done.TrySetResult(true); };
            st.View.CoreWebView2.NavigationCompleted += h;
            st.View.CoreWebView2.Navigate(st.Home);
            await Task.WhenAny(done.Task, Task.Delay(30000));
            log.AppendLine("napa title: " + st.View.CoreWebView2.DocumentTitle);
            string text = await st.View.CoreWebView2.ExecuteScriptAsync("document.body?document.body.innerText:''");
            await shop.CoreWebView2.ExecuteScriptAsync("aiReceivePaste(" + text + ",'NAPA',false)");
            string got = await shop.CoreWebView2.ExecuteScriptAsync("JSON.stringify({pasteChars:$('ai_paste').value.length,editorShown:!$('tab-editor').classList.contains('hidden'),status:$('ai_pasteStatus').textContent})");
            log.AppendLine("pull: " + got);
            // local AI round trip through the app
            await shop.CoreWebView2.ExecuteScriptAsync("window.__t='';window.chrome.webview.addEventListener('message',function(e){if(e.data&&e.data.id&&e.data.id.indexOf('st')==0)__t+=JSON.stringify(e.data)+' | ';});" +
                "window.chrome.webview.postMessage({kind:'ollama',id:'st1',path:'/api/tags',body:null,timeout:5});" +
                "window.chrome.webview.postMessage({kind:'ollama',id:'st2',path:'/api/chat',body:JSON.stringify({model:'x',messages:[{role:'user',content:'hi'}],stream:false,format:'json'}),timeout:20});" +
                "window.chrome.webview.postMessage({kind:'ollama',id:'st3',path:'/../evil',body:null,timeout:5});");
            for (int i = 0; i < 40; i++) { string t = await shop.CoreWebView2.ExecuteScriptAsync("window.__t"); if (t.Split('|').Length > 2) break; await Task.Delay(500); }
            await Task.Delay(1000);
            log.AppendLine("bridge: " + await shop.CoreWebView2.ExecuteScriptAsync("window.__t"));
            if (Environment.GetCommandLineArgs().Contains("--stores")) {
                log.AppendLine("stores at start: " + string.Join(", ", stores.Select(x => x.Name)));
                log.AppendLine("names: " + NameFromTitle("O'Reilly Auto Parts - Shop Online | Free Pickup", "https://www.oreillyauto.com/") + " / " +
                    NameFromTitle("Sign In", "https://www.carquest.com/login") + " / " + NameFromHost("https://shop.advanceautoparts.com/") + " / " + (FixUrl("not a site") ?? "rejected"));
                int before = stores.Count;
                AddStore("rockauto.com", null);
                Store added = stores.Last();
                log.AppendLine("added tab, first label: " + added.Page.Text.Trim());
                for (int i = 0; i < 25 && added.AutoName; i++) await Task.Delay(1000);
                log.AppendLine("auto label after load: " + added.Page.Text.Trim() + " (title was: " + added.View.CoreWebView2.DocumentTitle + ")");
                log.AppendLine("saved file has it: " + File.ReadAllText(StoresFile).Contains(added.Id));
                // rename + remove go through the same message handler the Settings page uses
                await shop.CoreWebView2.ExecuteScriptAsync("chrome.webview.postMessage({kind:'store-rename',id:'" + added.Id + "',name:'My Test Store'})");
                await Task.Delay(800); log.AppendLine("after rename: " + added.Page.Text.Trim());
                await shop.CoreWebView2.ExecuteScriptAsync("chrome.webview.postMessage({kind:'store-remove',id:'" + added.Id + "'})");
                await Task.Delay(800); log.AppendLine("after remove: tabs=" + tabs.TabPages.Count + " stores=" + stores.Count + " (was " + before + ") file has it: " + File.ReadAllText(StoresFile).Contains(added.Id));
            }
            if (Environment.GetCommandLineArgs().Contains("--setup")) {
                var seen = new List<string>();
                aiLabel.TextChanged += (s, e) => { if (seen.Count == 0 || seen[seen.Count - 1] != aiLabel.Text) seen.Add(aiLabel.Text + (aiBar.Visible ? " [" + aiBar.Value + "%]" : "")); };
                await EnsureLocalAI(true);
                log.AppendLine("setup steps: " + string.Join(" || ", seen.Where((x, i) => i < 3 || i > seen.Count - 4)));
            }
        } catch (Exception e) { log.AppendLine("selftest error: " + e.Message); }
        File.WriteAllText(Path.Combine(Program.Root, "selftest.txt"), log.ToString());
        Close();
    }
}
