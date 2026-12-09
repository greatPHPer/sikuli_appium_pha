# PHA — Hyundai SAP Sub-Daily Requirements Bot

A Windows desktop C# automation runner for the Hyundai SAP WebGUI workflow shown in the supplied recording.

## Target operating system and runtime

- Windows 10 (x64)
- .NET Framework 4.8
- Microsoft Edge configured for IE mode for the Hyundai SAP portal
- Selenium Internet Explorer Driver (`IEDriverServer.exe`) version 4.0.0.0 or later
- .NET 10 SDK is used by the build commands and GitHub Actions; the built application runs on .NET Framework 4.8, not the .NET 10 runtime.

.NET Framework 4.8 is included in Windows 10 May 2019 Update and later. On older Windows 10 releases, install the .NET Framework 4.8 runtime first. See Microsoft's [Windows .NET Framework installation matrix](https://learn.microsoft.com/en-us/dotnet/framework/install/on-windows-10).

Selenium.WebDriver 4.54.0 supports .NET Framework 4.6.2 and later:
https://www.nuget.org/packages/Selenium.WebDriver/4.54.0

Microsoft's instructions for automating Edge IE mode:
https://learn.microsoft.com/en-us/microsoft-edge/webdriver/ie-mode

Selenium downloads (including IEDriverServer):
https://www.selenium.dev/downloads/

## Credential-file sign-in

The bot reads credentials from this local text file:

`Chennai_HMIURL_t00e13.txt`

The file must be in the folder currently shown by the one open File Explorer window. Before starting the bot:

1. Open exactly one File Explorer window.
2. Navigate that window to the folder containing `Chennai_HMIURL_t00e13.txt`.
3. Close any other File Explorer windows, as required by the single-window rule.

The file must contain these three lines, in this exact order:

1. Portal URL
2. SAP username
3. SAP password

The bot uses Windows Shell automation to read the current folder path from the one open File Explorer window. It does not rely on Alt+Tab or taskbar coordinates. It opens the credential file in Notepad so the operator can see which file is being used, then reads the three lines from disk.

**Security precautions:**

- Do not put the credential text file inside the Git repository.
- Never commit the file. Its default filename is included in `.gitignore`.
- The credential values are not printed to the console or copied into diagnostics.
- The bot does not save the username or password to `appsettings.json`.
- The password is held in memory only while the bot runs and its character buffer is cleared when the credential object is disposed. Selenium's `SendKeys` API requires a managed string during entry, so no application can guarantee zero copies of that string inside the runtime.
- If the password changes, edit line 3 of the local text file. No source-code change or rebuild is required. The URL and username can also be changed in lines 1 and 2.

If the credential file is missing, malformed, or the number of open File Explorer folders is not exactly one, the bot stops before starting the browser.

## Workflow from the recording

The demonstrated report workflow is:

1. Open the portal URL from credential-file line 1.
2. Sign in using credential-file lines 2 and 3.
3. Open **Materials & Production (HTML)** → **Supplier Procurement (H)** → **Display Sub-Daily Requirements (H)**.
4. Run the report for each demonstrated plant using supplier `T00E`, the planning date, the plant-specific version, **Timely**, and **Plant Wise**.
5. Select **Excel Download**, save the generated workbook into `SapWorkDir`, then use the report's normal **Back** control to return to the selection form.

The five plant/version pairs visible in the recording are:

| Plant | Version | Export filename |
|---|---:|---|
| HVF1 | 07 | `Subhvf1-Daily Requirements.xls` |
| HVF2 | 07 | `Subhvf2-Daily Requirements.xls` |
| HEF1 | 00 | `Subhef1-Daily Requirements.xls` |
| HEF2 | 00 | `Subhef2-Daily Requirements.xls` |
| HEF3 | 00 | `Subhef3-Daily Requirements.xls` |

The folder view also showed existing `HVF5` and `HEF5` export files, but those two report runs were not demonstrated. They remain disabled in the sample configuration.

## Safety exclusions and export behavior

- **Get Variant is not part of the workflow.** It is not in the approved click allow-list. A guard rejects any attempted action whose name resembles Get Variant.
- The accidental Get Variant → Cancel detour is never replayed.
- The normal report **Back** control is used only after exporting a report.
- The first SAP Java security prompt or any CAPTCHA/one-time security challenge is not automatically approved or bypassed. Review and complete such a prompt manually.
- Existing exports are not silently overwritten. By default, a timestamped filename is used if the standard export filename already exists.
- If `overwriteExisting` is enabled, the bot creates a timestamped backup before accepting an overwrite.
- The exact Excel warning shown in the recording (the `.xls` extension does not match the file format) is handled by choosing **No**, matching the demonstrated safe choice.

## Setup on Windows 10

Clone the repository and enter its folder:

~~~powershell
git clone https://github.com/greatPHPer/sikuli_appium_pha.git
cd sikuli_appium_pha
~~~

Create the local configuration and driver folder:

~~~powershell
Copy-Item config/appsettings.example.json config/appsettings.json
New-Item -ItemType Directory -Force drivers | Out-Null
~~~

Place `IEDriverServer.exe` in the `drivers` folder.

Restore and build the solution:

~~~powershell
dotnet restore
dotnet build --configuration Release
~~~

The executable is created at:

`src\SikuliAppiumPha.Bot\bin\Release\net48\SikuliAppiumPha.Bot.exe`

## First test: dry run

From the repository root:

~~~powershell
.\src\SikuliAppiumPha.Bot\bin\Release\net48\SikuliAppiumPha.Bot.exe --dry-run
~~~

Dry-run does not open File Explorer, Notepad, the browser, or the credential file. It displays only the credential filename and configured report plan; it never prints credential values.

## Second test: automatic sign-in and page probe

Make sure exactly one File Explorer window is open in the directory containing `Chennai_HMIURL_t00e13.txt`. Then run:

~~~powershell
.\src\SikuliAppiumPha.Bot\bin\Release\net48\SikuliAppiumPha.Bot.exe --probe
~~~

The bot will:

1. Locate the one open File Explorer folder.
2. Open `Chennai_HMIURL_t00e13.txt` in Notepad.
3. Read the portal URL, username and password from lines 1–3.
4. Open Edge IE mode and submit the login form when the expected fields and a single login button are recognised.
5. Confirm the SAP home page and save a DOM summary to `artifacts\dom-diagnostic.txt`.

Probe mode does not open the report menu or execute reports. If the login controls do not match the expected form, the bot stops rather than entering credentials into an uncertain field.

## Execute the reports

Only after reviewing a successful probe and verifying the actual SAP page controls, run:

~~~powershell
.\src\SikuliAppiumPha.Bot\bin\Release\net48\SikuliAppiumPha.Bot.exe --execute
~~~

The first report run should be supervised. Confirm the supplier, plant, planning date, version, Timely and Plant Wise settings on screen before allowing all five jobs to complete.

## Configuration

Edit `config/appsettings.json` (local only) to change:

- `credentialFileName`: default `Chennai_HMIURL_t00e13.txt`.
- `edgeExecutablePath`: set only if Edge is installed in a non-standard location.
- `ieDriverDirectory`: default `drivers`.
- `outputDirectory`: default `%USERPROFILE%\SapWorkDir`.
- `planningDate`: `today` or a date in `yyyy-MM-dd` format.
- `plants`: enabled plants and SAP versions.
- `overwriteExisting`: defaults to `false`.

The portal URL is not configured here: line 1 of the credential file is authoritative.

## Diagnostics and limitations

If an SAP control cannot be found, the bot writes a DOM summary to `artifacts\dom-diagnostic.txt`. Input values and password fields are not included.

SAP WebGUI and legacy ITS pages can vary between portal configurations. The first probe validates the actual login and SAP page markup. Page-specific report controls and Java Save In dialogs may still need adjustment for the server's exact SAP build or Java runtime.

This is an initial implementation from the supplied recording; it has not been tested against the user's live SAP session. Do not start with `--execute` before a successful `--probe`.

## GitHub build validation

A GitHub Actions workflow builds the .NET Framework 4.8 project on a Windows runner after pushes to `main` and pull requests.
