using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Automation;
using System.Windows.Forms;

namespace SikuliAppiumPha.Bot;

internal sealed class PortalBot
{
    private const string MenuMaterials = "Materials & Production (HTML)";
    private const string MenuSupplierProcurement = "Supplier Procurement (H)";
    private const string MenuReport = "Display Sub-Daily Requirements (H)";
    private const string ButtonExecute = "Execute";
    private const string ButtonExport = "Excel Download";
    private const string ButtonBack = "Back";

    private static readonly string[] AllowedActions =
    [
        MenuMaterials, MenuSupplierProcurement, MenuReport,
        ButtonExecute, ButtonExport, ButtonBack, "Timely", "Plant Wise"
    ];

    private readonly BotConfig _config;
    private readonly AutomationElement _browserRoot;
    private readonly IntPtr _browserWindow;
    private readonly string _repoRoot;
    private readonly string _outputDirectory;

    public PortalBot(BotConfig config, IntPtr browserWindow, string repoRoot)
    {
        _config = config;
        _browserWindow = browserWindow;
        _browserRoot = AutomationElement.FromHandle(browserWindow)
            ?? throw new InvalidOperationException("Windows UI Automation could not attach to the Edge window.");
        _repoRoot = repoRoot;
        var expanded = Environment.ExpandEnvironmentVariables(config.OutputDirectory);
        _outputDirectory = Path.IsPathRooted(expanded)
            ? expanded
            : Path.GetFullPath(Path.Combine(repoRoot, expanded));
    }

    public void Probe(PortalCredentials credentials)
    {
        WaitForPageReady();
        SignInIfNeeded(credentials);
        Console.WriteLine("Capturing the Edge / SAP Windows accessibility tree. No report actions will be clicked.");
        var path = WriteUiaDiagnostic();
        Console.WriteLine($"UI Automation diagnostic saved to: {path}");
        Console.WriteLine("The diagnostic contains accessible names and control types only; input values and passwords are omitted.");
        ReportIeModeHint();
        Console.WriteLine("Probe complete. Review the diagnostic before enabling report execution.");
    }

    public void Run(PortalCredentials credentials)
    {
        WaitForPageReady();
        SignInIfNeeded(credentials);

        ClickExact(MenuMaterials, _config.WaitSeconds);
        ClickExact(MenuSupplierProcurement, _config.WaitSeconds);
        ClickExact(MenuReport, _config.WaitSeconds);

        Console.WriteLine();
        Console.WriteLine("The Sub-Daily Requirements form should now be visible.");
        Console.WriteLine("Review any SAP security prompt manually before continuing.");
        WaitFor(() => HasEditableField("Plant") && HasEditableField("Supplier"),
            TimeSpan.FromSeconds(_config.WaitSeconds),
            "The report selection form was not detected through Windows UI Automation.");

        Directory.CreateDirectory(_outputDirectory);
        var dateText = _config.GetPlanningDate().ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
        var jobs = _config.Plants.Where(p => p.Enabled).ToList();
        Console.WriteLine($"Starting {jobs.Count} plant report(s). Output: {_outputDirectory}");

        foreach (var job in jobs)
        {
            Console.WriteLine();
            Console.WriteLine($"--- {job.Code} / version {job.Version} ---");

            SetField("Supplier", _config.Supplier);
            SetField("Plant", job.Code);
            SetField("Planning date", dateText);
            SetField("Version", job.Version);

            ClickExact(_config.SelectionMode, _config.WaitSeconds);
            ClickExact(_config.PlantScope, _config.WaitSeconds);
            ClickExact(ButtonExecute, _config.WaitSeconds);

            WaitFor(() =>
            {
                var text = ReadAccessibleText();
                return text.Contains(ButtonExport, StringComparison.OrdinalIgnoreCase) &&
                       text.Contains(job.Code, StringComparison.OrdinalIgnoreCase) &&
                       text.Contains(job.Version, StringComparison.OrdinalIgnoreCase);
            }, TimeSpan.FromSeconds(_config.WaitSeconds),
                $"The report result for {job.Code} / {job.Version} was not verified. No export was attempted.");

            var targetPath = PrepareOutputPath(job);
            Console.WriteLine($"Export target: {targetPath}");
            ClickExact(ButtonExport, _config.WaitSeconds);

            WindowsDialogAutomation.SaveExport(targetPath, _config.WaitSeconds, _config.OverwriteExisting);
            WindowsDialogAutomation.DismissKnownExcelPrompts();

            if (!File.Exists(targetPath) || new FileInfo(targetPath).Length == 0)
                throw new IOException($"Export file could not be verified: {targetPath}");

            Console.WriteLine($"Saved: {targetPath}");

            // The normal report-page Back action is used. Get Variant is not allow-listed.
            ClickExact(ButtonBack, _config.WaitSeconds);
            WaitFor(() => HasEditableField("Plant") && HasEditableField("Version"),
                TimeSpan.FromSeconds(_config.WaitSeconds),
                $"Could not return to the selection form after exporting {job.Code}.");
        }

        Console.WriteLine();
        Console.WriteLine("All enabled plant reports completed.");
    }

    private void WaitForPageReady()
    {
        Console.WriteLine("Waiting for Edge and the SAP page to expose accessible controls.");
        WaitFor(() => GetElements().Count > 5,
            TimeSpan.FromSeconds(Math.Max(45, _config.WaitSeconds * 2)),
            "Edge opened, but its page accessibility tree did not become available.");
        Console.WriteLine("Edge accessibility tree is available.");
        ReportIeModeHint();
    }

    private void SignInIfNeeded(PortalCredentials credentials)
    {
        if (IsAuthenticated())
        {
            Console.WriteLine("An authenticated SAP session appears to be active.");
            return;
        }

        Console.WriteLine("Checking for a recognisable SAP login form.");
        WaitFor(
            () => IsAuthenticated() || GetElements().Any(e => IsVisibleAndEnabled(e) && IsPasswordField(e)),
            TimeSpan.FromSeconds(Math.Max(45, _config.WaitSeconds * 2)),
            "The page did not expose either a recognisable SAP login form or an authenticated SAP home page.");

        if (IsAuthenticated())
        {
            Console.WriteLine("An authenticated SAP session appears to be active.");
            return;
        }

        var passwordFields = GetElements()
            .Where(IsVisibleAndEnabled)
            .Where(IsPasswordField)
            .ToList();

        if (passwordFields.Count == 0)
        {
            var diagnostic = WriteUiaDiagnostic();
            throw new InvalidOperationException(
                "The page is not recognised as an authenticated SAP home page or a login form with a password field. " +
                $"No credentials were entered. Accessibility diagnostic: {diagnostic}");
        }

        if (passwordFields.Count != 1)
            throw new InvalidOperationException(
                $"Found {passwordFields.Count} visible password fields. Login was stopped rather than guessing.");

        var edits = GetElements()
            .Where(e => IsControlType(e, ControlType.Edit) && IsVisibleAndEnabled(e) && !IsPasswordField(e))
            .ToList();

        var usernameCandidates = edits.Where(e =>
        {
            var name = GetName(e);
            return name.Equals("ID", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("user", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("logon", StringComparison.OrdinalIgnoreCase) ||
                   name.Contains("account", StringComparison.OrdinalIgnoreCase);
        }).ToList();

        AutomationElement? usernameField = usernameCandidates.Count == 1
            ? usernameCandidates[0]
            : usernameCandidates.Count == 0 && edits.Count == 1
                ? edits[0]
                : null;

        if (usernameField is null)
        {
            var diagnostic = WriteUiaDiagnostic();
            throw new InvalidOperationException(
                "Could not identify exactly one username field on the SAP login page. " +
                $"No credentials were entered. Review: {diagnostic}");
        }

        var allLoginButtons = GetElements()
            .Where(IsVisibleAndEnabled)
            .Where(IsClickableControl)
            .Where(e => IsLoginButtonLabel(GetName(e)))
            .ToList();

        var loginButtons = allLoginButtons.Where(IsPrimaryActionControl).ToList();
        if (loginButtons.Count == 0)
            loginButtons = allLoginButtons;

        if (loginButtons.Count != 1)
            throw new InvalidOperationException(
                $"Expected exactly one visible Log On / Login action control, but found {loginButtons.Count}. No credentials were entered.");

        Console.WriteLine("Recognised one username field, one password field and one login action.");
        SetValue(usernameField, credentials.Username, "SAP username");
        SetValue(passwordFields[0], credentials.GetPasswordForLogin(), "SAP password");
        InvokeOrClick(loginButtons[0], "SAP login");

        Console.WriteLine("Login submitted. Waiting for the authenticated SAP home page.");
        try
        {
            WaitFor(IsAuthenticated,
                TimeSpan.FromSeconds(Math.Max(90, _config.WaitSeconds * 3)),
                "SAP authentication did not reach a recognisable home page.");
        }
        catch (TimeoutException)
        {
            Console.WriteLine("Complete any CAPTCHA, security notice, or one-time challenge manually if shown.");
            Console.WriteLine("Press Enter after completing the challenge to check the SAP page again.");
            Console.ReadLine();
            WaitFor(IsAuthenticated, TimeSpan.FromSeconds(_config.WaitSeconds),
                "SAP authentication could not be confirmed. No report actions were taken.");
        }

        Console.WriteLine("SAP login confirmed.");
    }

    private bool IsAuthenticated()
    {
        var text = ReadAccessibleText();
        return text.Contains("Log Off", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("Log Out", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("Welcome:", StringComparison.OrdinalIgnoreCase) ||
               text.Contains(MenuMaterials, StringComparison.OrdinalIgnoreCase);
    }

    private void SetField(string label, string value)
    {
        var element = FindEditableField(label);
        if (element is null)
        {
            var diagnostic = WriteUiaDiagnostic();
            throw new InvalidOperationException(
                $"Could not identify the editable '{label}' field. Review the accessibility diagnostic: {diagnostic}");
        }

        SetValue(element, value, label);
        Console.WriteLine($"Set {label}.");
    }

    private void SetValue(AutomationElement element, string value, string description)
    {
        try
        {
            if (!element.TryGetCurrentPattern(ValuePattern.Pattern, out var pattern) ||
                pattern is not ValuePattern valuePattern ||
                valuePattern.Current.IsReadOnly)
                throw new InvalidOperationException($"The {description} control does not expose an editable Value pattern.");

            element.SetFocus();
            valuePattern.SetValue(value);
        }
        catch (ElementNotAvailableException ex)
        {
            throw new InvalidOperationException($"The {description} control disappeared before it could be filled.", ex);
        }
    }

    private bool HasEditableField(string label) => FindEditableField(label) is not null;

    private AutomationElement? FindEditableField(string label)
    {
        var elements = GetElements().Where(IsVisibleAndEnabled)
            .Where(e => IsControlType(e, ControlType.Edit) && !IsPasswordField(e))
            .ToList();

        var exact = elements.Where(e => Normalize(GetName(e)).Equals(Normalize(label), StringComparison.OrdinalIgnoreCase)).ToList();
        if (exact.Count == 1)
            return exact[0];
        if (exact.Count > 1)
            return null;

        var partial = elements.Where(e => Normalize(GetName(e)).Contains(Normalize(label), StringComparison.OrdinalIgnoreCase)).ToList();
        if (partial.Count == 1)
            return partial[0];
        if (partial.Count > 1)
            return null;

        // Some SAP HTML controls expose their caption as a Text sibling rather than
        // associating it with the Edit control. Inspect following siblings in that group.
        var labelElement = GetElements().FirstOrDefault(e =>
            IsVisibleAndEnabled(e) &&
            (IsControlType(e, ControlType.Text) || IsControlType(e, ControlType.Custom)) &&
            Normalize(GetName(e)).Equals(Normalize(label), StringComparison.OrdinalIgnoreCase));

        if (labelElement is null)
            return null;

        try
        {
            var walker = TreeWalker.ControlViewWalker;
            var sibling = walker.GetNextSibling(labelElement);
            for (var i = 0; i < 8 && sibling is not null; i++, sibling = walker.GetNextSibling(sibling))
            {
                if (IsControlType(sibling, ControlType.Edit) && IsVisibleAndEnabled(sibling) && !IsPasswordField(sibling))
                    return sibling;

                if (IsControlType(sibling, ControlType.Text) &&
                    !string.IsNullOrWhiteSpace(GetName(sibling)))
                    break;
            }
        }
        catch (ElementNotAvailableException)
        {
            return null;
        }

        return null;
    }

    private void ClickExact(string requestedLabel, int timeoutSeconds)
    {
        SafetyGuard.AssertAllowed(requestedLabel, AllowedActions);

        WaitFor(() =>
        {
            var allMatches = GetElements()
                .Where(IsVisibleAndEnabled)
                .Where(IsClickableControl)
                .Where(e => Normalize(GetName(e)).Equals(Normalize(requestedLabel), StringComparison.OrdinalIgnoreCase))
                .ToList();

            // Prefer the actual button/link/menu/radio control over a Text child
            // that repeats the same accessible name.
            var matches = allMatches.Where(IsPrimaryActionControl).ToList();
            if (matches.Count == 0)
                matches = allMatches;

            if (matches.Count > 1)
                throw new InvalidOperationException(
                    $"Found {matches.Count} visible controls labelled '{requestedLabel}'. No ambiguous click was performed.");

            if (matches.Count == 0)
                return false;

            SafetyGuard.AssertNotForbidden(GetName(matches[0]));
            InvokeOrClick(matches[0], requestedLabel);
            return true;
        }, TimeSpan.FromSeconds(timeoutSeconds), $"Could not find the '{requestedLabel}' control through Windows UI Automation.");

        Console.WriteLine($"Activated: {requestedLabel}");
    }

    private void InvokeOrClick(AutomationElement element, string description)
    {
        try
        {
            element.SetFocus();

            if (element.TryGetCurrentPattern(InvokePattern.Pattern, out var invoke) &&
                invoke is InvokePattern invokePattern)
            {
                invokePattern.Invoke();
                return;
            }

            if (element.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var selection) &&
                selection is SelectionItemPattern selectionPattern)
            {
                selectionPattern.Select();
                return;
            }

            if (element.TryGetCurrentPattern(TogglePattern.Pattern, out var toggle) &&
                toggle is TogglePattern togglePattern)
            {
                togglePattern.Toggle();
                return;
            }

            if (element.TryGetClickablePoint(out var point))
            {
                SetForegroundWindow(_browserWindow);
                SetCursorPos((int)point.X, (int)point.Y);
                mouse_event(MouseLeftDown, 0, 0, 0, UIntPtr.Zero);
                mouse_event(MouseLeftUp, 0, 0, 0, UIntPtr.Zero);
                return;
            }

            throw new InvalidOperationException($"The '{description}' control exposes no safe UI Automation or clickable-point action.");
        }
        catch (ElementNotAvailableException ex)
        {
            throw new InvalidOperationException($"The '{description}' control became unavailable before activation.", ex);
        }
    }

    private bool IsAuthenticatedHomePageMenuPresent()
    {
        return GetElements().Any(e =>
            IsVisibleAndEnabled(e) &&
            Normalize(GetName(e)).Equals(Normalize(MenuMaterials), StringComparison.OrdinalIgnoreCase));
    }

    private void ReportIeModeHint()
    {
        var names = GetElements()
            .Select(GetName)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .ToList();

        var joined = string.Join(" | ", names);
        if (joined.Contains("Internet Explorer mode", StringComparison.OrdinalIgnoreCase) ||
            joined.Contains("IE mode", StringComparison.OrdinalIgnoreCase))
            Console.WriteLine("Edge accessibility tree contains an IE-mode indicator.");
        else
            Console.WriteLine("IE mode is controlled by Edge's saved site configuration; this probe does not change that configuration.");
    }

    private string ReadAccessibleText()
    {
        return string.Join("\n", GetElements()
            .Where(IsVisibleAndEnabled)
            .Select(GetName)
            .Where(n => !string.IsNullOrWhiteSpace(n)));
    }

    private List<AutomationElement> GetElements(bool includeBrowserChromeWhenNoDocument = false)
    {
        try
        {
            var windowCollection = _browserRoot.FindAll(TreeScope.Descendants, Condition.TrueCondition);
            var windowElements = new List<AutomationElement>(Math.Min(windowCollection.Count, 4000));
            for (var i = 0; i < windowCollection.Count && i < 4000; i++)
            {
                try { windowElements.Add(windowCollection[i]); }
                catch (ElementNotAvailableException) { }
            }

            // Browser chrome contains controls such as Edge's own Back button.
            // Only the Document subtree is eligible for SAP interactions.
            var documents = windowElements
                .Where(e => IsControlType(e, ControlType.Document) && !IsOffscreen(e))
                .ToList();

            if (documents.Count == 0)
                return includeBrowserChromeWhenNoDocument ? windowElements : [];

            var pageElements = new List<AutomationElement>();
            foreach (var document in documents)
            {
                pageElements.Add(document);
                var descendants = document.FindAll(TreeScope.Descendants, Condition.TrueCondition);
                for (var i = 0; i < descendants.Count && pageElements.Count < 4000; i++)
                {
                    try { pageElements.Add(descendants[i]); }
                    catch (ElementNotAvailableException) { }
                }
            }

            return pageElements;
        }
        catch (ElementNotAvailableException)
        {
            return [];
        }
        catch (COMException ex)
        {
            throw new InvalidOperationException("Windows UI Automation could not read the Edge accessibility tree.", ex);
        }
    }

    private string WriteUiaDiagnostic()
    {
        var directory = Path.Combine(_repoRoot, "artifacts");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "uia-diagnostic.txt");
        var builder = new StringBuilder();

        builder.AppendLine($"Captured: {DateTime.Now:O}");
        builder.AppendLine($"Edge window title: {BrowserWindowLauncher.GetTitleForDiagnostic(_browserWindow)}");
        builder.AppendLine("This file contains UI Automation names and control metadata only.");
        builder.AppendLine("No Edit control values, password values, or typed credentials are recorded.");
        builder.AppendLine();

        var elements = GetElements(includeBrowserChromeWhenNoDocument: true);
        builder.AppendLine($"Accessible page/window descendants: {elements.Count}");
        foreach (var element in elements)
        {
            try
            {
                if (IsOffscreen(element))
                    continue;

                var name = GetName(element);
                var type = element.Current.ControlType?.ProgrammaticName ?? "Unknown";
                var automationId = Convert.ToString(element.GetCurrentPropertyValue(AutomationElement.AutomationIdProperty)) ?? "";
                var className = Convert.ToString(element.GetCurrentPropertyValue(AutomationElement.ClassNameProperty)) ?? "";
                var password = IsPasswordField(element);

                if (password)
                    name = "[PASSWORD FIELD]";

                if (!string.IsNullOrWhiteSpace(name) ||
                    !string.IsNullOrWhiteSpace(automationId) ||
                    !string.IsNullOrWhiteSpace(className))
                    builder.AppendLine($"type={type}; name={Sanitize(name)}; automationId={Sanitize(automationId)}; class={Sanitize(className)}");
            }
            catch (ElementNotAvailableException)
            {
                // Ignore controls destroyed during navigation.
            }
        }

        File.WriteAllText(path, builder.ToString(), Encoding.UTF8);
        return path;
    }

    private void WaitFor(Func<bool> condition, TimeSpan timeout, string message)
    {
        var until = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < until)
        {
            try
            {
                if (condition())
                    return;
            }
            catch (ElementNotAvailableException)
            {
                // Retry during an Edge/SAP page transition.
            }
            catch (COMException)
            {
                // Retry after transient accessibility-provider errors.
            }

            Thread.Sleep(400);
        }

        var diagnostic = WriteUiaDiagnostic();
        throw new TimeoutException(message + " UIA diagnostic: " + diagnostic);
    }

    private static bool IsVisibleAndEnabled(AutomationElement element)
    {
        try { return !IsOffscreen(element) && element.Current.IsEnabled; }
        catch (ElementNotAvailableException) { return false; }
    }

    private static bool IsOffscreen(AutomationElement element)
    {
        try { return element.Current.IsOffscreen; }
        catch (ElementNotAvailableException) { return true; }
    }

    private static bool IsPasswordField(AutomationElement element)
    {
        try
        {
            var value = element.GetCurrentPropertyValue(AutomationElement.IsPasswordProperty);
            return value is bool isPassword && isPassword;
        }
        catch (ElementNotAvailableException) { return false; }
    }

    private static bool IsControlType(AutomationElement element, ControlType type)
    {
        try { return element.Current.ControlType == type; }
        catch (ElementNotAvailableException) { return false; }
    }

    private static bool IsClickableControl(AutomationElement element)
    {
        try
        {
            var type = element.Current.ControlType;
            return type == ControlType.Button ||
                   type == ControlType.Hyperlink ||
                   type == ControlType.MenuItem ||
                   type == ControlType.RadioButton ||
                   type == ControlType.CheckBox ||
                   type == ControlType.TabItem ||
                   type == ControlType.ListItem ||
                   type == ControlType.TreeItem ||
                   type == ControlType.SplitButton ||
                   type == ControlType.Custom ||
                   type == ControlType.Text;
        }
        catch (ElementNotAvailableException) { return false; }
    }

    private static bool IsPrimaryActionControl(AutomationElement element)
    {
        try
        {
            var type = element.Current.ControlType;
            return type == ControlType.Button ||
                   type == ControlType.Hyperlink ||
                   type == ControlType.MenuItem ||
                   type == ControlType.RadioButton ||
                   type == ControlType.CheckBox ||
                   type == ControlType.TabItem ||
                   type == ControlType.ListItem ||
                   type == ControlType.TreeItem ||
                   type == ControlType.SplitButton;
        }
        catch (ElementNotAvailableException) { return false; }
    }

    private static bool IsLoginButtonLabel(string label)
    {
        var normalized = Normalize(label);
        return normalized.Equals("Log On", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals("Log In", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals("Login", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals("Sign In", StringComparison.OrdinalIgnoreCase);
    }

    private static string GetName(AutomationElement element)
    {
        try { return element.Current.Name ?? ""; }
        catch (ElementNotAvailableException) { return ""; }
    }

    private static string Normalize(string value)
    {
        var collapsed = Regex.Replace(value ?? "", @"\s+", " ").Trim();
        return Regex.Replace(collapsed, @"\s*([()])\s*", "$1");
    }

    private static string Sanitize(string value)
    {
        return (value ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
    }

    private string PrepareOutputPath(PlantJob job)
    {
        var fileName = $"Sub{job.Code.ToLowerInvariant()}-Daily Requirements.xls";
        var path = Path.Combine(_outputDirectory, fileName);

        if (File.Exists(path) && _config.OverwriteExisting)
        {
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            var backupPath = path + ".bak-" + stamp;
            File.Copy(path, backupPath, overwrite: false);
            Console.WriteLine($"Existing export backed up to: {backupPath}");
            return path;
        }

        if (File.Exists(path))
        {
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            path = Path.Combine(_outputDirectory,
                $"Sub{job.Code.ToLowerInvariant()}-Daily Requirements-{stamp}.xls");
        }

        return path;
    }

    private const uint MouseLeftDown = 0x0002;
    private const uint MouseLeftUp = 0x0004;

    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll")]
    private static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extraInfo);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
}

internal static class SafetyGuard
{
    private static readonly Regex Forbidden = new(@"get[\s_-]*variant", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static void AssertNotForbidden(string value)
    {
        if (Forbidden.IsMatch(value ?? ""))
            throw new InvalidOperationException("Safety guard blocked the Get Variant control.");
    }

    public static void AssertAllowed(string requested, IEnumerable<string> allowed)
    {
        AssertNotForbidden(requested);
        if (!allowed.Contains(requested, StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Action is not on the approved workflow allow-list: {requested}");
    }
}
