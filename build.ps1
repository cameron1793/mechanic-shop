# Builds "Mechanic Shop.exe" from MechanicShop.html, Launcher.cs, Updater.cs and Version.cs
param([string]$Out = 'Mechanic Shop.exe', [string]$Version = 'Version.cs', [string]$Define = 'REGULAR')
Set-Location $PSScriptRoot
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /codepage:65001 /win32icon:app.ico /define:$Define `
  /resource:MechanicShop.html,MechanicShop.html /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll /out:"$Out" Launcher.cs Updater.cs $Version