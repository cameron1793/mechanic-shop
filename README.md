# Mechanic Shop

A simple, free, offline app for small mechanic businesses: store customers and their vehicles, write invoices, and print them.

## Features
- Customers: name, phone, email, address, vehicle (year/make/model), license plate, VIN, notes
- Invoices: parts list (description, part #, quantity, price), labor hours and labor total, parts tax, shop supplies
- Print invoices (or "Save as PDF" from the print window)
- Paid / pending tracking, with total owed
- Job history for each customer, printable
- Export / import backups

Everything is stored locally on your computer in your browser. Nothing is sent online.

## How to use
**Easiest:** download `MechanicShop.html` and double-click it. It opens in your browser (Edge or Chrome work best).
On first launch, enter your business name and phone in **Settings & Backup**.

Use the same browser every time, don't clear its "cookies and site data", and use **Export Backup** regularly.

## Optional: build the Windows .exe
The .exe is a small launcher that opens the app in its own window using Microsoft Edge. To build it on Windows, run in PowerShell from this folder:

```powershell
.\build.ps1
```

This creates `Mechanic Shop.exe` using the C# compiler that ships with Windows (.NET Framework 4).
