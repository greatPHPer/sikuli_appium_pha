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

    public static IWebDriver Create(BotConfig config, string repoRoot)
    {
        var driverDirectory = ResolveDriverDirectory(config, repoRoot);
        var edgePath = string.IsNullOrWhiteSpace(config.EdgeExecutablePath)
            ? FindEdgeExecutable()
            : ResolvePath(config.EdgeExecutablePath, repoRoot);

        if (!File.Exists(edgePath))
            throw new FileNotFoundException("Microsoft Edge executable was not found.", edgePath);

        var options = new InternetExplorerOptions
        {
            AttachToEdgeChrome = true,
            EdgeExecutablePath = edgePath,
            IgnoreZoomLevel = true
        };

        var service = InternetExplorerDriverService.CreateDefaultService(driverDirectory);
        service.HideCommandPromptWindow = false;
        service.SuppressInitialDiagnosticInformation = true;

        var driver = new InternetExplorerDriver(service, options, TimeSpan.FromSeconds(60));
        driver.Manage().Timeouts().ImplicitWait = TimeSpan.Zero;
        driver.Manage().Window.Maximize();
        return driver;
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
            // If Windows still has the driver process open, leave the temporary
            // folder in place. The next run uses a different unique folder.
        }
        catch (UnauthorizedAccessException)
        {
            // Cleanup is best-effort and must not hide the original bot result.
        }
    }

    private static string ResolveDriverDirectory(BotConfig config, string repoRoot)
    {
        var configuredDirectory = ResolvePath(config.IeDriverDirectory, repoRoot);
        var configuredExecutable = Path.Combine(configuredDirectory, "IEDriverServer.exe");

        // Keep compatibility with an explicitly supplied driver directory.
        if (File.Exists(configuredExecutable))
            return configuredDirectory;

        using var embeddedDriver = Assembly.GetExecutingAssembly()
            .GetManifestResourceStream(EmbeddedDriverResourceName);

        if (embeddedDriver is null)
        {
            throw new FileNotFoundException(
                "IEDriverServer.exe was not found beside the application, and the embedded IE driver is missing.",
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
