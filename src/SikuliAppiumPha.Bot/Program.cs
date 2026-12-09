using OpenQA.Selenium;

namespace SikuliAppiumPha.Bot;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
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
                Console.WriteLine($"Credential source: {config.CredentialFileName} in the one open File Explorer folder");
                Console.WriteLine("Credential layout: line 1 = URL, line 2 = username, line 3 = password");
                Console.WriteLine("Credential values are not displayed or logged.");
                Console.WriteLine($"Bundled IE driver: {(EdgeIeModeDriverFactory.HasEmbeddedDriver ? "included" : "MISSING")}");
                if (!EdgeIeModeDriverFactory.HasEmbeddedDriver)
                    throw new InvalidOperationException("This executable does not contain the bundled IEDriverServer.");
                Console.WriteLine($"Supplier: {config.Supplier}");
                Console.WriteLine($"Planning date: {config.GetPlanningDate().ToString("dd.MM.yyyy", System.Globalization.CultureInfo.InvariantCulture)}");
                Console.WriteLine($"Selection: {config.SelectionMode} / {config.PlantScope}");
                Console.WriteLine($"Output directory: {Environment.ExpandEnvironmentVariables(config.OutputDirectory)}");
                Console.WriteLine();
                foreach (var plant in enabledPlants)
                    Console.WriteLine($"  {plant.Code} / version {plant.Version} -> Sub{plant.Code.ToLowerInvariant()}-Daily Requirements.xls");
                Console.WriteLine();
                Console.WriteLine("Run with --probe to sign in and inspect the SAP page, or --execute to run reports.");
                return 0;
            }

            var repoRoot = Directory.GetCurrentDirectory();
            IWebDriver? driver = null;

            // Locate the credential file using the single open File Explorer folder,
            // display that file in Notepad, and read the three lines without logging secrets.
            using (var credentials = CredentialFileReader.LoadFromOpenExplorer(config.CredentialFileName))
            {
                try
                {
                    driver = EdgeIeModeDriverFactory.Create(config, repoRoot);
                    var bot = new PortalBot(config, driver, repoRoot);

                    if (probe)
                        bot.Probe(credentials);
                    else
                        bot.Run(credentials);

                    if (config.LeaveBrowserOpen)
                    {
                        Console.WriteLine("Review the SAP browser session. Press Enter to close the browser and finish.");
                        Console.ReadLine();
                    }

                    return 0;
                }
                finally
                {
                    if (driver is not null)
                    {
                        try { driver.Quit(); }
                        catch (WebDriverException) { }
                        driver.Dispose();
                    }

                    EdgeIeModeDriverFactory.CleanupExtractedDriver();
                }
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine();
            Console.Error.WriteLine("BOT STOPPED:");
            // Include inner exceptions and stack details so runtime assembly-loading
            // failures can be diagnosed without exposing credential values.
            Console.Error.WriteLine(ex.ToString());
            return 1;
        }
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
        Console.WriteLine("  (no arguments)  Print a dry-run plan; never reads credentials or clicks anything");
        Console.WriteLine("  --dry-run        Print a dry-run plan");
        Console.WriteLine("  --probe          Read credentials, sign in, and inspect SAP controls without running reports");
        Console.WriteLine("  --execute        Read credentials, sign in, and execute enabled plant reports");
        Console.WriteLine("  --config <path>  Optional external JSON configuration override");
    }
}
