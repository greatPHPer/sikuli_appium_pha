using System.Diagnostics;
using System.Reflection;
using OpenQA.Selenium;
using OpenQA.Selenium.IE;

namespace SikuliAppiumPha.Bot;

internal static class EdgeIeModeDriverFactory
{
    private const string EmbeddedDriverResourceName =
        "SikuliAppiumPha.Bot.Embedded.IEDriverServer.exe";

    private static string? _extractedDriverDirectory;

    public static bool HasEmbeddedDriver =>
        Assembly.GetExecutingAssembly().GetManifestResourceInfo(EmbeddedDriverResourceName) is not null;

    public static IWebDriver Create(BotConfig config, string repoRoot, string initialPortalUrl)
    {
        if (!Uri.TryCreate(initialPortalUrl, UriKind.Absolute, out var portalUri) ||
            (portalUri.Scheme != Uri.UriSchemeHttp && portalUri.Scheme != Uri.UriSchemeHttps))
        {
            throw new InvalidOperationException(
                "The first line of the local portal settings file must be an absolute HTTP or HTTPS URL.");
        }

        var driverDirectory = ResolveDriverDirectory(config, repoRoot);
        var edgePath = string.IsNullOrWhiteSpace(config.EdgeExecutablePath)
            ? FindEdgeExecutable()
            : ResolvePath(config.EdgeExecutablePath, repoRoot);

        if (!File.Exists(edgePath))
            throw new FileNotFoundException("Microsoft Edge executable was not found.", edgePath);

        var driverPath = Path.Combine(driverDirectory, "IEDriverServer.exe");
        if (!File.Exists(driverPath))
            throw new FileNotFoundException("IEDriverServer.exe was not found.", driverPath);

        Console.WriteLine("Starting Selenium Internet Explorer Driver in Edge IE-mode.");
        Console.WriteLine("Edge will start directly at the SAP URL; the local WebDriver startup page will be skipped.");
        Console.WriteLine($"Initial IE-mode site: {portalUri.Host}");
        Console.WriteLine("SAP sign-in will use the local portal settings file; credentials are never logged.");
        Console.WriteLine($"Edge executable: {edgePath}");
        Console.WriteLine("IEDriver architecture: 32-bit (Selenium-recommended Windows build).");

        var options = new InternetExplorerOptions
        {
            AttachToEdgeChrome = true,
            EdgeExecutablePath = edgePath,
            IgnoreZoomLevel = true,
            InitialBrowserUrl = initialPortalUrl,
            PageLoadStrategy = PageLoadStrategy.Eager
        };
        options.BrowserAttachTimeout = TimeSpan.FromSeconds(Math.Max(30, config.WaitSeconds));

        var service = InternetExplorerDriverService.CreateDefaultService(driverDirectory);
        service.HideCommandPromptWindow = false;
        service.SuppressInitialDiagnosticInformation = true;

        try
        {
            var driver = new InternetExplorerDriver(service, options, TimeSpan.FromSeconds(120));
            driver.Manage().Timeouts().ImplicitWait = TimeSpan.Zero;
            driver.Manage().Timeouts().PageLoad = TimeSpan.FromSeconds(Math.Max(90, config.WaitSeconds * 3));
            driver.Manage().Timeouts().AsynchronousJavaScript = TimeSpan.FromSeconds(30);
            driver.Manage().Window.Maximize();
            return driver;
        }
        catch (WebDriverException ex) when (
            ex.Message.IndexOf("Protected Mode", StringComparison.OrdinalIgnoreCase) >= 0 ||
            ex.Message.IndexOf("protected mode settings", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            throw new InvalidOperationException(
                "IEDriver reported inconsistent Internet Explorer Protected Mode settings. " +
                "The bot has not bypassed this check. Ask your IT/SAP administrator to verify the " +
                "Internet Options Security-zone Protected Mode configuration, then retry. " +
                "Do not enable IgnoreProtectedModeSettings as a workaround on a managed computer.",
                ex);
        }
    }

    public static void CleanupExtractedDriver()
    {
        var directory = _extractedDriverDirectory;
        _extractedDriverDirectory = null;

        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            return;

        try
        {
            Directory.Delete(directory, recursive: true);
        }
        catch (IOException)
        {
            // The operating system may still have the driver executable open.
        }
        catch (UnauthorizedAccessException)
        {
            // Cleanup is best-effort and must not hide the original automation result.
        }
    }

    private static string ResolveDriverDirectory(BotConfig config, string repoRoot)
    {
        var configuredDirectory = ResolvePath(config.IeDriverDirectory, repoRoot);
        var configuredExecutable = Path.Combine(configuredDirectory, "IEDriverServer.exe");

        if (File.Exists(configuredExecutable))
            return configuredDirectory;

        using var embeddedDriver = Assembly.GetExecutingAssembly()
            .GetManifestResourceStream(EmbeddedDriverResourceName);

        if (embeddedDriver is null)
        {
            throw new FileNotFoundException(
                "IEDriverServer.exe was not found in the configured driver directory and is not embedded. " +
                "For a source build, place the official 32-bit IEDriverServer.exe in the configured driver directory. " +
                "The GitHub Actions distribution embeds this file automatically.",
                configuredExecutable);
        }

        var uniqueDirectory = Path.Combine(
            Path.GetTempPath(),
            "SikuliAppiumPha",
            "IEDriver",
            Process.GetCurrentProcess().Id.ToString(),
            Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(uniqueDirectory);

        var extractedExecutable = Path.Combine(uniqueDirectory, "IEDriverServer.exe");
        using (var output = new FileStream(extractedExecutable, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            embeddedDriver.CopyTo(output);
        }

        _extractedDriverDirectory = uniqueDirectory;
        return uniqueDirectory;
    }

    private static string FindEdgeExecutable()
    {
        var candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                "Microsoft", "Edge", "Application", "msedge.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "Microsoft", "Edge", "Application", "msedge.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Microsoft", "Edge", "Application", "msedge.exe")
        };

        return candidates.FirstOrDefault(File.Exists) ??
               throw new FileNotFoundException(
                   "Could not locate msedge.exe. Set edgeExecutablePath in the optional appsettings.json.");
    }

    private static string ResolvePath(string value, string repoRoot)
    {
        var expanded = Environment.ExpandEnvironmentVariables(value);
        return Path.IsPathRooted(expanded) ? expanded : Path.GetFullPath(Path.Combine(repoRoot, expanded));
    }
}
