<img alt="Print to SVG icon" src="./App/Assets/icon.png" width="96" height="96" />

# Print to SVG

English | [简体中文](README.zh.md)

Export printable content from any Windows app as SVG.

Print to SVG uses the Windows Print Support Virtual Printer API to add a virtual printer to your system. Select it in AutoCAD, Office, or any other app that supports printing to preview, crop, and export your pages.

The app follows the Windows display language at startup. It uses Simplified Chinese for Chinese display languages and English for all others.

**This project was developed with help from a LLM.**

![Print to SVG preview and export settings](screenshots/screenshot-en.png)

## Installation

Requires Windows 11 24H2 or later on x64 and the [.NET 10 Desktop Runtime for x64](https://dotnet.microsoft.com/download/dotnet/10.0).

1. Download the `.msix` package and `PrintToSvg.cer` from the same [GitHub release](https://github.com/Linho1219/print-to-svg/releases).
2. The package is self-signed. If you trust the publisher, double-click the CER file and choose **Install Certificate → Local Machine → Place all certificates in the following store → Trusted People**. You only need to do this once for updates signed with the same certificate.
3. Double-click the MSIX package to install the app.

Open the print dialog in your application, select **Print to SVG**, and print. A preview window opens so you can adjust the export settings and save the SVG.

## Build and register the virtual printer

Enable Windows Developer Mode and install the .NET 10 SDK, the Visual Studio C++ x64 toolchain, and Windows SDK 10.0.26100.0. Run these commands in PowerShell 7 from the repository root.

```powershell
./build.ps1
dotnet out/package/PrintToSvg.dll --test
powershell.exe -NoProfile -Command 'Add-AppxPackage -Register (Resolve-Path out/package/AppxManifest.xml)'
Get-Printer -Name 'Print to SVG'
```

Windows runs the development package directly from `out/package`. Keep that directory in place while the app is installed. To uninstall, remove **Print to SVG** under **Settings → Apps → Installed apps**.

## Testing and troubleshooting

- If opening a job, changing pages, or exporting fails, the error dialog shows the log location. When you print to the virtual printer, logs go to the package’s `LocalState\Logs` folder. When you run the executable directly, logs go to `%LOCALAPPDATA%\PrintToSvg\Logs`.
- Run `dotnet out/package/PrintToSvg.dll --check sample.oxps` to convert and serialize every page without saving any SVG files. You can also pass an `.oxps.active` file directly.
- Windows marks a print job as complete when the app receives it. Closing the preview removes the temporary job file. To reproduce a conversion issue offline, copy the corresponding `.oxps.active` file from the folder below **before closing the preview**. Rename the copy to `sample.oxps`. It contains the printed document, so treat it as private.

```powershell
$family = (Get-AppxPackage Linho.PrintToSvg).PackageFamilyName
Get-ChildItem "$env:LOCALAPPDATA\Packages\$family\LocalState"
# Preview a saved job without printing again.
./out/package/PrintToSvg.exe sample.oxps
# Write numbered SVG files next to the sample, starting with sample.oxps.1.svg.
dotnet out/package/PrintToSvg.dll --test sample.oxps
```
