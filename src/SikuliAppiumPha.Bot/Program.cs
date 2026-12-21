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
                Console.WriteLine($"Portal URL source: first line of {config.CredentialFileName} in the one open File Explorer folder");
                Console.WriteLine("SAP authentication: manual only; the bot does not read or submit credentials.");
                Console.WriteLine($"Pause after UI actions: {config.InteractionPauseMilliseconds} ms (for page/UI stability).");
                Console.WriteLine("Browser automation: direct Microsoft Edge launch + Windows UI Automation (no Selenium/IEDriver).");
                Console.WriteLine($"Supplier: {config.Supplier}");
                Console.WriteLine($"Planning date: {config.GetPlanningDate().ToString("dd.MM.yyyy", System.Globalization.CultureInfo.InvariantCulture)}");
                Console.WriteLine($"Selection: {config.SelectionMode} / {config.PlantScope}");
                Console.WriteLine($"Output directory: {Environment.ExpandEnvironmentVariables(config.OutputDirectory)}");
                Console.WriteLine();
                foreach (var plant in enabledPlants)
                    Console.WriteLine($"  {plant.Code} / version {plant.Version} -> Sub{plant.Code.ToLowerInvariant()}-Daily Requirements.xls");
                Console.WriteLine();
                Console.WriteLine("Run with --probe to open Edge and inspect its accessibility tree, or --execute to run reports.");
                return 0;
            }

            var repoRoot = Directory.GetCurrentDirectory();
            var portalAddress = CredentialFileReader.LoadPortalAddressFromOpenExplorer(config.CredentialFileName);

            var browserWindow = BrowserWindowLauncher.Launch(config, portalAddress.PortalUrl);
            var bot = new PortalBot(config, browserWindow, repoRoot);

            if (probe)
                bot.Probe();
            else
                bot.Run();

            if (config.LeaveBrowserOpen)
            {
                Console.WriteLine("Review the SAP browser session. Press Enter to finish (Edge will remain open).");
                Console.ReadLine();
            }
            else
            {
                BrowserWindowLauncher.CloseWindow(browserWindow);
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
        Console.WriteLine("  --probe          Read credentials, open Edge, and inspect controls without running reports");
        Console.WriteLine("  --execute        Read credentials, open Edge, and execute enabled plant reports");
        Console.WriteLine("  --config <path>  Optional external JSON configuration override");
    }
}
