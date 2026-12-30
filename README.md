# Mechanic Shop

A simple, free app for small mechanic businesses: store customers and their vehicles, write invoices, print invoices and employee worksheets.

It comes in two versions. Both are free, and both keep everything on your own computer.

| | **Mechanic Shop** | **Mechanic Shop AI** |
|---|---|---|
| Customers, invoices, printing, worksheets, job history, backups | ✅ | ✅ |
| Built-in parts store tabs (NAPA PROLink, Autopart International, add your own) with **Pull to Invoice** | | ✅ |
| Free local AI: labor time and fluid estimates, repair info, reads pulled parts and labor pages, cleans up shorthand notes, suggests recommendations | | ✅ |
| Download size | ~30 KB | ~1 MB, plus a one-time ~2–7 GB AI download on first launch |
| Works offline | ✅ | ✅ (store tabs need internet) |

## Download
Get the latest version from the [Releases page](../../releases/latest):
- **Mechanic-Shop.exe**: the regular app
- **Mechanic-Shop-AI.exe**: the AI version
- **MechanicShop.html**: the regular app as a single web page (opens in your browser)

Windows may say "Windows protected your PC" the first time. Click **More info → Run anyway**.

## Features (both versions)
- Customers: name, phone, email, address, vehicle (year/make/model), license plate, VIN, notes
- Invoices: parts (description, part #, quantity, price) and labor lines (hours × your labor rate)
- Labor rate and tax set once in Settings (tax on parts only, or on the whole bill)
- Professional printed invoices (or "Save as PDF" from the print window)
- Employee worksheets with no prices and an "Issues Found" section
- Paid / pending tracking, with total owed
- Job history for each customer, printable
- Export / import backups

On first launch, enter your business name, phone, labor rate and tax rate in **Settings & Backup**.

## Dark mode

Turn it on at the top of **Settings & Backup**. Invoices and worksheets still show and print on white.

## Updates
From version 2.4 on, both programs check this page for a newer version when they open and ask before installing it. Versions before 2.4 can't do this, so download 2.4 once by hand.
- Only the program file is replaced. Saved customers and invoices are not touched, and nothing about them is sent anywhere.
- The download is checked against the one published here before it is used, and the previous version is kept.
- The AI version also saves a backup right before updating and checks afterwards that everything is still there. To undo an update, click the version number at the bottom right and choose **Go back to the previous version**.
- With no internet, the check is skipped. The web page version (`MechanicShop.html`) does not update itself.

## Mechanic Shop AI
- **Free local AI.** On first launch the app offers to set up [Ollama](https://ollama.com) (free, open source) and download the AI model. Nothing you ask leaves your computer, and there is no account, key or fee. In **Settings → Local AI** you can pick **Best answers** (llama3.1:8b, 4.6 GB) or **Fast** (qwen2.5:3b, 1.8 GB).
- **Parts store tabs.** Log in to your parts store accounts inside the app. Open a cart, quote or labor page and click **Pull to Invoice** to bring the parts and labor times onto an invoice. Add, rename or remove store tabs in **Settings → Parts Store Tabs**.
- **Clean up wording** turns shorthand like "repl rr pads/rotors, cust declined hose" into professional invoice text.
- **Suggest recommendations** adds a "Recommendations" section to the invoice for the customer's next visit.
- **Pick Parts** (new, still being tried on real store sites): click parts on a store page to put them on the invoice, or add a whole cart from the bar that appears on cart pages.
- **Automatic labor descriptions** are written from the parts you add, like "Removed and replaced front brake pads and rotors." **Reword** suggests different wording for a line and shows it to you before anything changes.
- **Work summary.** If Work Performed is blank, the printed invoice gets a summary written from its parts. Saved invoices are not changed.
- **PAID / UNPAID watermark** behind the invoice, on screen and in print.
- **Automatic backups** on your computer, with an offer to restore if the app ever opens empty.

AI labor times, fluid capacities and specs are estimates. Always double-check them before quoting a customer or doing safety-related work.

Your data is stored on your computer only. The regular app keeps it in your browser; the AI app keeps it in its own folder. Use **Export Backup** regularly.

## Building from source (Windows)
Both versions build with the C# compiler that ships with Windows (.NET Framework 4).

**Regular app:**
```powershell
.\build.ps1
```

**AI version:** first put the [Microsoft.Web.WebView2](https://www.nuget.org/packages/Microsoft.Web.WebView2) package's `Microsoft.Web.WebView2.Core.dll`, `Microsoft.Web.WebView2.WinForms.dll` (from `lib\net462`) and `WebView2Loader.dll` (from `runtimes\win-x64\native`) in a `wv2lib` folder, then run:
```powershell
.\build-ai.ps1
```
This combines `MechanicShop.html` with `ai-addon.html` and builds `Mechanic Shop AI.exe` from `AIBrowserApp.cs`.

Both programs share `Updater.cs` and take their version number from `Version.cs`, which must match the release tag.
