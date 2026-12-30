// Mechanic Shop AI - tabbed window: the shop app plus built-in browser tabs for parts stores.
// The WebView2 DLLs are embedded and unpacked to %LOCALAPPDATA%\MechanicShopAI\bin.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Net;
using System.Web.Script.Serialization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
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
            if (!WaitForOldCopy(args)) return;
#if UPDATETEST
            Root = Environment.GetEnvironmentVariable("MECHSHOP_ROOT");
#else
            Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MechanicShopAI");
#endif
            Bin = Path.Combine(Root, "bin");
            Directory.CreateDirectory(Bin);
            foreach (string name in new[] { "Microsoft.Web.WebView2.Core.dll", "Microsoft.Web.WebView2.WinForms.dll", "WebView2Loader.dll", "MechanicShopAI.html" })
                Unpack(name, Path.Combine(name.EndsWith(".html") ? Root : Bin, name));
            AppDomain.CurrentDomain.AssemblyResolve += (s, e) => {
                string f = Path.Combine(Bin, new AssemblyName(e.Name).Name + ".dll");
                return File.Exists(f) ? Assembly.LoadFrom(f) : null;
            };
            // keep a note of any unexpected error instead of closing silently
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) => { try { File.AppendAllText(Path.Combine(Root, "error-log.txt"), DateTime.Now + " " + e.Exception + "\r\n\r\n"); } catch { } };
            AppDomain.CurrentDomain.UnhandledException += (s, e) => { try { File.AppendAllText(Path.Combine(Root, "error-log.txt"), DateTime.Now + " " + e.ExceptionObject + "\r\n\r\n"); } catch { } };
            Application.EnableVisualStyles();
            Run(args);
        } catch (Exception e) {
            MessageBox.Show("Could not start Mechanic Shop AI:\n" + e.Message, "Mechanic Shop AI");
        }
    }
    // After an update, the old window and its browser engine must be completely closed before the saved data is opened again.
    static bool WaitForOldCopy(string[] args) {
        int i = Array.IndexOf(args, "--after-update"); if (i < 0) return true;
        foreach (string a in args.Skip(i + 1).Take(2)) {
            int id; if (!int.TryParse(a, out id)) continue;
            try { using (var p = System.Diagnostics.Process.GetProcessById(id)) if (!p.WaitForExit(30000)) {
                MessageBox.Show("Mechanic Shop AI was updated, but the old window is still closing.\n\nClose any other Mechanic Shop AI windows, then open the app again.", "Mechanic Shop AI"); return false; } }
            catch (ArgumentException) { } // already gone
        }
        return true;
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

// Tab strip that can draw itself dark (Windows' own tabs are always light)
class ShopTabs : TabControl {
    [StructLayout(LayoutKind.Sequential)] struct PS { public IntPtr hdc; public int erase, l, t, r, b, restore, inc; [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] x; }
    [DllImport("user32.dll")] static extern IntPtr BeginPaint(IntPtr h, ref PS p);
    [DllImport("user32.dll")] static extern bool EndPaint(IntPtr h, ref PS p);
    bool dark; public bool Dark { get { return dark; } set { dark = value; Invalidate(true); } }
    protected override void WndProc(ref Message m) {
        if (dark && m.Msg == 0x14) { m.Result = (IntPtr)1; return; }
        if (!dark || m.Msg != 0x0F || Width < 1 || Height < 1) { base.WndProc(ref m); return; }
        PS p = new PS(); IntPtr dc = BeginPaint(Handle, ref p);
        try {
            using (Bitmap b = new Bitmap(Width, Height)) {
                using (Graphics g = Graphics.FromImage(b)) Draw(g);
                using (Graphics g = Graphics.FromHdc(dc)) g.DrawImageUnscaled(b, 0, 0);
            }
        } finally { EndPaint(Handle, ref p); }
    }
    void Draw(Graphics g) {
        g.Clear(Theme.Back);
        for (int i = 0; i < TabCount; i++) {
            Rectangle r = GetTabRect(i); bool on = i == SelectedIndex;
            using (Brush br = new SolidBrush(on ? Theme.Panel : Theme.Back)) g.FillRectangle(br, r);
            if (on) using (Brush br = new SolidBrush(Color.FromArgb(74, 144, 208))) g.FillRectangle(br, r.X, r.Y, r.Width, 3);
            TextRenderer.DrawText(g, TabPages[i].Text.Trim(), Font, r, on ? Theme.Text : Theme.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }
}
static class Theme {
    public static readonly Color Back = Color.FromArgb(16, 22, 29), Panel = Color.FromArgb(36, 46, 57), Text = Color.FromArgb(226, 231, 237), Dim = Color.FromArgb(151, 164, 178), Page = Color.FromArgb(20, 26, 33);
    public static readonly Color LightBtn = Color.FromArgb(232, 236, 241), DarkBtn = Color.FromArgb(58, 71, 85);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int size);
    public static void TitleBar(Form f, bool dark) { try { int v = dark ? 1 : 0; DwmSetWindowAttribute(f.Handle, 20, ref v, 4); } catch { } }
}

class ShopForm : Form {
    ShopTabs tabs = new ShopTabs();    WebView2 shop;
    CoreWebView2Environment env;
    bool selfTest; StringBuilder log = new StringBuilder();
    StatusStrip status = new StatusStrip { SizingGrip = false };
    ToolStripStatusLabel aiLabel = new ToolStripStatusLabel("");
    ToolStripProgressBar aiBar = new ToolStripProgressBar();
    ToolStripButton aiSetupBtn = new ToolStripButton("Set up free AI") { ForeColor = Color.FromArgb(107, 79, 187), Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) };
    const string Model = "llama3.1:8b";
    bool setupRunning;

    // Parts store tabs. The list is saved in stores.json and managed from Settings → Parts Store Tabs.
    class Store {
        public string Id, Name, Home; public bool AutoName; public WebView2 View; public TextBox Address; public TabPage Page;
        // pick mode + the message strip under the toolbar
        public Button PickBtn; public Panel Strip; public Label StripText; public FlowLayoutPanel StripBtns;
        public bool Picking; public string StripKind = "", CartUrl = "", DismissedUrl = "";
    }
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
        tabs.TabPages.Add(MakeStoreTab(st)); ApplyTheme(dark);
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
        BuildUpdateUi();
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
        ApplyTheme(File.Exists(ThemeFile) && File.ReadAllText(ThemeFile).Trim() == "dark");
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
        st.PickBtn = Btn("Pick Parts", 110, (s, e) => SetPick(st, !st.Picking));
        st.PickBtn.BackColor = Color.FromArgb(31, 157, 85); st.PickBtn.ForeColor = Color.White; st.PickBtn.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
        right.Controls.Add(st.PickBtn);
        right.Controls.Add(pull);
        Button rm = Btn("✕ Remove Tab", 142, (s, e) => { if (ConfirmRemove(st)) RemoveStore(st); });
        rm.BackColor = Color.FromArgb(214, 69, 69); rm.ForeColor = Color.White;
        right.Controls.Add(rm);
        st.Address = new TextBox { Dock = DockStyle.Fill, Font = new Font("Segoe UI", 11f) };
        st.Address.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Go(st, st.Address.Text.Trim()); } };
        Panel mid = new Panel { Dock = DockStyle.Fill, Padding = new Padding(6, 5, 6, 0), BackColor = Color.Transparent }; mid.Controls.Add(st.Address);
        bar.Controls.Add(mid); bar.Controls.Add(left); bar.Controls.Add(right);
        // message strip under the toolbar (pick mode, cart found, results)
        st.Strip = new Panel { Dock = DockStyle.Top, Height = 40, Padding = new Padding(10, 4, 6, 4), BackColor = Color.FromArgb(255, 244, 214), Visible = false };
        st.StripText = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Font = new Font("Segoe UI", 10f), ForeColor = Color.FromArgb(40, 40, 40), AutoEllipsis = true };
        st.StripBtns = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, BackColor = Color.Transparent };
        st.Strip.Controls.Add(st.StripText); st.Strip.Controls.Add(st.StripBtns);
        // order matters for docking: toolbar on top, strip under it, page fills the rest
        st.Page.Controls.Add(st.View); st.Page.Controls.Add(st.Strip); st.Page.Controls.Add(bar);
        return st.Page;
    }
    // show a message under the toolbar with up to two buttons
    void ShowStrip(Store st, string kind, string text, string b1, Action a1, string b2, Action a2) {
        if (InvokeRequired) { BeginInvoke((Action)(() => ShowStrip(st, kind, text, b1, a1, b2, a2))); return; }
        st.StripKind = kind; st.StripText.Text = text;
        st.Strip.BackColor = kind == "pick" ? Color.FromArgb(226, 245, 233) : Color.FromArgb(255, 244, 214);
        st.StripBtns.Controls.Clear();
        if (b1 != null) { Button b = Btn(b1, Math.Max(90, TextRenderer.MeasureText(b1, Font).Width + 34), (s, e) => a1()); b.BackColor = Color.FromArgb(31, 45, 61); b.ForeColor = Color.White; st.StripBtns.Controls.Add(b); }
        if (b2 != null) st.StripBtns.Controls.Add(Btn(b2, Math.Max(80, TextRenderer.MeasureText(b2, Font).Width + 30), (s, e) => a2()));
        st.Strip.Visible = true;
    }
    void HideStrip(Store st) { st.StripKind = ""; st.Strip.Visible = false; }
    void SetPick(Store st, bool on) {
        if (st.View.CoreWebView2 == null) return;
        st.Picking = on;
        st.PickBtn.Text = on ? "Done" : "Pick Parts";
        st.PickBtn.BackColor = on ? Color.FromArgb(214, 69, 69) : Color.FromArgb(31, 157, 85);
        try { st.View.CoreWebView2.PostWebMessageAsJson("{\"kind\":\"pick-mode\",\"on\":" + (on ? "true" : "false") + "}"); } catch { }
        if (on) ShowStrip(st, "pick", "Pick mode: click each part on the page to add it to the invoice. Click Done (or press Esc) when you're finished.", "Done", () => SetPick(st, false), null, null);
        else if (st.StripKind == "pick") HideStrip(st);
    }
    void OfferCart(Store st) {
        ShowStrip(st, "cart", "This looks like your cart. Add all of its parts to the invoice?", "Add cart to invoice", async () => await AddCart(st),
            "Not now", () => { st.DismissedUrl = st.CartUrl; HideStrip(st); });
    }
    async Task AddCart(Store st) {
        if (st.View.CoreWebView2 == null) return;
        ShowStrip(st, "busy", "Reading your cart…", null, null, null, null);
        string text = await PageText(st, true);
        await shop.CoreWebView2.ExecuteScriptAsync("aiReceiveCart(" + text + "," + JsString(st.Name) + "," + JsString(st.Id) + ")");
    }
    // the page's text, with any exact product info the page carries put first; cart=true prefers the main content area
    async Task<string> PageText(Store st, bool cart) {
        string js = "(function(){var m=" + (cart ? "document.querySelector('main,[role=main]')" : "null") + ";var t=(m&&m.innerText.length>200?m:document.body||{}).innerText||'';" +
                    "var d=window.__msPageData?window.__msPageData():[];var h=d.length?'Exact product info from the page: '+d.map(function(p){return p.name+(p.num?' | part # '+p.num:'')+(p.price?' | $'+p.price:'');}).join('; ')+'\\n\\n':'';return h+t;})()";
        return await st.View.CoreWebView2.ExecuteScriptAsync(js);
    }
    // Runs inside every store page (and its frames). Only reads the page; in pick mode it stops clicks
    // from doing anything on the site and sends the clicked part's text to the app instead.
    const string StoreScript = @"(function(){
if(window.__msPick) return; window.__msPick=1;
var isTop=(window===window.top);
function send(m){ try{ if(isTop) window.chrome.webview.postMessage(m); else window.top.postMessage({__ms:m},'*'); }catch(e){} }
var on=false, hov=null, css=null;
function style(){ if(css) return; css=document.createElement('style'); css.textContent='.__msHov{outline:3px solid #1f9d55!important;outline-offset:2px;cursor:copy!important}.__msOk{outline:3px solid #1f9d55!important;background-color:rgba(31,157,85,.10)!important}'; (document.head||document.documentElement).appendChild(css); }
function setMode(v){ on=v; style(); if(!v&&hov){ hov.classList.remove('__msHov'); hov=null; } if(isTop) for(var i=0;i<window.frames.length;i++){ try{ window.frames[i].postMessage({__msMode:v},'*'); }catch(e){} } }
window.addEventListener('message',function(e){ var d=e.data; if(!d||typeof d!=='object') return; if('__msMode' in d) setMode(!!d.__msMode); else if(isTop&&d.__ms&&typeof d.__ms==='object'&&d.__ms.kind==='pick') send(d.__ms); });
if(isTop&&window.chrome&&window.chrome.webview) window.chrome.webview.addEventListener('message',function(e){ var d=e.data||{}; if(d.kind==='pick-mode') setMode(!!d.on); });
var priceRe=/\$\s?\d[\d,]*\.\d\d/;
function card(el){ var best=el,n=el; for(var i=0;i<12&&n&&n!==document.body&&n!==document.documentElement;i++,n=n.parentElement){ var t=n.innerText||''; if(t.length>2500) break; best=n; if(priceRe.test(t)&&t.length>25) return n; } return best; }
function ld(){ var out=[]; document.querySelectorAll('script[type=""application/ld+json""]').forEach(function(s){ try{ (function walk(o){ if(!o||typeof o!=='object') return; if(Array.isArray(o)){ o.forEach(walk); return; } if(o['@graph']) walk(o['@graph']); var t=[].concat(o['@type']||[]).join(' '); if(/Product/.test(t)){ var of=[].concat(o.offers||[])[0]||{}; var b=o.brand?(o.brand.name||o.brand):''; var nm=String(o.name||''); if(b&&typeof b==='string'&&nm.toLowerCase().indexOf(b.toLowerCase())<0) nm=b+' '+nm; out.push({name:nm,num:String(o.mpn||o.sku||o.productID||''),price:String(of.price||of.lowPrice||'')}); } if(o.itemListElement) walk(o.itemListElement); if(o.item) walk(o.item); })(JSON.parse(s.textContent)); }catch(e){} }); return out; }
window.__msPageData=ld;
function micro(c){ function g(p){ var e=c.querySelector('[itemprop=""'+p+'""]')||(c.getAttribute&&c.getAttribute('itemprop')===p?c:null); return e?String(e.getAttribute('content')||e.textContent||'').trim():''; } return {name:g('name'),num:g('mpn')||g('sku')||g('productID'),price:g('price')}; }
function info(c,t){ var m=micro(c); var l={}; ld().forEach(function(p){ if(!l.name&&p.name&&t.indexOf(p.name.slice(-20))>=0) l=p; }); return {name:m.name||l.name||'',num:m.num||l.num||'',price:m.price||l.price||''}; }
document.addEventListener('mouseover',function(e){ if(!on) return; var c=card(e.target); if(hov===c) return; if(hov) hov.classList.remove('__msHov'); hov=c; c.classList.add('__msHov'); },true);
['mousedown','mouseup','pointerdown','pointerup','dblclick','submit'].forEach(function(ev){ document.addEventListener(ev,function(e){ if(on){ e.preventDefault(); e.stopPropagation(); } },true); });
document.addEventListener('click',function(e){ if(!on) return; e.preventDefault(); e.stopPropagation(); e.stopImmediatePropagation(); var c=card(e.target); var t=String(c.innerText||'').trim().slice(0,3000); if(!t) return; c.classList.remove('__msHov'); c.classList.add('__msOk'); send({kind:'pick',text:t,data:JSON.stringify(info(c,t))}); },true);
document.addEventListener('keydown',function(e){ if(on&&e.key==='Escape'){ if(isTop) send({kind:'pick-stop'}); } },true);
if(isTop){ var last=''; setInterval(function(){ if(!document.body) return; var h=(document.title+' '+location.pathname+' '+location.hash).toLowerCase(); var cart=/cart|basket|shopping.?bag|quote|order.?review/.test(h)&&!/checkout\/(payment|confirm)/.test(h)&&priceRe.test(document.body.innerText); var k=location.href+'|'+cart; if(k===last) return; last=k; send({kind:'page',cart:cart,url:location.href}); },1500); }
})();";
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
        // self-tests get their own storage so they can never touch (or lock) the real customers and invoices
        env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Program.Root, selfTest ? "WebData-selftest" : "WebData"));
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
            if (kind == "theme") {
                bool on = m.ContainsKey("dark") && m["dark"] is bool && (bool)m["dark"]; if (on == dark) return;
                ApplyTheme(on); try { File.WriteAllText(ThemeFile, on ? "dark" : "light"); } catch { } return;
            }
            if (kind == "store-list") { SendStores(); return; }
            if (kind == "store-add") { AddStore(arg("url"), arg("name")); return; }
            if (kind == "store-rename" || kind == "store-remove") {
                Store st = stores.FirstOrDefault(x => x.Id == arg("id")); if (st == null) return;
                if (kind == "store-rename") RenameStore(st, arg("name")); else RemoveStore(st);
                return;
            }
            if (kind == "autobackup") { if (!selfTest) AutoBackup(arg("data")); return; }
            if (kind == "empty-check") { if (!selfTest) await OfferRestore(); return; }
            if (kind == "store-msg") {
                Store st = stores.FirstOrDefault(x => x.Id == arg("id")); if (st == null) return;
                string msg = arg("msg");
                if (st.Picking) ShowStrip(st, "pick", msg, "Done", () => SetPick(st, false), null, null);
                else if (m.ContainsKey("busy")) ShowStrip(st, "busy", msg, null, null, null, null);
                else if (m.ContainsKey("undo")) ShowStrip(st, "result", msg, "View invoice", () => { tabs.SelectedIndex = 0; HideStrip(st); },
                    "Undo", async () => { await shop.CoreWebView2.ExecuteScriptAsync("aiUndoCart(" + JsString(st.Id) + ")"); });
                else ShowStrip(st, "result", msg, "View invoice", () => { tabs.SelectedIndex = 0; HideStrip(st); }, "Close", () => HideStrip(st));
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
#if UPDATETEST
            await PracticeRun();
#else
            if (selfTest) { await SelfTest(); return; }
            try { await CheckAfterUpdate(); } catch { }
            var cleaned = Task.Run(() => Updater.CleanUp());
            var checkedUpdate = CheckForUpdate(false);
            await EnsureLocalAI(false);
#endif
        };
        // the ?v= stamp makes sure an updated app never shows an old cached copy of the page (saved data is unaffected)
        shop.CoreWebView2.Navigate(new Uri(Path.Combine(Program.Root, "MechanicShopAI.html")).AbsoluteUri + "?v=" + File.GetLastWriteTimeUtc(Application.ExecutablePath).Ticks);

        foreach (Store st in stores.ToList()) await SetupStoreView(st, !selfTest);
    }

    async Task SetupStoreView(Store me, bool navigate) {
        await me.View.EnsureCoreWebView2Async(env);
        me.View.CoreWebView2.NewWindowRequested += (s, e) => { e.Handled = true; me.View.CoreWebView2.Navigate(e.Uri); };
        me.View.CoreWebView2.SourceChanged += (s, e) => { me.Address.Text = me.View.Source.AbsoluteUri; };
        await me.View.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(StoreScript);
        // messages from the store page: a picked part, Esc in pick mode, or "this page is (not) a cart"
        me.View.CoreWebView2.WebMessageReceived += async (s, e) => {
            Dictionary<string, object> m;
            try { m = new JavaScriptSerializer { MaxJsonLength = 4 * 1024 * 1024 }.Deserialize<Dictionary<string, object>>(e.WebMessageAsJson); } catch { return; }
            string kind = m != null && m.ContainsKey("kind") ? m["kind"] as string : null;
            Func<string, string> arg = k => m.ContainsKey(k) ? Convert.ToString(m[k]) : "";
            if (kind == "pick") {
                if (!me.Picking) return;
                string text = arg("text"); if (text.Length > 3000) text = text.Substring(0, 3000);
                string data = arg("data"); if (data.Length > 4000) data = "{}";
                await shop.CoreWebView2.ExecuteScriptAsync("aiReceivePick(" + JsString(text) + "," + JsString(data) + "," + JsString(me.Name) + "," + JsString(me.Id) + ")");
            } else if (kind == "pick-stop") {
                if (me.Picking) SetPick(me, false);
            } else if (kind == "page") {
                if (me.Picking) { try { me.View.CoreWebView2.PostWebMessageAsJson("{\"kind\":\"pick-mode\",\"on\":true}"); } catch { } return; }
                bool cart = m.ContainsKey("cart") && m["cart"] is bool && (bool)m["cart"];
                me.CartUrl = arg("url");
                if (cart && me.CartUrl != me.DismissedUrl && me.StripKind != "busy" && me.StripKind != "result") OfferCart(me);
                else if (!cart && me.StripKind == "cart") HideStrip(me);
            }
        };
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

    // ---------- dark mode (chosen on the Settings page; remembered here so the window opens dark without a white flash) ----------
    bool dark; string ThemeFile { get { return Path.Combine(Program.Root, "theme.txt"); } }
    void ApplyTheme(bool on) {
        dark = on; tabs.Dark = on; Theme.TitleBar(this, on);
        BackColor = on ? Theme.Back : SystemColors.Control;
        status.BackColor = on ? Theme.Back : SystemColors.Control; status.ForeColor = on ? Theme.Text : SystemColors.ControlText;
        status.RenderMode = on ? ToolStripRenderMode.System : ToolStripRenderMode.ManagerRenderMode;
        foreach (ToolStripItem i in status.Items) if (i != aiSetupBtn) i.ForeColor = status.ForeColor;
        aiSetupBtn.ForeColor = on ? Color.FromArgb(185, 171, 236) : Color.FromArgb(107, 79, 187);
        updBar.BackColor = on ? Color.FromArgb(29, 47, 66) : Color.FromArgb(226, 240, 252); updText.ForeColor = on ? Theme.Text : Color.FromArgb(28, 39, 51);
        shop.DefaultBackgroundColor = on ? Theme.Page : Color.White;
        foreach (TabPage p in tabs.TabPages) { p.BackColor = on ? Theme.Page : SystemColors.Window; ThemeButtons(p); }
        ThemeButtons(updBar);
    }
    void ThemeButtons(Control c) {
        foreach (Control k in c.Controls) {
            if (k is Button) {
                if (dark && k.BackColor == Theme.LightBtn) { k.BackColor = Theme.DarkBtn; k.ForeColor = Theme.Text; }
                else if (!dark && k.BackColor == Theme.DarkBtn) { k.BackColor = Theme.LightBtn; k.ForeColor = SystemColors.ControlText; }
            } else if (k is TextBox) { k.BackColor = dark ? Theme.Panel : SystemColors.Window; k.ForeColor = dark ? Theme.Text : SystemColors.WindowText; ((TextBox)k).BorderStyle = dark ? BorderStyle.FixedSingle : BorderStyle.Fixed3D; }
            else if (!(k is WebView2)) ThemeButtons(k);
        }
    }

    // ---------- updates ----------
    Panel updBar = new Panel { Dock = DockStyle.Top, Height = 46, Padding = new Padding(12, 6, 8, 6), BackColor = Color.FromArgb(226, 240, 252), Visible = false };
    Label updText = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Font = new Font("Segoe UI", 10.5f), ForeColor = Color.FromArgb(28, 39, 51) };
    Button updNow, updLater;
    ToolStripDropDownButton verBtn = new ToolStripDropDownButton("Version " + Updater.Show(Updater.Current));
    UpdateInfo update; bool updating;
    string SkipFile { get { return Path.Combine(Program.Root, "update-skip.txt"); } }
    string DoneFile { get { return Path.Combine(Program.Root, "update-done.txt"); } }

    void BuildUpdateUi() {
        updNow = Btn("Update now", 120, async (s, e) => await UpdateNow());
        updNow.BackColor = Color.FromArgb(46, 125, 79); updNow.ForeColor = Color.White; updNow.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
        updLater = Btn("Later", 80, (s, e) => updBar.Visible = false);
        FlowLayoutPanel right = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, BackColor = Color.Transparent };
        right.Controls.Add(updNow); right.Controls.Add(updLater);
        updBar.Controls.Add(updText); updBar.Controls.Add(right); Controls.Add(updBar);
        verBtn.DropDownItems.Add("Check for updates", null, async (s, e) => await CheckForUpdate(true));
        ToolStripItem back = verBtn.DropDownItems.Add("Go back to the previous version…", null, async (s, e) => await GoBack());
        verBtn.DropDownOpening += (s, e) => back.Enabled = File.Exists(Updater.PreviousFile(Program.Root));
        status.Items.Add(verBtn);
    }
    async Task CheckForUpdate(bool asked) {
        if (updating) return;
        try {
            update = await Task.Run(() => Updater.Check("Mechanic-Shop-AI.exe"));
            if (update == null) { TestNote("up to date"); if (asked) Tell("You have the newest version (" + Updater.Show(Updater.Current) + ").", false); return; }
            string skip = File.Exists(SkipFile) ? File.ReadAllText(SkipFile).Trim() : "";
            if (!asked && skip == update.Ver.ToString()) { TestNote("skipped " + skip); return; }
            updText.Text = "Version " + Updater.Show(update.Ver) + " of Mechanic Shop AI is available."; updBar.Visible = true;
            TestNote("offered " + Updater.Show(update.Ver));
        } catch (Exception e) { TestNote("check failed: " + e.Message); if (asked) Tell("Couldn't check for updates: " + e.Message, true); }
    }
    // true when it's safe to restart (nothing half-typed on screen, no AI download running)
    async Task<bool> ReadyToRestart() {
        if (setupRunning) { Tell("The free AI is still being set up. Update once that's finished.", true); return false; }
        string open = await shop.CoreWebView2.ExecuteScriptAsync("(function(){var v=function(s){return [].some.call(document.querySelectorAll(s),function(e){return e.offsetParent&&e.value.trim();});};return v('.p_desc,.l_desc,#i_desc,#c_name');})()");
        if (open == "true") { Tell("You have an invoice or customer open. Save it (or clear it) first, then update.", true); return false; }
        return true;
    }
    // A backup made right before the program changes, kept for good. Returns the customer and invoice counts, or throws.
    async Task<int[]> BackupBefore(string what) {
        string js = await shop.CoreWebView2.ExecuteScriptAsync("localStorage.getItem('mechanicShopData')");
        string json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<string>(js);
        if (json == null) return new[] { 0, 0 };
        int[] n = Counts(json); if (n == null) throw new Exception("a backup of your data couldn't be made first.");
        Directory.CreateDirectory(BackupDir);
        string f = Path.Combine(BackupDir, "before-" + what + "-" + DateTime.Now.ToString("yyyy-MM-dd-HHmmss") + ".json");
        File.WriteAllText(f, json, new UTF8Encoding(false));
        if (File.ReadAllText(f, Encoding.UTF8) != json) throw new Exception("a backup of your data couldn't be made first.");
        File.WriteAllText(DoneFile, n[0] + "|" + n[1] + "|" + f, Encoding.UTF8);
        return n;
    }
    async Task UpdateNow() {
        if (updating || update == null || !await ReadyToRestart()) return;
        if (!AskUpdate(update)) return;
        updating = true; updNow.Enabled = updLater.Enabled = false; tabs.Enabled = false; // nothing can be typed that the restart would lose
        try {
            await BackupBefore("update-" + Updater.Show(update.Ver));
            Action<int> p = n => { try { BeginInvoke((Action)(() => updText.Text = "Downloading version " + Updater.Show(update.Ver) + "… " + n + "%")); } catch { } };
            string file = await Task.Run(() => Updater.Download(update, Program.Root, p));
            await Task.Run(() => Updater.Swap(file, Program.Root));
            Restart();
        } catch (Exception e) {
            try { File.Delete(DoneFile); } catch { }
            updating = false; tabs.Enabled = updNow.Enabled = updLater.Enabled = true;
            updText.Text = "Version " + Updater.Show(update.Ver) + " of Mechanic Shop AI is available.";
            Tell("The update didn't finish: " + e.Message + "\n\nNothing was changed, and you can keep using the app.", true);
        }
    }
    async Task GoBack() {
        string prev = Updater.PreviousFile(Program.Root); if (updating || !File.Exists(prev) || !await ReadyToRestart()) return;
        var pi = System.Diagnostics.FileVersionInfo.GetVersionInfo(prev); string pv = pi.FileMajorPart + "." + pi.FileMinorPart;
        if (!Confirm("Go back to version " + pv + "?\n\nYour customers and invoices stay as they are. You won't be asked to update to version " + Updater.Show(Updater.Current) + " again unless you click Check for updates.")) return;
        updating = true; tabs.Enabled = false;
        try {
            await BackupBefore("going-back");
            string copy = Path.Combine(Program.Root, "update", "back.exe"); Directory.CreateDirectory(Path.GetDirectoryName(copy)); File.Copy(prev, copy, true);
            await Task.Run(() => Updater.Swap(copy, Program.Root)); try { File.Delete(copy); } catch { }
            File.WriteAllText(SkipFile, Updater.Current.ToString());
            Restart();
        } catch (Exception e) { try { File.Delete(DoneFile); } catch { } updating = false; tabs.Enabled = true; Tell("Couldn't go back: " + e.Message + "\n\nNothing was changed.", true); }
    }
    // The new copy waits for this one AND its browser engine to be completely gone before it opens the saved data.
    void Restart() {
        uint browser = shop.CoreWebView2.BrowserProcessId;
        System.Diagnostics.Process.Start(Application.ExecutablePath, "--after-update " + System.Diagnostics.Process.GetCurrentProcess().Id + " " + browser);
        Close();
    }
    // First start after an update: make sure everything that was there before is still there.
    async Task CheckAfterUpdate() {
        if (!File.Exists(DoneFile)) return;
        string[] d = File.ReadAllText(DoneFile, Encoding.UTF8).Split(new[] { '|' }, 3); File.Delete(DoneFile);
        int c = int.Parse(d[0]), i = int.Parse(d[1]);
        string js = await shop.CoreWebView2.ExecuteScriptAsync("localStorage.getItem('mechanicShopData')");
        string json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<string>(js);
        int[] n = json == null ? new[] { 0, 0 } : Counts(json) ?? new[] { 0, 0 };
        if (n[0] >= c && n[1] >= i) {
            Status("Now on version " + Updater.Show(Updater.Current) + ". All " + n[0] + " customers and " + n[1] + " invoices are here.", -1);
            TestNote("after update: " + n[0] + " customers, " + n[1] + " invoices, all here"); await Task.Delay(selfTest ? 0 : 6000); return;
        }
        TestNote("after update: MISSING DATA");
        restoreAsked = true;
        if (!Confirm("After the update, some customers or invoices are missing.\n\nRestore the backup made just before the update (" + c + " customers, " + i + " invoices)?")) return;
        string back = File.ReadAllText(d[2], Encoding.UTF8);
        await shop.CoreWebView2.ExecuteScriptAsync("(function(){localStorage.setItem('mechanicShopData'," + JsString(back) + ");location.reload();})()");
        TestNote("restored");
    }
    bool AskUpdate(UpdateInfo u) {
#if UPDATETEST
        return true;
#else
        using (Form f = new Form { Text = "Update Mechanic Shop AI", ClientSize = new Size(540, 400), FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, StartPosition = FormStartPosition.CenterParent, Font = new Font("Segoe UI", 10f), BackColor = Color.White }) {
            Label h = new Label { Text = "What's new in version " + Updater.Show(u.Ver), Font = new Font("Segoe UI", 13f, FontStyle.Bold), Left = 18, Top = 14, Width = 500, Height = 28 };
            TextBox n = new TextBox { Text = u.Notes, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Left = 20, Top = 50, Width = 500, Height = 226, BackColor = Color.White, TabStop = false };
            Label s = new Label { Text = "A backup of your customers and invoices is made first. The app then closes and opens again by itself.", ForeColor = Color.FromArgb(90, 100, 112), Left = 18, Top = 286, Width = 504, Height = 44 };
            Button y = new Button { Text = "Update now", DialogResult = DialogResult.Yes, Left = 290, Top = 346, Width = 120, Height = 36, BackColor = Color.FromArgb(46, 125, 79), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
            Button l = new Button { Text = "Not now", DialogResult = DialogResult.Cancel, Left = 420, Top = 346, Width = 100, Height = 36 };
            f.Controls.AddRange(new Control[] { y, l, h, n, s }); f.CancelButton = l;
            return f.ShowDialog(this) == DialogResult.Yes;
        }
#endif
    }
    bool Confirm(string text) {
#if UPDATETEST
        TestNote("asked: " + text.Replace("\n", " ")); return true;
#else
        return MessageBox.Show(this, text, "Mechanic Shop AI", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
#endif
    }
    void Tell(string text, bool problem) {
#if UPDATETEST
        TestNote((problem ? "problem: " : "info: ") + text.Replace("\n", " "));
#else
        MessageBox.Show(this, text, "Mechanic Shop AI", MessageBoxButtons.OK, problem ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
#endif
    }
    void TestNote(string s) {
#if UPDATETEST
        File.AppendAllText(Path.Combine(Program.Root, "test-log.txt"), "v" + Updater.Show(Updater.Current) + " " + s + "\r\n");
#endif
    }
#if UPDATETEST
    // practice run with made-up data: seed it once, note a fingerprint of the saved data, then do what MECHSHOP_DO says
    async Task PracticeRun() {
        string seed = Path.Combine(Program.Root, "seed.json"), todo = Path.Combine(Program.Root, "do.txt");
        if (File.Exists(seed)) {
            string s = File.ReadAllText(seed, Encoding.UTF8); File.Delete(seed);
            await shop.CoreWebView2.ExecuteScriptAsync("localStorage.setItem('mechanicShopData'," + JsString(s) + ");location.reload()"); await Task.Delay(1500);
        }
        string js = await shop.CoreWebView2.ExecuteScriptAsync("localStorage.getItem('mechanicShopData')");
        using (var h = System.Security.Cryptography.SHA256.Create()) TestNote("saved data fingerprint " + BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(js))).Replace("-", "").Substring(0, 16) + " length " + js.Length);
        await CheckAfterUpdate(); await CheckForUpdate(false);
        string act = File.Exists(todo) ? File.ReadAllText(todo).Trim() : ""; if (act != "") File.Delete(todo);
        if (act == "typing") { await shop.CoreWebView2.ExecuteScriptAsync("newInvoice(db.customers[0].id);document.querySelector('.p_desc').value='half typed'"); await UpdateNow(); }
        if (act == "update") { await UpdateNow(); if (updating) return; }
        if (act == "back") { await GoBack(); if (updating) return; }
        TestNote("end"); Close();
    }
#endif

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

    // ---------- automatic backups of the customers and invoices ----------
    static string BackupDir { get { return Path.Combine(Program.Root, "backups"); } }
    static int[] Counts(string json) {
        try {
            var d = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Dictionary<string, object>>(json);
            var c = d["customers"] as System.Collections.ICollection; var i = d["invoices"] as System.Collections.ICollection;
            return new[] { c == null ? 0 : c.Count, i == null ? 0 : i.Count };
        } catch { return null; }
    }
    void AutoBackup(string json) {
        try {
            int[] n = Counts(json); if (n == null || n[0] + n[1] == 0) return; // never replace a backup with empty data
            Directory.CreateDirectory(BackupDir);
            string latest = Path.Combine(BackupDir, "latest.json"), tmp = latest + ".tmp";
            File.WriteAllText(tmp, json, new UTF8Encoding(false));
            if (File.Exists(latest)) File.Replace(tmp, latest, null); else File.Move(tmp, latest);
            File.WriteAllText(Path.Combine(BackupDir, DateTime.Now.ToString("yyyy-MM-dd") + ".json"), json, new UTF8Encoding(false));
            foreach (FileInfo f in new DirectoryInfo(BackupDir).GetFiles("20*.json").Where(f => f.LastWriteTime < DateTime.Now.AddDays(-30))) f.Delete();
        } catch { }
    }
    bool restoreAsked;
    async Task OfferRestore() {
        if (restoreAsked) return; restoreAsked = true;
        string latest = Path.Combine(BackupDir, "latest.json"); if (!File.Exists(latest)) return;
        string json = File.ReadAllText(latest, Encoding.UTF8); int[] n = Counts(json); if (n == null || n[0] + n[1] == 0) return;
        if (MessageBox.Show(this, "The app opened with no customers or invoices, but there is a backup from " + File.GetLastWriteTime(latest).ToString("MMM d 'at' h:mm tt") +
            " with " + n[0] + " customer" + (n[0] == 1 ? "" : "s") + " and " + n[1] + " invoice" + (n[1] == 1 ? "" : "s") + ".\n\nRestore it now?",
            "Restore your data", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        await shop.CoreWebView2.ExecuteScriptAsync("(function(){var d=" + JsString(json) + ";if(db.customers.length||db.invoices.length)return;localStorage.setItem('mechanicShopData',d);location.reload();})()");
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
        if (st.Picking) SetPick(st, false);
        string text = await PageText(st, false);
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
            string pickDir = Environment.GetCommandLineArgs().SkipWhile(a => a != "--picktest").Skip(1).FirstOrDefault();
            if (pickDir != null) {
                Store t = stores[0];
                for (int i = 0; i < 20 && t.View.CoreWebView2 == null; i++) await Task.Delay(500);
                Func<string, Task> nav = async url => {
                    var ok = new TaskCompletionSource<bool>();
                    EventHandler<CoreWebView2NavigationCompletedEventArgs> nh = (s, e) => ok.TrySetResult(true);
                    t.View.CoreWebView2.NavigationCompleted += nh; t.View.CoreWebView2.Navigate(url);
                    await Task.WhenAny(ok.Task, Task.Delay(15000)); t.View.CoreWebView2.NavigationCompleted -= nh; await Task.Delay(3000);
                };
                Func<Task<string>> rows = async () => await shop.CoreWebView2.ExecuteScriptAsync("JSON.stringify([...document.querySelectorAll('#partsTable tr')].map(r=>r.querySelector('.p_desc').value+' | '+r.querySelector('.p_num').value+' | x'+r.querySelector('.p_qty').value+' | $'+r.querySelector('.p_price').value))");
                await nav(new Uri(Path.Combine(pickDir, "parts.html")).AbsoluteUri);
                log.AppendLine("parts page: strip=" + t.Strip.Visible + " kind=" + t.StripKind + " script=" + await t.View.CoreWebView2.ExecuteScriptAsync("!!window.__msPick"));
                log.AppendLine("page data: " + await t.View.CoreWebView2.ExecuteScriptAsync("JSON.stringify(window.__msPageData())"));
                SetPick(t, true); await Task.Delay(500);
                await t.View.CoreWebView2.ExecuteScriptAsync("document.querySelector('#a .name').click()"); await Task.Delay(1500);
                log.AppendLine("after pick A: title=" + t.View.CoreWebView2.DocumentTitle + " strip=" + t.StripText.Text);
                await t.View.CoreWebView2.ExecuteScriptAsync("document.querySelector('#a button').click()"); await Task.Delay(800);
                log.AppendLine("clicking Add to Cart in pick mode did nothing on the site: " + !t.View.CoreWebView2.DocumentTitle.Contains("SHOULD NOT"));
                await t.View.CoreWebView2.ExecuteScriptAsync("document.querySelector('#c .price').click()"); await Task.Delay(1500);
                log.AppendLine("after pick C: " + t.StripText.Text);
                await t.View.CoreWebView2.ExecuteScriptAsync("document.querySelectorAll('#b div')[3].click()");
                for (int i = 0; i < 90 && !t.StripText.Text.Contains("Alternator") && !t.StripText.Text.Contains("⚠"); i++) await Task.Delay(1000);
                log.AppendLine("after pick B (AI): " + t.StripText.Text);
                log.AppendLine("invoice parts: " + await rows());
                await t.View.CoreWebView2.ExecuteScriptAsync("document.dispatchEvent(new KeyboardEvent('keydown',{key:'Escape'}))"); await Task.Delay(800);
                log.AppendLine("Esc stops pick mode: " + !t.Picking + " button=" + t.PickBtn.Text);
                await nav(new Uri(Path.Combine(pickDir, "cart.html")).AbsoluteUri);
                log.AppendLine("cart page: strip=" + t.Strip.Visible + " kind=" + t.StripKind + " text=" + t.StripText.Text);
                if (t.StripKind == "cart") {
                    await AddCart(t);
                    for (int i = 0; i < 180 && t.StripKind != "result"; i++) await Task.Delay(1000);
                    log.AppendLine("cart result: " + t.StripText.Text);
                    log.AppendLine("invoice parts: " + await rows());
                    await shop.CoreWebView2.ExecuteScriptAsync("aiUndoCart(" + JsString(t.Id) + ")"); await Task.Delay(800);
                    log.AppendLine("after undo: " + t.StripText.Text + " | " + await rows());
                }
                log.AppendLine("invoices saved (should be unchanged): " + await shop.CoreWebView2.ExecuteScriptAsync("db.invoices.length"));
            }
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
