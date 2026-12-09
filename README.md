# PHA — Hyundai SAP Sub-Daily Requirements Bot

A Windows desktop C# automation runner for the Hyundai SAP WebGUI workflow shown in the supplied recording.

## Standalone Windows executable

The distributable is a **single file**:

`SikuliAppiumPha.Bot.exe`

The executable bundles:
- The bot and its managed Selenium/.NET package dependencies.
- The default report configuration.
- The 32-bit Selenium Internet Explorer Driver 4.14.0 executable. The bot extracts this driver to a unique temporary directory only while it runs, then attempts to remove that directory when it exits.

No app DLLs, `.exe.config`, `appsettings.json`, or `drivers` folder are required beside the EXE for the default workflow. An optional external `appsettings.json` can override the embedded defaults.

**Windows components that remain external:** Microsoft Edge must be installed and configured for IE mode for the SAP portal. The application targets .NET Framework 4.8, which is included with Windows 10 May 2019 Update and later, and with current Windows 11 releases. The .NET SDK is needed only if building from source; it is not needed to run the EXE on a machine with the required Windows framework installed.

The package is built for Windows x86 and uses the 32-bit IEDriverServer. Selenium recommends the 32-bit IE driver for IE-mode automation:
https://www.selenium.dev/documentation/webdriver/browsers/internet_explorer/

## Download the single EXE

GitHub Actions builds and verifies the executable after each push to `main`.

1. Open the repository's **Actions** tab.
2. Select the latest successful **Build Windows 10 C# bot** run.
3. Download the artifact named **PHA-SAP-Bot-Windows-single-exe**.
4. Extract the artifact ZIP; it contains only `SikuliAppiumPha.Bot.exe`.

The workflow tests the EXE from a clean folder containing no supporting files and runs its `--dry-run` mode before publishing the artifact.

## Credential-file sign-in

The bot intentionally continues to read credentials from a separate local text file:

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
- Keep the credential text file outside the executable and outside the Git repository.
- Never commit or upload the file.
- The credential values are not printed to the console or copied into diagnostics.
- The bot does not save the username or password into its embedded configuration.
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

The folder view also showed existing `HVF5` and `HEF5` export files, but those two report runs were not demonstrated. They remain disabled in the embedded sample configuration.

## Safety exclusions and export behavior

- **Get Variant is not part of the workflow.** It is not in the approved click allow-list. A guard rejects any attempted action whose name resembles Get Variant.
- The accidental Get Variant → Cancel detour is never replayed.
- The normal report **Back** control is used only after exporting a report.
- The first SAP Java security prompt or any CAPTCHA/one-time security challenge is not automatically approved or bypassed. Review and complete such a prompt manually.
- Existing exports are not silently overwritten. By default, a timestamped filename is used if the standard export filename already exists.
- If `overwriteExisting` is enabled, the bot creates a timestamped backup before accepting an overwrite.
- The exact Excel warning shown in the recording (the `.xls` extension does not match the file format) is handled by choosing **No**, matching the demonstrated safe choice.

## Run the standalone EXE

1. Extract `SikuliAppiumPha.Bot.exe` from the downloaded artifact ZIP to a folder of your choice.
2. Open exactly one File Explorer window in the folder containing `Chennai_HMIURL_t00e13.txt`; close any other Explorer windows.
3. Open PowerShell in the EXE's folder and run the dry run:

~~~powershell
.\SikuliAppiumPha.Bot.exe --dry-run
~~~

Dry-run does not open File Explorer, Notepad, the browser, or the credential file. It displays the embedded report plan and confirms whether the IE driver is embedded; it never prints credential values.

### First live test: sign-in and page probe

After a successful dry run, run:

~~~powershell
.\SikuliAppiumPha.Bot.exe --probe
~~~

The bot will:

1. Locate the one open File Explorer folder.
2. Open `Chennai_HMIURL_t00e13.txt` in Notepad.
3. Read the portal URL, username and password from lines 1–3.
4. Extract its bundled IE driver to a temporary directory, then open Edge IE mode and submit the login form when the expected fields and a single login button are recognised.
5. Confirm the SAP home page and save a DOM summary to `artifacts\dom-diagnostic.txt`.

Probe mode does not open the report menu or execute reports. If the login controls do not match the expected form, the bot stops rather than entering credentials into an uncertain field.

### Execute the reports

Only after reviewing a successful probe and verifying the actual SAP page controls, run:

~~~powershell
.\SikuliAppiumPha.Bot.exe --execute
~~~

The first report run should be supervised. Confirm the supplier, plant, planning date, version, Timely and Plant Wise settings on screen before allowing all five jobs to complete.

## Optional configuration override

The EXE includes `config/appsettings.example.json` as its embedded default. You do not need to create an external config file.

To override settings, create `config\appsettings.json` in the current working directory (or beside the EXE) using the sample file in the source repository. Alternatively, pass a specific file:

~~~powershell
.\SikuliAppiumPha.Bot.exe --config "D:\PHA\appsettings.json" --dry-run
~~~

Configurable values include:
- `credentialFileName`: default `Chennai_HMIURL_t00e13.txt`.
- `edgeExecutablePath`: set only if Edge is installed in a non-standard location.
- `ieDriverDirectory`: optional external driver override; the embedded driver is used when it is not found.
- `outputDirectory`: default `%USERPROFILE%\SapWorkDir`.
- `planningDate`: `today` or a date in `yyyy-MM-dd` format.
- `plants`: enabled plants and SAP versions.
- `overwriteExisting`: defaults to `false`.

The portal URL is not stored in the configuration: line 1 of the credential file is authoritative.

## Build from source

Building requires the .NET SDK and network access to restore NuGet packages. The published EXE does not require the SDK.

~~~powershell
git clone https://github.com/greatPHPer/sikuli_appium_pha.git
cd sikuli_appium_pha
dotnet restore
dotnet build --configuration Release
~~~

The build output EXE is:

`src\SikuliAppiumPha.Bot\bin\Release\net48\SikuliAppiumPha.Bot.exe`

The standalone distributable is the EXE by itself. Copy only that file to a clean folder and run `--dry-run` to verify it does not depend on the build output folder.

## Diagnostics and limitations

If an SAP control cannot be found, the bot writes a DOM summary to `artifacts\dom-diagnostic.txt`. Input values and password fields are not included.

SAP WebGUI and legacy ITS pages can vary between portal configurations. The first probe validates the actual login and SAP page markup. Page-specific report controls and Java Save In dialogs may still need adjustment for the server's exact SAP build or Java runtime.

This is an initial implementation from the supplied recording; it has not been tested against the user's live SAP session. Do not start with `--execute` before a successful `--probe`.

## GitHub build validation

The GitHub Actions workflow:
- Restores and builds the Windows .NET Framework 4.8 application.
- Copies only the final EXE into an otherwise empty test folder.
- Runs `--dry-run` from that folder to verify the embedded defaults and bundled IE driver are available.
- Uploads the verified standalone EXE as the `PHA-SAP-Bot-Windows-single-exe` artifact.
