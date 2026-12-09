using System.Text.Json;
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

            var configPath = GetOption(args, "--config")
                ?? Path.Combine(Environment.CurrentDirectory, "config", "appsettings.json");

            if (!File.Exists(configPath))
            {
                Console.Error.WriteLine($"Configuration not found: {configPath}");
                Console.Error.WriteLine("Copy config/appsettings.example.json to config/appsettings.json first.");
                return 2;
            }

            var config = BotConfig.Load(configPath);
            config.Validate();

            var enabledPlants = config.Plants.Where(p => p.Enabled).ToList();

            if (!args.Any(a => a.Equals("--execute", StringComparison.OrdinalIgnoreCase) ||
                               a.Equals("--probe", StringComparison.OrdinalIgnoreCase)))
            {
                Console.WriteLine("DRY RUN — no browser will be opened and no controls will be clicked.");
                Console.WriteLine($"Portal: {config.PortalUrl}");
                Console.WriteLine($"Supplier: {config.Supplier}");
                Console.WriteLine($"Planning date: {config.GetPlanningDate().ToString("dd.MM.yyyy", System.Globalization.CultureInfo.InvariantCulture)}");
                Console.WriteLine($"Selection: {config.SelectionMode} / {config.PlantScope}");
                Console.WriteLine($"Output directory: {Environment.ExpandEnvironmentVariables(config.OutputDirectory)}");
                Console.WriteLine();
                foreach (var plant in enabledPlants)
                    Console.WriteLine($"  {plant.Code} / version {plant.Version} -> Sub{plant.Code.ToLowerInvariant()}-Daily Requirements.xls");
                Console.WriteLine();
                Console.WriteLine("Run with --probe to inspect the logged-in page, or --execute to run the reports.");
                return 0;
            }

            var repoRoot = Directory.GetCurrentDirectory();
            IWebDriver? driver = null;

            try
            {
                driver = EdgeIeModeDriverFactory.Create(config, repoRoot);
                var bot = new PortalBot(config, driver, repoRoot);

                if (args.Any(a => a.Equals("--probe", StringComparison.OrdinalIgnoreCase)))
                    bot.Probe();
                else
                    bot.Run();

                if (config.LeaveBrowserOpen)
                {
                    Console.WriteLine("Review the completed portal session. Press Enter to close the browser and finish.");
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
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine();
            Console.Error.WriteLine("BOT STOPPED: " + ex.Message);
            Console.Error.WriteLine(ex.GetType().Name);
            return 1;
        }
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
        Console.WriteLine("  (no arguments)  Print a dry-run plan; never clicks anything");
        Console.WriteLine("  --dry-run        Print a dry-run plan");
        Console.WriteLine("  --probe          Open Edge IE mode, wait for manual login, then inspect page controls");
        Console.WriteLine("  --execute        Execute enabled plant reports");
        Console.WriteLine("  --config <path>  Use a different JSON configuration file");
    }
}
