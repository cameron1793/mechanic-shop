# Builds "Mechanic Shop.exe" from MechanicShop.html and Launcher.cs
Set-Location $PSScriptRoot
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /win32icon:app.ico `
  /resource:MechanicShop.html,MechanicShop.html /r:System.Windows.Forms.dll /out:"Mechanic Shop.exe" Launcher.cs
