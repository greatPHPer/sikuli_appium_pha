# PHA — Hyundai SAP Sub-Daily Requirements Bot

A Windows desktop C# automation runner for the Hyundai SAP WebGUI workflow shown in the supplied recording.

## Standalone Windows executable

The distributable is one file:

**SikuliAppiumPha.Bot.exe**

The executable contains the bot and its default report configuration. It uses Windows components already installed with Windows 10:
- Microsoft Edge for the portal and the existing Edge IE-mode site configuration.
- Windows UI Automation for browser/page controls.
- Windows Forms keyboard support and Win32 APIs for native Windows dialogs.

There is **no Selenium dependency and no IEDriverServer**. The bot starts Edge directly with the portal URL from credential-file line 1. Edge decides whether the URL should use IE mode according to the site list and IE-mode settings already configured on that computer. The bot does not alter Edge's IE-mode policy or Windows security-zone settings.

The application targets .NET Framework 4.8. Windows 10 May 2019 Update and later includes .NET Framework 4.8. The .NET SDK is needed only when building from source; it is not needed to run the published EXE on a supported Windows installation.

## Download the single EXE

GitHub Actions builds and verifies the executable after each push to main.

1. Open the repository's **Actions** tab.
2. Select the latest successful **Build Windows 10 C# bot** run.
3. Download the artifact named **PHA-SAP-Bot-Windows-single-exe**.
4. Extract the artifact ZIP; it contains only **SikuliAppiumPha.Bot.exe**.

The workflow copies the EXE into an otherwise empty test folder and runs its --dry-run mode before publishing the artifact.

## Credential-file sign-in

The bot reads only the portal URL from the first line of a separate local text file:

**Chennai_HMIURL_t00e13.txt**

SAP sign-in is manual. The bot does not read, store, type, or submit the username/password. For safety, remove the old username and password lines from the file if they are no longer needed; only the portal URL is used.

The file must be in the folder currently shown by the one open File Explorer window. Before starting the bot:

1. Open exactly one File Explorer window.
2. Navigate that window to the folder containing the credential file.
3. Close other File Explorer folder windows.

The first line must contain the full HTTP or HTTPS portal URL. Any additional lines are ignored.

The bot uses Windows Shell automation to resolve the current folder path and reads only line 1. It does not launch Notepad. The username/password are entered manually by the operator in Edge and are never read by the bot.

**Security precautions:**
- Keep the credential text file outside the executable and outside the Git repository.
- Never commit or upload the file.
- Restrict access to the local text file using Windows file permissions.
- The bot does not read or store the username or password.
- Keep SAP credentials in an approved password manager or other organisation-approved credential store, not in this portal URL file.
- When the portal URL changes, edit line 1. No source-code change or rebuild is required.

If the file is missing, malformed, or the number of open File Explorer folders is not exactly one, the bot stops before launching Edge.

## Edge IE-mode setup

Do not run --probe or --execute while the portal is showing "Temparary Unavailable" / "Temporarily Unavailable". First confirm that the same portal URL opens normally when you browse manually. If the unavailable page remains, stop and ask the SAP administrator to check access; the bot now also stops when it recognises that page.

Before the first probe, open Edge manually and confirm that:
- The SAP portal is listed under **edge://settings/defaultBrowser** under **Internet Explorer mode pages**, or is included in the applicable enterprise site list.
- IE mode is enabled according to your organisation's Edge policy.
- Opening the portal URL in Edge manually displays the IE-mode indicator when expected.

The bot does not use IEDriverServer, so the Selenium Protected Mode validation error is removed from the browser startup path. Direct Edge startup does not force IE mode: the user's Edge IE-mode site configuration remains authoritative.

## Workflow from the recording

The demonstrated report workflow is:

1. Open the portal URL from file line 1.
2. The operator signs in manually in the Edge window. The bot waits for the authenticated SAP home page and never submits login credentials.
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

The folder view also showed existing HVF5 and HEF5 export files, but those two report runs were not demonstrated. They remain disabled in the embedded sample configuration.

## Safety exclusions and export behavior

- **Get Variant is not part of the workflow.** It is not in the approved click allow-list. A guard rejects any attempted action whose name resembles Get Variant.
- The accidental Get Variant → Cancel detour is never replayed.
- The normal report **Back** control is used only after exporting a report.
- The first SAP Java security prompt or any CAPTCHA/one-time security challenge is not automatically approved or bypassed. Review and complete such a prompt manually.
- Existing exports are not silently overwritten. By default, a timestamped filename is used if the standard export filename already exists.
- If overwriteExisting is enabled, the bot creates a timestamped backup before accepting an overwrite.
- The exact Excel warning shown in the recording (the .xls extension does not match the file format) is handled by choosing **No**, matching the demonstrated safe choice.

## Run the standalone EXE

1. Extract **SikuliAppiumPha.Bot.exe** from the downloaded artifact ZIP to a folder of your choice.
2. Open exactly one File Explorer window in the folder containing the credential file; close other Explorer folder windows.
3. Open PowerShell in the EXE's folder and run the dry run:

~~~powershell
.\SikuliAppiumPha.Bot.exe --dry-run
~~~

Dry-run does not open File Explorer, Notepad, the credential file, Edge, or SAP. It displays the embedded report plan.

### First live test: Edge launch, sign-in and accessibility probe

After a successful dry run, run:

~~~powershell
.\SikuliAppiumPha.Bot.exe --probe
~~~

The bot will:

1. Resolve the one open File Explorer folder.
2. Read only the portal URL from line 1 of the file.
3. Start Microsoft Edge directly with the portal URL, without Selenium or IEDriverServer.
4. Wait for the SAP page to expose its accessibility tree.
5. Ask you to sign in manually in Edge. After the SAP home page is visible, return to the terminal and press Enter.
6. Write accessible control names and control types to artifacts\uia-diagnostic.txt.

The diagnostic omits editable control values. Probe mode does not click report menus or execute reports.

**Important first-probe limitation:** the SAP portal may expose only some of its IE-mode controls through Windows UI Automation. If a label or field is not exposed accessibly, the probe will stop and the diagnostic will show what Windows can see. In that case the next step is to adapt the affected control using the actual accessibility output or a supervised visual/keyboard method. Do not run --execute until the probe and page controls have been verified on the target computer.

### Execute the reports

Only after reviewing a successful probe and verifying that SAP controls are recognised, run:

~~~powershell
.\SikuliAppiumPha.Bot.exe --execute
~~~

The first report run should be supervised. Confirm the supplier, plant, planning date, version, Timely and Plant Wise settings on screen before allowing all five jobs to complete.

## Optional configuration override

The EXE includes config/appsettings.example.json as its embedded default. You do not need to create an external config file.

To override settings, create config\appsettings.json in the current working directory (or beside the EXE) using the sample file in the source repository. Alternatively, pass a specific file:

~~~powershell
.\SikuliAppiumPha.Bot.exe --config "D:\PHA\appsettings.json" --dry-run
~~~

Configurable values include:
- credentialFileName: default Chennai_HMIURL_t00e13.txt.
- edgeExecutablePath: set only if Edge is installed in a non-standard location.
- outputDirectory: default %USERPROFILE%\SapWorkDir.
- planningDate: today or a date in yyyy-MM-dd format.
- plants: enabled plants and SAP versions.
- overwriteExisting: defaults to false.
- leaveBrowserOpen: defaults to true.
- interactionPauseMilliseconds: defaults to 1000 ms after UI actions, to allow SAP controls to settle. This is a fixed reliability pause, not a bot-detection workaround.

The portal URL is not stored in configuration: line 1 of the portal settings file is authoritative. SAP credentials are not read by the bot.

## Build from source

Building requires the .NET SDK. There is no Selenium or browser-driver NuGet package in this application.

~~~powershell
git clone https://github.com/greatPHPer/sikuli_appium_pha.git
cd sikuli_appium_pha
dotnet restore
dotnet build --configuration Release
~~~

The build output EXE is:

src\SikuliAppiumPha.Bot\bin\Release\net48\SikuliAppiumPha.Bot.exe

The standalone distributable is the EXE by itself. Copy only that file to a clean folder and run --dry-run.

## Diagnostics and limitations

The first probe writes artifacts\uia-diagnostic.txt. It lists accessible control names, automation IDs, class names and control types, but does not read textbox values.

Windows UI Automation is the primary interaction layer. It tries the UI Automation Invoke, Selection and Toggle patterns, then uses an element's reported clickable point only as a fallback. It does not use taskbar icon images or fixed screen coordinates for browser controls.

The bot uses a fixed interaction pause (default 1000 ms) after UI changes and waits for expected page/control states before continuing. These pauses are intended to improve rendering and UI reliability, not to disguise automation or avoid a site's security controls. If the portal reports "Temparary Unavailable" or "Temporarily Unavailable", the bot stops without retries or login attempts.

SAP WebGUI and legacy ITS pages can vary between portal configurations. If an IE-mode page does not expose a control through Windows UI Automation, the implementation must be refined using the diagnostic from that machine. The Java Save In dialog continues to use the existing native Windows dialog automation.

This is an initial native-UIA implementation. It has not yet been validated against the live SAP portal on the target computer. Do not start with --execute before a successful probe.

## GitHub build validation

The GitHub Actions workflow:
- Restores and builds the Windows .NET Framework 4.8 application.
- Copies only the final EXE into an otherwise empty test folder.
- Runs --dry-run from that folder to verify embedded defaults.
- Uploads the verified standalone EXE as the PHA-SAP-Bot-Windows-single-exe artifact.
