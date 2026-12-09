# PHA — Hyundai SAP Sub-Daily Requirements Bot

A Windows C# automation runner based on the workflow in the supplied `sikulireplace.mp4` recording.

## What the recording shows

The demonstrated workflow is:

1. Open the Hyundai SAP NetWeaver Portal at `https://hvn.hmil.net/irj/portal`.
2. Sign in.
3. Open **Materials & Production (HTML)** → **Supplier Procurement (H)** → **Display Sub-Daily Requirements (H)**.
4. Run the report for each demonstrated plant using supplier `T00E`, the planning date, the plant-specific version, **Timely**, and **Plant Wise**.
5. Select **Excel Download**, save the generated workbook into `SapWorkDir`, then use the report's **Back** control to return to the selection form for the next plant.

The five plant/version pairs visible in the recording are:

| Plant | Version | Export filename |
|---|---:|---|
| HVF1 | 07 | `Subhvf1-Daily Requirements.xls` |
| HVF2 | 07 | `Subhvf2-Daily Requirements.xls` |
| HEF1 | 00 | `Subhef1-Daily Requirements.xls` |
| HEF2 | 00 | `Subhef2-Daily Requirements.xls` |
| HEF3 | 00 | `Subhef3-Daily Requirements.xls` |

The folder view also showed existing `HVF5` and `HEF5` export files, but those two report runs were not demonstrated in the recording. They are listed as disabled optional entries in the sample config; their version values are intentionally left blank.

## Important exclusions and safety

- **Get Variant is not part of the workflow.** The bot never searches for, selects, or clicks it. It includes a guard that rejects that action name.
- The accidental Get Variant → Cancel detour is not replayed.
- The report's normal **Back** control is used only after an export to return to the selection form for the next plant.
- Login credentials are never stored in the project. You sign in manually in the browser.
- The first SAP Java security prompt is not auto-approved. Review it yourself and approve only if it is the expected Hyundai SAP application.
- Existing exports are not silently overwritten. By default, the bot creates a timestamped filename if the standard name already exists. To replace an existing file, set `overwriteExisting` to `true`; the bot first creates a timestamped backup.
- The exact Excel file-format/extension warning shown in the recording is handled by choosing **No**. The bot does not tell Excel to open the mismatched file.

## Requirements

- Windows 10 or Windows 11
- .NET 10 SDK
- Microsoft Edge with the Hyundai portal configured to open in IE mode
- Selenium Internet Explorer Driver (`IEDriverServer.exe`) version 4.0.0.0 or later

Microsoft's instructions for automating Edge IE mode use `InternetExplorerDriver` with `AttachToEdgeChrome = true` and `EdgeExecutablePath`:
https://learn.microsoft.com/en-us/microsoft-edge/webdriver/ie-mode

Download IEDriver from Selenium's downloads page:
https://www.selenium.dev/downloads/

## Setup

From the repository root:

~~~powershell
Copy-Item config/appsettings.example.json config/appsettings.json
New-Item -ItemType Directory -Force drivers | Out-Null
~~~

Place `IEDriverServer.exe` in the `drivers` folder. Edit `config/appsettings.json` and set:

- `edgeExecutablePath` if Edge is installed in a non-standard location.
- `outputDirectory` to the actual `SapWorkDir` on this laptop.
- `planningDate` to `today` or a date in `yyyy-MM-dd` format.
- The plant/version list if it differs from the demonstrated runs.

Then run:

~~~powershell
dotnet restore
dotnet build --configuration Release
dotnet run --project src/SikuliAppiumPha.Bot -- --dry-run
~~~

The default mode is dry-run; it prints the actions and does not launch a browser or click anything.

To inspect the logged-in page's available HTML controls without running a report:

~~~powershell
dotnet run --project src/SikuliAppiumPha.Bot -- --probe
~~~

To execute the configured workflow:

~~~powershell
dotnet run --project src/SikuliAppiumPha.Bot -- --execute
~~~

The browser opens to the portal. Sign in manually, return to the console, and press Enter. The bot then navigates to the report and processes the enabled plant list.

## Export handling

The SAP export opens the Java Save In file chooser shown in the recording. The bot checks that its current folder matches the configured output folder, enters the per-plant filename in the File Name field, and verifies that the resulting file exists. If the dialog or folder cannot be identified on a particular Java runtime, the bot pauses and asks you to select the output folder and save the exact filename manually.

The recording shows an Excel warning that the `.xls` extension does not match the downloaded file format. The bot selects **No** for that exact warning, matching the demonstrated safe choice. It also dismisses the Office activation notice's **Close** button if that notice appears; it does not change any Office activation settings.

## Diagnostics

If a page control cannot be found, the bot writes a DOM summary to `artifacts/dom-diagnostic.txt`. The summary omits input values and password fields. Use `--probe` to generate the same summary after signing in.

Portal HTML/ITS implementations can differ by account and SAP configuration. The bot uses visible labels and searches frames, but the first run should be supervised. Confirm the selected supplier, plant, version, date, Timely and Plant Wise settings on screen before allowing the first report to execute.

## Notes

- The planning date defaults to the laptop's current local date and is formatted as `dd.MM.yyyy` for the SAP screen.
- The default export folder is `%USERPROFILE%\SapWorkDir`.
- No SAP credentials, cookies, session tokens, or screenshots are saved by the bot.
