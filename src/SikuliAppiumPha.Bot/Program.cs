using OpenQA.Selenium;

namespace SikuliAppiumPha.Bot;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        IWebDriver? driver = null;
        try
        {
            if (args.Any(a => a.Equals("--help", StringComparison.OrdinalIgnoreCase) ||
                              a.Equals("-h", StringComparison.OrdinalIgnoreCase)))
            {
                PrintHelp();
                return 0;
            }

            var explicitConfigPath = GetOption(args, "--config");
            var configPath = explicitConfigPath is not null
                ? Path.GetFullPath(explicitConfigPath)
                : FindOptionalConfigPath();

            if (explicitConfigPath is not null && !File.Exists(configPath))
            {
                Console.Error.WriteLine($"Configuration not found: {configPath}");
                return 2;
            }

            if (!File.Exists(configPath))
                Console.WriteLine("Using embedded default configuration; no external appsettings.json is required.");

            var config = BotConfig.Load(configPath);
            config.Validate();

            var enabledPlants = config.Plants.Where(p => p.Enabled).ToList();
            var execute = args.Any(a => a.Equals("--execute", StringComparison.OrdinalIgnoreCase));
            var probe = args.Any(a => a.Equals("--probe", StringComparison.OrdinalIgnoreCase));

            if (!execute && !probe)
            {
                Console.WriteLine("DRY RUN — no credential file is opened, no browser is opened and no controls are clicked.");
                Console.WriteLine($"Portal URL source: first line of {config.CredentialFileName} in the one open File Explorer folder");
                Console.WriteLine("SAP authentication: automatic from lines 2 and 3 of the local portal settings file.");
                Console.WriteLine("Browser automation: IEDriver launches Edge in IE mode and navigates its controlled session to SAP.");
                Console.WriteLine($"Pause after UI actions: {config.InteractionPauseMilliseconds} ms (for page/UI stability).");
                Console.WriteLine($"Supplier: {config.Supplier}");
                Console.WriteLine($"Planning date: {config.GetPlanningDate().ToString("dd.MM.yyyy", System.Globalization.CultureInfo.InvariantCulture)}");
                Console.WriteLine($"Selection: {config.SelectionMode} / {config.PlantScope}");
                Console.WriteLine($"Output directory: {Environment.ExpandEnvironmentVariables(config.OutputDirectory)}");
                Console.WriteLine();
                foreach (var plant in enabledPlants)
                    Console.WriteLine($"  {plant.Code} / version {plant.Version} -> Sub{plant.Code.ToLowerInvariant()}-Daily Requirements.xls");
                Console.WriteLine();
                Console.WriteLine("Run with --probe to launch the IEDriver-controlled Edge IE-mode session, sign in from the local settings file, and inspect SAP DOM controls.");
                Console.WriteLine("Run with --execute only after a successful probe on this computer.");
                return 0;
            }

            var repoRoot = Directory.GetCurrentDirectory();
            var credentials = CredentialFileReader.LoadFromOpenExplorer(config.CredentialFileName);

            // IEDriver must own the Edge IE-mode browser session. Do not pre-launch
            // Edge separately: that can leave WebDriver attached to its own local
            // startup page instead of the SAP tab.
            driver = EdgeIeModeDriverFactory.Create(config, repoRoot);
            var portalUri = new Uri(credentials.PortalUrl);
            Console.WriteLine($"Navigating the IEDriver-controlled Edge session to {portalUri.Host}.");
            driver.Navigate().GoToUrl(credentials.PortalUrl);

            var currentUri = new Uri(driver.Url);
            if (!currentUri.Host.Equals(portalUri.Host, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"IEDriver did not navigate to the SAP portal. Expected host '{portalUri.Host}', " +
                    $"but the controlled browser is at '{currentUri.Host}'. No credentials were submitted.");
            }

            Console.WriteLine($"WebDriver is now controlling the SAP portal page: {currentUri.Host}");
            var bot = new PortalBot(config, driver, repoRoot);

            if (probe)
                bot.Probe(credentials);
            else
                bot.Run(credentials);

            if (config.LeaveBrowserOpen)
            {
                Console.WriteLine("Review the SAP browser session. Press Enter to finish; Edge will remain open.");
                Console.ReadLine();
            }

            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine();
            Console.Error.WriteLine("BOT STOPPED:");
            Console.Error.WriteLine(ex.ToString());
            return 1;
        }
        finally
        {
            if (driver is not null && !BotConfigLeaveBrowserOpen(args))
            {
                try { driver.Quit(); }
                catch (WebDriverException) { }
                driver.Dispose();
            }

            EdgeIeModeDriverFactory.CleanupExtractedDriver();
        }
    }

    private static bool BotConfigLeaveBrowserOpen(string[] args)
    {
        // The default is true. An explicit config can set false; the process keeps
        // the browser attached when true so the operator can inspect the SAP page.
        var explicitConfig = GetOption(args, "--config");
        var configPath = explicitConfig is not null
            ? Path.GetFullPath(explicitConfig)
            : FindOptionalConfigPath();
        try { return BotConfig.Load(configPath).LeaveBrowserOpen; }
        catch { return true; }
    }

    private static string FindOptionalConfigPath()
    {
        var candidates = new[]
        {
            Path.Combine(Environment.CurrentDirectory, "config", "appsettings.json"),
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config", "appsettings.json"),
            Path.Combine(Environment.CurrentDirectory, "appsettings.json"),
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "appsettings.json")
        };

        return candidates.FirstOrDefault(File.Exists)
            ?? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config", "appsettings.json");
    }

    private static string? GetOption(string[] args, string name)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (args[i].Equals(name, StringComparison.OrdinalIgnoreCase))
                return args[i + 1];
        }
        return null;
    }

    private static void PrintHelp()
    {
        Console.WriteLine("PHA Sub-Daily Requirements Bot");
        Console.WriteLine("  (no arguments)  Print a dry-run plan; never reads credentials or opens a browser");
        Console.WriteLine("  --dry-run        Print a dry-run plan");
        Console.WriteLine("  --probe          Launch the IEDriver-controlled Edge IE-mode session, sign in from the local file, and inspect DOM controls");
        Console.WriteLine("  --execute        Launch the IEDriver-controlled Edge IE-mode session, sign in from the local file, and run enabled reports");
        Console.WriteLine("  --config <path>  Optional external JSON configuration override");
    }
}
