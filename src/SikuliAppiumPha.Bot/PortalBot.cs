using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using OpenQA.Selenium;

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
    private readonly IWebDriver _driver;
    private readonly string _repoRoot;
    private readonly string _outputDirectory;

    public PortalBot(BotConfig config, IWebDriver driver, string repoRoot)
    {
        _config = config;
        _driver = driver;
        _repoRoot = repoRoot;
        var expanded = Environment.ExpandEnvironmentVariables(config.OutputDirectory);
        _outputDirectory = Path.IsPathRooted(expanded)
            ? expanded
            : Path.GetFullPath(Path.Combine(repoRoot, expanded));
    }

    public void Probe(PortalCredentials credentials)
    {
        OpenPortalAndSignIn(credentials);
        Console.WriteLine("Capturing visible page controls. No report actions will be clicked.");
        var path = WriteDomDiagnostic();
        Console.WriteLine($"DOM diagnostic saved to: {path}");
        Console.WriteLine("Input values and password fields are omitted from the diagnostic.");
    }

    public void Run(PortalCredentials credentials)
    {
        OpenPortalAndSignIn(credentials);

        // These are the three visible navigation labels shown in the recording.
        ClickExact(MenuMaterials, _config.WaitSeconds);
        ClickExact(MenuSupplierProcurement, _config.WaitSeconds);
        ClickExact(MenuReport, _config.WaitSeconds);

        Console.WriteLine();
        Console.WriteLine("The Sub-Daily Requirements form should now be visible.");
        Console.WriteLine("Check that the SAP security prompt, if any, has been reviewed and approved manually.");
        WaitFor(() => HasInputLabel("Plant") && HasInputLabel("Supplier"),
            TimeSpan.FromSeconds(_config.WaitSeconds),
            "The report selection form was not detected.");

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

            // Clicking an already-selected radio label leaves it selected.
            ClickExact(_config.SelectionMode, _config.WaitSeconds);
            ClickExact(_config.PlantScope, _config.WaitSeconds);

            ClickExact(ButtonExecute, _config.WaitSeconds);

            WaitFor(() =>
            {
                var text = ReadAllVisibleText();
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

            // This is the normal report-page Back button used to return to the form.
            // The Get Variant control and its Cancel detour are never referenced or invoked.
            ClickExact(ButtonBack, _config.WaitSeconds);
            WaitFor(() => HasInputLabel("Plant") && HasInputLabel("Version"),
                TimeSpan.FromSeconds(_config.WaitSeconds),
                $"Could not return to the selection form after exporting {job.Code}.");
        }

        Console.WriteLine();
        Console.WriteLine("All enabled plant reports completed.");
    }

    private void OpenPortalAndSignIn(PortalCredentials credentials)
    {
        Console.WriteLine("Opening the portal URL read from credential file line 1.");
        _driver.Navigate().GoToUrl(credentials.PortalUrl);

        if (IsAuthenticated())
        {
            Console.WriteLine("An authenticated SAP session is already active.");
            return;
        }

        Console.WriteLine("Waiting for the SAP login form.");
        WaitFor(
            () => IsAuthenticated() || TryInAnyFrame(() => TrySubmitLogin(credentials)),
            TimeSpan.FromSeconds(Math.Max(30, _config.WaitSeconds)),
            "The SAP login form was not recognised. No credentials were entered.");

        if (!IsAuthenticated())
        {
            Console.WriteLine("Login details submitted. Waiting for SAP authentication.");
            try
            {
                WaitFor(
                    IsAuthenticated,
                    TimeSpan.FromSeconds(Math.Max(90, _config.WaitSeconds * 3)),
                    "SAP login did not reach the authenticated home page. Check the portal response and local credential file.");
            }
            catch (TimeoutException)
            {
                Console.WriteLine("SAP authentication could not be confirmed automatically.");
                Console.WriteLine("If the portal displayed a CAPTCHA, security notice, or one-time challenge, complete it manually.");
                Console.WriteLine("Press Enter after completing the challenge to re-check the SAP home page.");
                Console.ReadLine();

                WaitFor(
                    IsAuthenticated,
                    TimeSpan.FromSeconds(_config.WaitSeconds),
                    "SAP authentication could not be confirmed. The bot stopped before opening any report.");
            }
        }

        Console.WriteLine("SAP login confirmed.");
    }

    private bool TrySubmitLogin(PortalCredentials credentials)
    {
        var passwordFields = _driver.FindElements(By.CssSelector("input[type='password']"))
            .Where(IsVisibleAndEnabled)
            .ToList();

        // Do not guess if more than one password input is visible.
        if (passwordFields.Count != 1)
            return false;

        var passwordField = passwordFields[0];
        var usernameField = FindUsernameField(passwordField);
        if (usernameField == null)
            return false;

        var loginButtons = _driver.FindElements(By.XPath(
                "//input[@type='submit' or @type='button'] | //button | //a | //*[@role='button']"))
            .Where(IsVisibleAndEnabled)
            .Where(element => IsLoginButtonLabel(GetElementLabel(element)))
            .ToList();

        // Require exactly one login action on the page.
        if (loginButtons.Count != 1)
            return false;

        var loginButton = loginButtons[0];
        SafetyGuard.AssertNotForbidden(GetElementLabel(loginButton));

        usernameField.Click();
        usernameField.SendKeys(OpenQA.Selenium.Keys.Control + "a");
        usernameField.SendKeys(credentials.Username);

        passwordField.Click();
        passwordField.SendKeys(OpenQA.Selenium.Keys.Control + "a");

        // Selenium requires a string for SendKeys. It is never logged or persisted.
        var password = credentials.GetPasswordForLogin();
        passwordField.SendKeys(password);

        loginButton.Click();
        return true;
    }

    private IWebElement FindUsernameField(IWebElement passwordField)
    {
        var preferredSelectors = new[]
        {
            "input[name='j_username']",
            "input[id='j_username']",
            "input[name='username']",
            "input[id='username']",
            "input[name='user']",
            "input[id='user']"
        };

        foreach (var selector in preferredSelectors)
        {
            var candidate = _driver.FindElements(By.CssSelector(selector))
                .FirstOrDefault(IsVisibleAndEnabled);
            if (candidate != null)
                return candidate;
        }

        var labelXpaths = new[]
        {
            "//label[normalize-space(.)='ID']/following::input[not(@type='hidden') and not(@type='password')][1]",
            "//*[self::td or self::span or self::div][normalize-space(.)='ID']/following::input[not(@type='hidden') and not(@type='password')][1]",
            "./preceding::input[not(@type='hidden') and not(@type='password') and not(@type='submit') and not(@type='button') and not(@type='checkbox') and not(@type='radio')][1]"
        };

        foreach (var xpath in labelXpaths)
        {
            try
            {
                var candidate = xpath.StartsWith("./", StringComparison.Ordinal)
                    ? passwordField.FindElement(By.XPath(xpath))
                    : _driver.FindElement(By.XPath(xpath));

                if (IsVisibleAndEnabled(candidate) &&
                    !string.Equals(candidate.GetAttribute("type"), "password", StringComparison.OrdinalIgnoreCase))
                    return candidate;
            }
            catch (NoSuchElementException)
            {
                // Try the next username-field relationship.
            }
            catch (StaleElementReferenceException)
            {
                return null;
            }
        }

        return null;
    }

    private static bool IsLoginButtonLabel(string label)
    {
        var normalized = Normalize(label);
        return normalized.Equals("Log On", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals("Log In", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals("Login", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals("Sign In", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsVisibleAndEnabled(IWebElement element)
    {
        try { return element.Displayed && element.Enabled; }
        catch (WebDriverException) { return false; }
    }

    private bool IsAuthenticated()
    {
        var text = ReadAllVisibleText();
        return text.Contains("Log Off", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("Log Out", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("Welcome:", StringComparison.OrdinalIgnoreCase) ||
               text.Contains(MenuMaterials, StringComparison.OrdinalIgnoreCase);
    }

    private void SetField(string label, string value)
    {
        if (!TryInAnyFrame(() =>
            {
                var xpaths = new[]
                {
                    $"//tr[.//*[normalize-space(.)='{label}']]//input[not(@type='hidden')][1]",
                    $"//td[normalize-space(.)='{label}']/following-sibling::td[1]//input[not(@type='hidden')][1]",
                    $"//label[normalize-space(.)='{label}']/following::input[not(@type='hidden')][1]",
                    $"//*[self::span or self::div][normalize-space(.)='{label}']/following::input[not(@type='hidden')][1]"
                };

                foreach (var xpath in xpaths)
                {
                    foreach (var input in _driver.FindElements(By.XPath(xpath)))
                    {
                        try
                        {
                            if (!input.Displayed || !input.Enabled)
                                continue;

                            input.Click();
                            input.SendKeys(OpenQA.Selenium.Keys.Control + "a");
                            input.SendKeys(value);
                            input.SendKeys(OpenQA.Selenium.Keys.Tab);
                            return true;
                        }
                        catch (WebDriverException)
                        {
                            // Try the next label-to-input relationship.
                        }
                    }
                }

                return false;
            }))
        {
            WriteDomDiagnostic();
            throw new InvalidOperationException($"Could not locate an editable field beside the '{label}' label.");
        }

        Console.WriteLine($"Set {label}.");
    }

    private bool HasInputLabel(string label)
    {
        return TryInAnyFrame(() =>
        {
            var xpaths = new[]
            {
                $"//tr[.//*[normalize-space(.)='{label}']]//input[not(@type='hidden')]",
                $"//td[normalize-space(.)='{label}']/following-sibling::td[1]//input[not(@type='hidden')]",
                $"//label[normalize-space(.)='{label}']/following::input[not(@type='hidden')]"
            };

            return xpaths.Any(xpath => _driver.FindElements(By.XPath(xpath)).Any(e =>
            {
                try { return e.Displayed; }
                catch (WebDriverException) { return false; }
            }));
        });
    }

    private void ClickExact(string requestedLabel, int timeoutSeconds)
    {
        SafetyGuard.AssertAllowed(requestedLabel, AllowedActions);

        WaitFor(() => TryInAnyFrame(() => TryClickCurrentFrame(requestedLabel)),
            TimeSpan.FromSeconds(timeoutSeconds),
            $"Could not find the '{requestedLabel}' control.");

        Console.WriteLine($"Clicked: {requestedLabel}");
    }

    private bool TryClickCurrentFrame(string requestedLabel)
    {
        var xpath = "//*[self::a or self::button or self::input or self::label or self::span or self::td or @role='button']";
        foreach (var element in _driver.FindElements(By.XPath(xpath)))
        {
            try
            {
                if (!element.Displayed || !element.Enabled)
                    continue;

                var label = GetElementLabel(element);
                if (!Normalize(label).Equals(Normalize(requestedLabel), StringComparison.OrdinalIgnoreCase))
                    continue;

                SafetyGuard.AssertNotForbidden(label);
                element.Click();
                return true;
            }
            catch (StaleElementReferenceException)
            {
                return false;
            }
            catch (ElementClickInterceptedException)
            {
                // Continue to another exact visible match.
            }
            catch (ElementNotInteractableException)
            {
                // Continue to another exact visible match.
            }
        }

        return false;
    }

    private static string GetElementLabel(IWebElement element)
    {
        foreach (var attribute in new[] { "aria-label", "alt", "value", "title" })
        {
            var value = element.GetAttribute(attribute);
            if (!string.IsNullOrWhiteSpace(value))
                return value;
        }

        return element.Text ?? "";
    }

    private static string Normalize(string value)
    {
        var collapsed = Regex.Replace(value ?? "", @"\s+", " ").Trim();
        // SAP GUI labels can render with or without spaces inside parentheses.
        return Regex.Replace(collapsed, @"\s*([()])\s*", "$1");
    }

    private bool TryInAnyFrame(Func<bool> action)
    {
        try
        {
            _driver.SwitchTo().DefaultContent();
            if (TrySearchFrames(action, 0))
                return true;
        }
        catch (WebDriverException)
        {
            // A page refresh or frame replacement can invalidate a search.
        }
        finally
        {
            try { _driver.SwitchTo().DefaultContent(); } catch (WebDriverException) { }
        }

        return false;
    }

    private bool TrySearchFrames(Func<bool> action, int depth)
    {
        try
        {
            if (action())
                return true;

            if (depth >= 5)
                return false;

            var frames = _driver.FindElements(By.CssSelector("iframe, frame")).ToList();
            foreach (var frame in frames)
            {
                try
                {
                    _driver.SwitchTo().Frame(frame);
                    if (TrySearchFrames(action, depth + 1))
                    {
                        _driver.SwitchTo().ParentFrame();
                        return true;
                    }
                    _driver.SwitchTo().ParentFrame();
                }
                catch (WebDriverException)
                {
                    try { _driver.SwitchTo().ParentFrame(); } catch (WebDriverException) { }
                }
            }
        }
        catch (WebDriverException)
        {
            return false;
        }

        return false;
    }

    private string ReadAllVisibleText()
    {
        var builder = new StringBuilder();
        try
        {
            _driver.SwitchTo().DefaultContent();
            CollectFrameText(builder, 0);
        }
        catch (WebDriverException)
        {
            // A transient navigation may briefly leave the document unavailable.
        }
        finally
        {
            try { _driver.SwitchTo().DefaultContent(); } catch (WebDriverException) { }
        }

        return builder.ToString();
    }

    private void CollectFrameText(StringBuilder builder, int depth)
    {
        if (depth > 5)
            return;

        try
        {
            var body = _driver.FindElements(By.TagName("body")).FirstOrDefault();
            if (body is not null && body.Displayed)
                builder.AppendLine(body.Text);

            var frames = _driver.FindElements(By.CssSelector("iframe, frame")).ToList();
            foreach (var frame in frames)
            {
                try
                {
                    _driver.SwitchTo().Frame(frame);
                    CollectFrameText(builder, depth + 1);
                    _driver.SwitchTo().ParentFrame();
                }
                catch (WebDriverException)
                {
                    try { _driver.SwitchTo().ParentFrame(); } catch (WebDriverException) { }
                }
            }
        }
        catch (WebDriverException)
        {
            // Ignore an individual frame that is not accessible.
        }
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
            catch (WebDriverException)
            {
                // Retry during page transitions.
            }

            Thread.Sleep(300);
        }

        WriteDomDiagnostic();
        throw new TimeoutException(message);
    }

    private string WriteDomDiagnostic()
    {
        var directory = Path.Combine(_repoRoot, "artifacts");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "dom-diagnostic.txt");
        var builder = new StringBuilder();

        builder.AppendLine($"Captured: {DateTime.Now:O}");
        builder.AppendLine($"Title: {_driver.Title}");
        builder.AppendLine("Visible interactive controls and input attributes follow.");
        builder.AppendLine("Input values and password inputs are intentionally excluded.");
        builder.AppendLine();

        try
        {
            _driver.SwitchTo().DefaultContent();
            CollectDiagnostics(builder, 0);
        }
        catch (WebDriverException ex)
        {
            builder.AppendLine("Diagnostic collection error: " + ex.GetType().Name);
        }
        finally
        {
            try { _driver.SwitchTo().DefaultContent(); } catch (WebDriverException) { }
        }

        File.WriteAllText(path, builder.ToString());
        return path;
    }

    private void CollectDiagnostics(StringBuilder builder, int depth)
    {
        if (depth > 5)
            return;

        try
        {
            foreach (var element in _driver.FindElements(By.XPath("//input | //button | //a | //*[@role='button']")))
            {
                try
                {
                    var tag = element.TagName;
                    var type = element.GetAttribute("type") ?? "";
                    if (tag.Equals("input", StringComparison.OrdinalIgnoreCase) &&
                        type.Equals("password", StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (!element.Displayed)
                        continue;

                    builder.AppendLine(
                        $"tag={tag}; type={type}; id={element.GetAttribute("id")}; name={element.GetAttribute("name")}; " +
                        $"aria-label={element.GetAttribute("aria-label")}; title={element.GetAttribute("title")}; text={Normalize(element.Text)}");
                }
                catch (WebDriverException)
                {
                    // Skip stale elements.
                }
            }

            var frames = _driver.FindElements(By.CssSelector("iframe, frame")).ToList();
            foreach (var frame in frames)
            {
                try
                {
                    _driver.SwitchTo().Frame(frame);
                    CollectDiagnostics(builder, depth + 1);
                    _driver.SwitchTo().ParentFrame();
                }
                catch (WebDriverException)
                {
                    try { _driver.SwitchTo().ParentFrame(); } catch (WebDriverException) { }
                }
            }
        }
        catch (WebDriverException)
        {
            // Continue with the remaining accessible frames.
        }
    }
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
