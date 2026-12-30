# Builds the AI version: MechanicShop.html + ai-addon.html -> MechanicShopAI.html -> "Mechanic Shop AI.exe".
# The regular app (MechanicShop.html) is not changed. Needs the WebView2 DLLs in .\wv2lib (see README).
param([string]$Out = 'Mechanic Shop AI.exe', [string]$Version = 'Version.cs', [string]$Define = 'AI')
Set-Location $PSScriptRoot
$utf8 = New-Object Text.UTF8Encoding $false
$t = [IO.File]::ReadAllText("$PSScriptRoot\MechanicShop.html")
$addon = [IO.File]::ReadAllText("$PSScriptRoot\ai-addon.html")
foreach ($p in @(
  @('<title>Mechanic Shop - Customers & Invoices</title>', '<title>Mechanic Shop AI</title>'),
  @(' Mechanic Shop</h1>', ' Mechanic Shop <span style="font-size:.6em;opacity:.8">AI</span></h1>'),
  @('</body>', "$addon`n</body>")
)) {
  $n = ([regex]::Matches($t, [regex]::Escape($p[0]))).Count
  if ($n -ne 1) { throw "Expected 1 match for '$($p[0])', found $n" }
  $t = $t.Replace($p[0], $p[1])
}
[IO.File]::WriteAllText("$PSScriptRoot\MechanicShopAI.html", $t, $utf8)
# Tabbed window (shop + NAPA + Autopart International) built on Microsoft WebView2; its DLLs are embedded in the exe.
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /platform:x64 /codepage:65001 /define:$Define /win32icon:app.ico `
  /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll /r:wv2lib\Microsoft.Web.WebView2.Core.dll /r:wv2lib\Microsoft.Web.WebView2.WinForms.dll `
  /resource:MechanicShopAI.html,MechanicShopAI.html `
  /resource:wv2lib\Microsoft.Web.WebView2.Core.dll,Microsoft.Web.WebView2.Core.dll `
  /resource:wv2lib\Microsoft.Web.WebView2.WinForms.dll,Microsoft.Web.WebView2.WinForms.dll `
  /resource:wv2lib\WebView2Loader.dll,WebView2Loader.dll `
  /out:"$Out" AIBrowserApp.cs Updater.cs $Version
