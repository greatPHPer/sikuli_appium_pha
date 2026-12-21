# PHA — Hyundai SAP Sub-Daily Requirements Bot

A Windows desktop C# automation runner for the Hyundai SAP WebGUI workflow shown in the supplied recording.

## Standalone Windows executable

The distributable is one file:

**SikuliAppiumPha.Bot.exe**

The executable contains the bot, Selenium dependencies, the default report configuration, and the official 32-bit Internet Explorer Driver Server. The driver is extracted into a unique temporary folder at runtime and is not written into the repository or the user's portal settings folder.

The application targets .NET Framework 4.8. The Windows build uses Selenium WebDriver 4.55.0 and the Selenium project's official IEDriverServer 4.14.0.0 (32-bit, recommended). Microsoft Edge must already be installed and configured for the SAP portal's IE mode.

## Download the single EXE

GitHub Actions builds and verifies the executable after each push to main.

1. Open the repository's **Actions** tab.
2. Select the latest successful **Build Windows 10 C# bot** run.
3. Download the artifact named **PHA-SAP-Bot-Windows-single-exe**.
4. Extract the artifact ZIP; it contains only **SikuliAppiumPha.Bot.exe**.

The workflow downloads IEDriverServer from the Selenium project's official release URL, embeds it and Selenium dependencies, copies the EXE into an otherwise empty test folder, and runs its --dry-run mode before publishing the artifact.

## Portal URL and SAP sign-in

The bot reads the first three lines of a separate local text file:

**Chennai_HMIURL_t00e13.txt**

- Line 1: SAP portal URL
- Line 2: SAP username
- Line 3: SAP password

The bot loads these lines directly from disk; it does not open Notepad or scrape text from a Notepad window. It enters the credentials into the SAP login form through Selenium and submits the form once. It then waits for a recognisable authenticated SAP home page. It does not retry automatically if login fails.

The file must be in the folder currently shown by the one open File Explorer window. Before starting the bot:

1. Open exactly one File Explorer window.
2. Navigate that window to the folder containing the portal URL file.
3. Close other File Explorer folder windows.

The first line must contain the full HTTP or HTTPS portal URL. The second and third lines must contain the username and password. Additional lines are ignored. The bot uses Windows Shell automation to resolve the folder and reads the first three lines directly.

**Security precautions:**
- Keep the portal URL file outside the executable and outside the Git repository.
- Never commit or upload the file.
- This file stores the SAP username and password as plaintext. Anyone who can read the file can see the credentials.
- Restrict access to the local file using Windows file permissions and keep it outside synced/shared folders where possible.
- Never commit, upload, email, or attach the file to a support request.
- The bot does not display credentials, write them to logs, or include them in DOM diagnostics. Credentials are held in process memory while the login is performed.
- Follow your organisation's SAP credential-handling policy. A managed secret store or Windows Credential Manager is safer than a plaintext file.

If the file is missing, malformed, or the number of open File Explorer folders is not exactly one, the bot stops before launching Edge.

## Edge IE-mode setup

Before running the bot, confirm that the SAP portal URL opens normally when browsing manually in Edge and that the site is configured for IE mode by your organisation's Edge site list/policy.

The bot does not change Edge's IE-mode policy, enterprise site list, browser security zones, or Protected Mode settings. It does not use remote-debugging flags. Selenium's Internet Explorer Driver launches the Edge IE-mode session using the documented `AttachToEdgeChrome` and `EdgeExecutablePath` options; the bot then navigates that controlled session to the portal URL. Edge is not launched separately before the WebDriver session.

If IEDriver reports inconsistent Protected Mode settings, the bot stops and explains that the security-zone configuration must be reviewed by the IT/SAP administrator. It deliberately does not enable the unstable `ignoreProtectedModeSettings` workaround.

Do not run --probe or --execute while the portal is showing "Temparary Unavailable" / "Temporarily Unavailable". If the unavailable page remains during ordinary manual browsing, stop and ask the SAP administrator to check access. The bot stops if it recognises the unavailable-page text and does not retry.

## Workflow from the recording

The demonstrated report workflow is:

1. Start the IEDriver-controlled Edge IE-mode browser and navigate its WebDriver session to the portal URL from file line 1.
2. The bot reads the username and password from lines 2 and 3, fills the SAP login form (`logonuidfield` and `logonpassfield`), and submits `uidPasswordLogon` once. It waits for the authenticated SAP home page and stops if login is not confirmed.
3. Open **Materials & Production (HTML)** → **Supplier Procurement (H)** → **Display Sub-Daily Requirements (H)**.
4. Run the report for each demonstrated plant using supplier **T00E**, the planning date, the plant-specific version, **Timely**, and **Plant Wise**.
5. Select **Excel Download**, save the generated workbook into SapWorkDir, then use the report's normal **Back** control to return to the selection form.

The five plant/version pairs visible in the recording are:

| Plant | Version | Export filename |
|---|---:|---|
| HVF1 | 07 | Subhvf1-Daily Requirements.xls |
| HVF2 | 07 | Subhvf2-Daily Requirements.xls |
| HEF1 | 00 | Subhef1-Daily Requirements.xls |
| HEF2 | 00 | Subhef2-Daily Requirements.xls |
| HEF3 | 00 | Subhef3-Daily Requirements.xls |

HVF5 and HEF5 were visible in the folder but were not run in the recording; they remain disabled in the embedded configuration.

## Safety exclusions and export behavior

- **Get Variant is not part of the workflow.** It is not in the approved click allow-list. A guard rejects any attempted action whose name resembles Get Variant.
- The accidental Get Variant → Cancel detour is never replayed.
- The normal report **Back** control is used only after exporting a report.
- The first SAP Java security prompt or any CAPTCHA/one-time security challenge is not automatically approved or bypassed. Review and complete such a prompt manually.
- Existing exports are not silently overwritten. By default, a timestamped filename is used if the standard export filename already exists.
- If overwriteExisting is enabled, the bot creates a timestamped backup before accepting an overwrite.
- The Excel warning shown in the recording (the .xls extension does not match the file format) is handled by choosing **No**, matching the demonstrated safe choice.

## Run the standalone EXE

1. Extract **SikuliAppiumPha.Bot.exe** from the downloaded artifact ZIP to a folder of your choice.
2. Open exactly one File Explorer window in the folder containing the portal URL file; close other Explorer folder windows.
3. Open PowerShell in the EXE's folder and run the dry run:

~~~powershell
.\\SikuliAppiumPha.Bot.exe --dry-run
~~~

Dry-run does not open File Explorer, the portal URL file, Edge, or SAP. It displays the embedded report plan.

### First live test: IE-mode attachment, automatic sign-in and DOM probe

After a successful dry run, run:

~~~powershell
.\\SikuliAppiumPha.Bot.exe --probe
~~~

The bot will:

1. Resolve the one open File Explorer folder.
2. Read the portal URL, username, and password from lines 1–3 of the file.
3. Start Selenium Internet Explorer Driver with the Edge IE-mode options. IEDriver launches the controlled Edge session.
4. Navigate the WebDriver session to the SAP portal URL and verify that the controlled browser is at the SAP host.
5. If the SAP login form is displayed, fill the two credential fields from lines 2 and 3 and submit once. If a valid authenticated session is already active, skip login.
6. Wait for the authenticated SAP home page and write visible DOM control metadata to `artifacts\\selenium-dom-diagnostic.txt`.

The diagnostic does not record input values, password values, cookies, or credentials. Probe mode does not click report menus or execute reports.

**Important:** IEChooser confirmed that the SAP login HTML contains `logonForm`, `logonuidfield`, `logonpassfield`, and `uidPasswordLogon`. The bot uses those exact identifiers. The report-selection page has not yet been inspected through Selenium on the target computer, so do not run --execute until a successful probe and the relevant report fields have been verified.

### Execute the reports

Only after reviewing a successful probe and confirming the report form controls are identified correctly, run:

~~~powershell
.\\SikuliAppiumPha.Bot.exe --execute
~~~

The first report run should be supervised. Confirm supplier, plant, planning date, version, Timely and Plant Wise settings on screen before allowing all five jobs to complete.

## Optional configuration override

The EXE includes the sample configuration as an embedded default. You do not need to create an external config file.

To override settings, create `config\\appsettings.json` in the current working directory (or beside the EXE) using `config/appsettings.example.json` from the source repository. Alternatively:

~~~powershell
.\\SikuliAppiumPha.Bot.exe --config "D:\\PHA\\appsettings.json" --dry-run
~~~

Configurable values include:
- credentialFileName: default Chennai_HMIURL_t00e13.txt.
- edgeExecutablePath: set only if Edge is installed in a non-standard location.
- ieDriverDirectory: optional folder containing an official IEDriverServer.exe for source runs; the GitHub artifact embeds its own copy.
- outputDirectory: default %USERPROFILE%\\SapWorkDir.
- planningDate: today or a date in yyyy-MM-dd format.
- plants: enabled plants and SAP versions.
- overwriteExisting: defaults to false.
- leaveBrowserOpen: defaults to true.
- interactionPauseMilliseconds: defaults to 1000 ms after UI actions, to allow SAP controls to settle. This is a fixed reliability pause, not a bot-detection workaround.

The portal URL and SAP credentials are not stored in configuration: lines 1–3 of the local portal settings file are authoritative.

## Build from source

Building requires the .NET SDK. To create the same single-EXE package locally, download the official 32-bit IEDriverServer 4.14.0.0 ZIP from the Selenium downloads page, extract `IEDriverServer.exe` into `drivers\\`, then:

~~~powershell
git clone https://github.com/greatPHPer/sikuli_appium_pha.git
cd sikuli_appium_pha
dotnet restore
dotnet build --configuration Release -p:RequireEmbeddedIeDriver=true
~~~

The build output EXE is:

`src\\SikuliAppiumPha.Bot\\bin\\Release\\net48\\SikuliAppiumPha.Bot.exe`

## Diagnostics and limitations

The first probe writes `artifacts\\selenium-dom-diagnostic.txt`. It lists visible element tags, types, IDs, names, titles, roles and ARIA labels. It never reads textbox values or passwords.

The bot uses Selenium DOM interactions and recursively checks nested frames for report controls. IEDriver owns the Edge IE-mode session; the bot does not pre-launch an unrelated Edge window. It waits for document readiness and expected page/control states before continuing. It uses a fixed configurable pause after UI changes for rendering and reliability. It is not designed to bypass site security or bot-detection controls.

SAP WebGUI/ITS pages can vary by portal configuration. The login DOM has been inspected from IEChooser, but the report selection and result DOM still need to be verified on the target machine. The Java Save In dialog continues to use the existing native Windows dialog automation.

## GitHub build validation

The GitHub Actions workflow:
- Downloads the official 32-bit Selenium IEDriverServer 4.14.0.0 release.
- Restores and builds the Windows .NET Framework 4.8 application with Selenium 4.55.0.
- Embeds managed Selenium dependencies and IEDriverServer into the EXE.
- Copies only the final EXE into an otherwise empty test folder.
- Runs --dry-run to verify embedded defaults.
- Uploads the verified standalone EXE as the PHA-SAP-Bot-Windows-single-exe artifact.
