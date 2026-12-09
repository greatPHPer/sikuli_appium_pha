using OpenQA.Selenium;
using OpenQA.Selenium.IE;

namespace SikuliAppiumPha.Bot;

internal static class EdgeIeModeDriverFactory
{
    public static IWebDriver Create(BotConfig config, string repoRoot)
    {
        var driverDirectory = ResolvePath(config.IeDriverDirectory, repoRoot);
        var driverExecutable = Path.Combine(driverDirectory, "IEDriverServer.exe");

        if (!File.Exists(driverExecutable))
        {
            throw new FileNotFoundException(
                "IEDriverServer.exe was not found. Download IEDriver 4.0.0.0 or later and place it in the configured driver directory.",
                driverExecutable);
        }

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
               throw new FileNotFoundException("Could not locate msedge.exe. Set edgeExecutablePath in config/appsettings.json.");
    }

    private static string ResolvePath(string value, string repoRoot)
    {
        var expanded = Environment.ExpandEnvironmentVariables(value);
        return Path.IsPathRooted(expanded) ? expanded : Path.GetFullPath(Path.Combine(repoRoot, expanded));
    }
}
