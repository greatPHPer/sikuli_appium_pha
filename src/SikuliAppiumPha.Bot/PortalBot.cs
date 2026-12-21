using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using OpenQA.Selenium;
using OpenQA.Selenium.Support.UI;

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
    private readonly WebDriverWait _wait;

    public PortalBot(BotConfig config, IWebDriver driver, string repoRoot)
    {
        _config = config;
        _driver = driver;
        _repoRoot = repoRoot;
        var expanded = Environment.ExpandEnvironmentVariables(config.OutputDirectory);
        _outputDirectory = Path.IsPathRooted(expanded)
            ? expanded
            : Path.GetFullPath(Path.Combine(repoRoot, expanded));
        _wait = new WebDriverWait(driver, TimeSpan.FromSeconds(config.WaitSeconds))
        {
            PollingInterval = TimeSpan.FromMilliseconds(Math.Max(300, config.InteractionPauseMilliseconds / 2))
        };
        _wait.IgnoreExceptionTypes(typeof(NoSuchElementException), typeof(StaleElementReferenceException),
            typeof(NoSuchFrameException));
    }

    public void Probe(PortalCredentials credentials)
    {
        WaitForDocumentReady();
        ThrowIfPortalUnavailable();
        EnsureAuthentication(credentials);
        WaitForDocumentReady();
        var path = WriteDomDiagnostic();
        Console.WriteLine($"Selenium DOM diagnostic saved to: {path}");
        Console.WriteLine("The diagnostic records element metadata only. Input values and credentials are never recorded.");
        Console.WriteLine("Probe complete. No report menus or report actions were clicked.");
    }

    public void Run(PortalCredentials credentials)
    {
        WaitForDocumentReady();
        ThrowIfPortalUnavailable();
        EnsureAuthentication(credentials);

        ClickExact(MenuMaterials);
        ClickExact(MenuSupplierProcurement);
        ClickExact(MenuReport);

        Console.WriteLine();
        Console.WriteLine("The Sub-Daily Requirements form should now be visible.");
        WaitFor(() => FindField("Plant") is not null && FindField("Supplier") is not null,
            "The report selection form was not detected. Review artifacts\\selenium-dom-diagnostic.txt.");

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
            ClickExact(_config.SelectionMode);
            ClickExact(_config.PlantScope);
            ClickExact(ButtonExecute);

            WaitFor(() => PageText().Contains(ButtonExport, StringComparison.OrdinalIgnoreCase),
                $"The report result for {job.Code} was not detected. No export was attempted.");

            var targetPath = PrepareOutputPath(job);
            Console.WriteLine($"Export target: {targetPath}");
            ClickExact(ButtonExport);
            WindowsDialogAutomation.SaveExport(targetPath, _config.WaitSeconds, _config.OverwriteExisting);
            WindowsDialogAutomation.DismissKnownExcelPrompts();

            if (!File.Exists(targetPath) || new FileInfo(targetPath).Length == 0)
                throw new IOException($"Export file could not be verified: {targetPath}");

            Console.WriteLine($"Saved: {targetPath}");
            ClickExact(ButtonBack);
            WaitFor(() => FindField("Plant") is not null && FindField("Version") is not null,
                $"Could not return to the selection form after exporting {job.Code}.");
        }

        Console.WriteLine();
        Console.WriteLine("All enabled plant reports completed.");
    }

    private void EnsureAuthentication(PortalCredentials credentials)
    {
        ThrowIfPortalUnavailable();

        Console.WriteLine("Waiting for SAP to render its login form or authenticated home page.");
        var portalReadyWait = new WebDriverWait(_driver, TimeSpan.FromSeconds(Math.Max(60, _config.WaitSeconds)))
        {
            PollingInterval = TimeSpan.FromMilliseconds(Math.Max(400, _config.InteractionPauseMilliseconds / 2))
        };
        portalReadyWait.IgnoreExceptionTypes(typeof(NoSuchElementException), typeof(StaleElementReferenceException),
            typeof(NoSuchFrameException));

        try
        {
            portalReadyWait.Until(_ =>
            {
                ThrowIfPortalUnavailable();

                if (IsLoginFailureVisible())
                    throw new InvalidOperationException(
                        "The SAP page already displays an authentication error. No credentials were submitted.");

                return IsAuthenticated() || IsLoginPage();
            });
        }
        catch (WebDriverTimeoutException ex)
        {
            var diagnostic = WriteDomDiagnostic();
            throw new TimeoutException(
                "The SAP page loaded, but neither the known login form nor an authenticated portal home page " +
                $"appeared within {Math.Max(60, _config.WaitSeconds)} seconds. No credentials were submitted. " +
                $"Review the expanded DOM diagnostic: {diagnostic}", ex);
        }

        if (IsAuthenticated())
        {
            Console.WriteLine("An authenticated SAP session appears to be active.");
            return;
        }

        if (!IsLoginPage())
        {
            var diagnostic = WriteDomDiagnostic();
            throw new InvalidOperationException(
                "SAP login fields were not detected. No credentials were submitted. " +
                $"Review the DOM diagnostic: {diagnostic}");
        }

        Console.WriteLine("SAP login form detected. Submitting credentials loaded from the local three-line settings file.");
        Console.WriteLine("The username and password will not be displayed or written to diagnostics.");

        var username = FindById("logonuidfield");
        var password = FindById("logonpassfield");
        var submit = FindElementsAcrossFrames(By.Name("uidPasswordLogon"))
            .Where(IsDisplayedAndEnabled)
            .ToList();

        if (username is null || password is null || submit.Count != 1)
            throw new InvalidOperationException(
                "The SAP login form did not expose one unambiguous username, password, and Log On control. No credentials were submitted.");

        username.Clear();
        username.SendKeys(credentials.Username);
        password.Clear();
        password.SendKeys(credentials.Password);
        PauseForUiStability();

        // Submit exactly once. Do not retry automatically if authentication fails.
        submit[0].Click();
        Console.WriteLine("SAP login form submitted once. Waiting for the authenticated portal.");

        try
        {
            _wait.Until(_ =>
            {
                ThrowIfPortalUnavailable();
                if (IsAuthenticated())
                    return true;

                if (IsLoginFailureVisible())
                    throw new InvalidOperationException(
                        "SAP rejected the supplied login or displayed an authentication error. " +
                        "The bot will not retry. Check the account or password with your SAP administrator.");

                return false;
            });
        }
        catch (WebDriverTimeoutException ex)
        {
            var diagnostic = WriteDomDiagnostic();
            throw new TimeoutException(
                "SAP authentication was not confirmed after one login submission. No retry was attempted. " +
                $"Review the SAP page and DOM diagnostic: {diagnostic}", ex);
        }

        Console.WriteLine("SAP authentication confirmed.");
    }

    private bool IsLoginFailureVisible()
    {
        var text = PageText();
        return text.Contains("User authentication failed", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("Invalid user", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("Invalid password", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("incorrect password", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("Logon failed", StringComparison.OrdinalIgnoreCase);
    }

    private bool IsLoginPage()
    {
        return FindById("logonuidfield") is not null &&
               FindById("logonpassfield") is not null;
    }

    private bool IsAuthenticated()
    {
        var text = PageText();
        return text.Contains("Log Off", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("Log Out", StringComparison.OrdinalIgnoreCase) ||
               text.Contains(MenuMaterials, StringComparison.OrdinalIgnoreCase);
    }

    private IWebElement? FindById(string id) =>
        FindElementsAcrossFrames(By.Id(id), displayedOnly: false)
            .FirstOrDefault(IsDisplayedAndEnabled);

    private IWebElement? FindField(string label)
    {
        var candidates = FindElementsAcrossFrames(By.CssSelector("input:not([type='password']),textarea,select"))
            .Where(IsDisplayedAndEnabled).ToList();

        var exact = candidates.Where(e =>
            Attr(e, "id").Equals(label, StringComparison.OrdinalIgnoreCase) ||
            Attr(e, "name").Equals(label, StringComparison.OrdinalIgnoreCase) ||
            Attr(e, "aria-label").Equals(label, StringComparison.OrdinalIgnoreCase) ||
            Attr(e, "title").Equals(label, StringComparison.OrdinalIgnoreCase)).ToList();

        if (exact.Count == 1) return exact[0];
        if (exact.Count > 1) return null;

        var labels = FindElementsAcrossFrames(By.XPath(
            $"//*[self::label or self::td or self::span or self::div][normalize-space(translate(string(.),'ABCDEFGHIJKLMNOPQRSTUVWXYZ','abcdefghijklmnopqrstuvwxyz'))='{label.ToLowerInvariant()}']"));
        foreach (var caption in labels)
        {
            try
            {
                var following = caption.FindElements(By.XPath(
                    "following::input[not(@type='password')][1] | following::textarea[1] | following::select[1]"));
                var field = following.FirstOrDefault(IsDisplayedAndEnabled);
                if (field is not null) return field;
            }
            catch (StaleElementReferenceException) { }
        }

        var partial = candidates.Where(e =>
            Attr(e, "id").Contains(label, StringComparison.OrdinalIgnoreCase) ||
            Attr(e, "name").Contains(label, StringComparison.OrdinalIgnoreCase) ||
            Attr(e, "aria-label").Contains(label, StringComparison.OrdinalIgnoreCase) ||
            Attr(e, "title").Contains(label, StringComparison.OrdinalIgnoreCase)).ToList();
        return partial.Count == 1 ? partial[0] : null;
    }

    private void SetField(string label, string value)
    {
        var element = FindField(label);
        if (element is null)
        {
            WriteDomDiagnostic();
            throw new InvalidOperationException($"Could not uniquely identify the '{label}' field. Review artifacts\\selenium-dom-diagnostic.txt.");
        }

        element.Clear();
        element.SendKeys(value);
        PauseForUiStability();
        Console.WriteLine($"Set {label}.");
    }

    private void ClickExact(string requestedLabel)
    {
        SafetyGuard.AssertAllowed(requestedLabel, AllowedActions);
        SafetyGuard.AssertNotForbidden(requestedLabel);

        WaitFor(() =>
        {
            var candidates = FindElementsAcrossFrames(By.XPath(
                "//*[self::button or self::a or self::input[@type='button' or @type='submit' or @type='radio' or @type='checkbox'] or @role='button' or @role='menuitem' or @role='radio' or @role='checkbox']"))
                .Where(IsDisplayedAndEnabled)
                .Where(e => ElementLabel(e).Equals(requestedLabel, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (candidates.Count > 1)
                throw new InvalidOperationException($"Found {candidates.Count} visible controls labelled '{requestedLabel}'. No ambiguous click was performed.");
            if (candidates.Count == 0) return false;

            SafetyGuard.AssertNotForbidden(ElementLabel(candidates[0]));
            candidates[0].Click();
            return true;
        }, $"Could not find the '{requestedLabel}' control.");
        PauseForUiStability();
        ThrowIfPortalUnavailable();
        Console.WriteLine($"Activated: {requestedLabel}");
    }

    private List<IWebElement> FindElementsAcrossFrames(By by) =>
        FindElementsAcrossFrames(by, displayedOnly: true);

    private List<IWebElement> FindElementsAcrossFrames(By by, bool displayedOnly)
    {
        var found = new List<IWebElement>();
        var visitedFrames = 0;
        _driver.SwitchTo().DefaultContent();
        SearchCurrentFrame(by, found, ref visitedFrames, 0, displayedOnly);
        _driver.SwitchTo().DefaultContent();
        return found;
    }

    private void SearchCurrentFrame(
        By by,
        List<IWebElement> found,
        ref int visitedFrames,
        int depth,
        bool displayedOnly)
    {
        if (depth > 12 || visitedFrames > 100) return;

        foreach (var element in _driver.FindElements(by))
        {
            try
            {
                if (!displayedOnly || IsVisibleWithLegacyIeDom(element))
                    found.Add(element);
            }
            catch (StaleElementReferenceException) { }
            catch (JavaScriptException)
            {
                // Selenium's isDisplayed atom is incompatible with some legacy IE document modes.
            }
        }

        var frames = _driver.FindElements(By.CssSelector("iframe,frame")).ToList();
        foreach (var frame in frames)
        {
            if (++visitedFrames > 100) break;

            var switched = false;
            try
            {
                _driver.SwitchTo().Frame(frame);
                switched = true;
                SearchCurrentFrame(by, found, ref visitedFrames, depth + 1, displayedOnly);
            }
            catch (NoSuchFrameException) { }
            catch (StaleElementReferenceException) { }
            finally
            {
                if (switched)
                {
                    try { _driver.SwitchTo().ParentFrame(); }
                    catch (NoSuchFrameException) { _driver.SwitchTo().DefaultContent(); }
                }
            }
        }
    }

    private void WaitForDocumentReady()
    {
        _wait.Until(d =>
        {
            try
            {
                var state = ((IJavaScriptExecutor)d).ExecuteScript("return document.readyState")?.ToString();
                return state == "interactive" || state == "complete";
            }
            catch (WebDriverException) { return false; }
        });
        PauseForUiStability();
        ThrowIfPortalUnavailable();
    }

    private void WaitFor(Func<bool> condition, string message)
    {
        try
        {
            _wait.Until(_ =>
            {
                ThrowIfPortalUnavailable();
                return condition();
            });
        }
        catch (WebDriverTimeoutException ex)
        {
            var diagnostic = WriteDomDiagnostic();
            throw new TimeoutException(message + " DOM diagnostic: " + diagnostic, ex);
        }
    }

    private string PageText()
    {
        var parts = new List<string>();
        foreach (var body in FindElementsAcrossFrames(By.TagName("body"), displayedOnly: false))
        {
            try
            {
                var text = ExecuteDomScript(
                    "var e=arguments[0]; if(!e) return ''; " +
                    "var t=(typeof e.innerText==='string') ? e.innerText : e.textContent; " +
                    "return t || '';",
                    body)?.ToString() ?? "";

                if (!string.IsNullOrWhiteSpace(text))
                    parts.Add(text);
            }
            catch (StaleElementReferenceException) { }
            catch (JavaScriptException) { }
            catch (WebDriverException) { }
        }
        return string.Join("\\n", parts);
    }

    private void ThrowIfPortalUnavailable()
    {
        var text = PageText();
        if (text.Contains("Temparary Unavailable", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("Temporary Unavailable", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("Temporarily Unavailable", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("Please contact to your administrator", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("Please contact your administrator", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                "The SAP portal is displaying an unavailable page. The bot stopped without retrying, signing in, or clicking anything. Contact the SAP administrator.");
    }

    private string WriteDomDiagnostic()
    {
        var directory = Path.Combine(_repoRoot, "artifacts");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "selenium-dom-diagnostic.txt");
        var builder = new StringBuilder();
        builder.AppendLine($"Captured: {DateTime.Now:O}");
        builder.AppendLine($"Title: {SafeTitle()}");
        builder.AppendLine($"URL: {SafeUrl()}");
        builder.AppendLine(DocumentModeDescription());
        builder.AppendLine("Element metadata only. No input values, password values, cookies, or credentials are recorded.");

        try
        {
            builder.AppendLine($"Window count: {_driver.WindowHandles.Count}");
            builder.AppendLine($"Root document readyState: {((IJavaScriptExecutor)_driver).ExecuteScript("return document.readyState")}");
            builder.AppendLine($"Root document input count: {_driver.FindElements(By.CssSelector("input")).Count}");
            builder.AppendLine($"Root document frame count: {_driver.FindElements(By.CssSelector("iframe,frame")).Count}");
            builder.AppendLine($"Root document form count: {_driver.FindElements(By.TagName("form")).Count}");
        }
        catch (WebDriverException ex)
        {
            builder.AppendLine($"Root document metadata unavailable: {ex.GetType().Name}");
        }

        var count = 0;
        foreach (var element in FindElementsAcrossFrames(
                     By.CssSelector("input,button,a,select,textarea,[role],label,iframe,frame,form"),
                     displayedOnly: false))
        {
            if (count++ >= 1500) break;
            try
            {
                var type = Attr(element, "type");
                // Never read or log value, text, password, cookie, or form contents.
                builder.AppendLine(
                    $"tag={element.TagName}; type={Sanitize(type)}; " +
                    $"id={Sanitize(Attr(element, "id"))}; name={Sanitize(Attr(element, "name"))}; " +
                    $"title={Sanitize(Attr(element, "title"))}; role={Sanitize(Attr(element, "role"))}; " +
                    $"aria-label={Sanitize(Attr(element, "aria-label"))}; displayed={element.Displayed}");
            }
            catch (StaleElementReferenceException) { }
            catch (WebDriverException) { }
        }

        builder.AppendLine($"DOM elements recorded: {count}");
        File.WriteAllText(path, builder.ToString(), Encoding.UTF8);
        return path;
    }

    private string SafeTitle()
    {
        try { return _driver.Title; } catch { return ""; }
    }

    private string SafeUrl()
    {
        try { return _driver.Url; } catch { return ""; }
    }

    private string Attr(IWebElement element, string name)
    {
        try
        {
            return ExecuteDomScript(
                "var e=arguments[0], n=arguments[1]; " +
                "if(!e) return ''; " +
                "var v=e.getAttribute ? e.getAttribute(n) : null; " +
                "if(v===null || typeof v==='undefined') v=e[n]; " +
                "return (v===null || typeof v==='undefined') ? '' : String(v);",
                element, name)?.ToString() ?? "";
        }
        catch (WebDriverException) { return ""; }
    }

    private string ElementLabel(IWebElement element)
    {
        try
        {
            var text = ExecuteDomScript(
                "var e=arguments[0]; if(!e) return ''; " +
                "var t=(typeof e.innerText==='string') ? e.innerText : e.textContent; " +
                "if(!t) t=e.value; " +
                "if(!t && e.getAttribute) t=e.getAttribute('aria-label'); " +
                "if(!t && e.getAttribute) t=e.getAttribute('title'); " +
                "return t || '';",
                element)?.ToString() ?? "";
            return Regex.Replace(text, @"\s+", " ").Trim();
        }
        catch (WebDriverException) { return ""; }
    }

    private bool IsDisplayedAndEnabled(IWebElement element)
    {
        try
        {
            return Convert.ToBoolean(ExecuteDomScript(
                "var e=arguments[0]; if(!e || e.disabled===true) return false; " +
                "var n=e; while(n && n.nodeType===1){ " +
                "var s=n.currentStyle || (window.getComputedStyle ? window.getComputedStyle(n,null) : null); " +
                "if(s && (s.display==='none' || s.visibility==='hidden')) return false; " +
                "n=n.parentElement; } " +
                "return !!(e.offsetWidth || e.offsetHeight || (e.getClientRects && e.getClientRects().length));",
                element) ?? false);
        }
        catch (StaleElementReferenceException) { return false; }
        catch (JavaScriptException) { return false; }
        catch (WebDriverException) { return false; }
    }

    private bool IsVisibleWithLegacyIeDom(IWebElement element) =>
        IsDisplayedAndEnabled(element);

    private object? ExecuteDomScript(string script, params object[] args) =>
        ((IJavaScriptExecutor)_driver).ExecuteScript(script, args);

    private string DocumentModeDescription()
    {
        try
        {
            var mode = ExecuteDomScript(
                "return (typeof document.documentMode==='undefined') ? 'not reported' : String(document.documentMode);");
            var compat = ExecuteDomScript("return document.compatMode || 'not reported';");
            return $"Document mode: {mode}; compatMode: {compat}";
        }
        catch (WebDriverException ex)
        {
            return $"Document mode: unavailable ({ex.GetType().Name})";
        }
    }

    private static string Sanitize(string value) =>
        (value ?? "").Replace("\r", " ").Replace("\n", " ").Trim();

    private void PauseForUiStability() =>
        Thread.Sleep(_config.InteractionPauseMilliseconds);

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
}

internal static class SafetyGuard
{
    private static readonly Regex Forbidden =
        new(@"get[\s_-]*variant", RegexOptions.IgnoreCase | RegexOptions.Compiled);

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
