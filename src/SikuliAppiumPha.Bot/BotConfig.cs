using System.Globalization;
using System.Reflection;
using System.Web.Script.Serialization;

namespace SikuliAppiumPha.Bot;

internal sealed class BotConfig
{
    public string CredentialFileName { get; set; } = "Chennai_HMIURL_t00e13.txt";
    public string EdgeExecutablePath { get; set; } = "";
    public string IeDriverDirectory { get; set; } = "drivers";
    public string OutputDirectory { get; set; } = "%USERPROFILE%\\SapWorkDir";
    public string Supplier { get; set; } = "T00E";
    public string PlanningDate { get; set; } = "today";
    public string SelectionMode { get; set; } = "Timely";
    public string PlantScope { get; set; } = "Plant Wise";
    public bool OverwriteExisting { get; set; }
    public bool LeaveBrowserOpen { get; set; } = true;
    public int WaitSeconds { get; set; } = 35;
    public int InteractionPauseMilliseconds { get; set; } = 1000;
    public List<PlantJob> Plants { get; set; } = [];

    private const string EmbeddedDefaultsResource = "SikuliAppiumPha.Bot.DefaultAppSettings.json";

    public static BotConfig Load(string path)
    {
        string json;

        if (File.Exists(path))
        {
            json = File.ReadAllText(path);
        }
        else
        {
            using var stream = Assembly.GetExecutingAssembly()
                .GetManifestResourceStream(EmbeddedDefaultsResource);

            if (stream is null)
                throw new FileNotFoundException(
                    "The configuration file is missing and embedded defaults were not found.",
                    path);

            using var reader = new StreamReader(stream);
            json = reader.ReadToEnd();
        }

        var serializer = new JavaScriptSerializer
        {
            MaxJsonLength = 1024 * 1024
        };

        return serializer.Deserialize<BotConfig>(json)
            ?? throw new InvalidOperationException("Could not read the JSON configuration.");
    }

    public DateTime GetPlanningDate()
    {
        if (string.IsNullOrWhiteSpace(PlanningDate) ||
            PlanningDate.Equals("today", StringComparison.OrdinalIgnoreCase))
            return DateTime.Today;

        if (!DateTime.TryParseExact(PlanningDate, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var date))
            throw new InvalidOperationException("planningDate must be 'today' or use yyyy-MM-dd.");

        return date;
    }

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(CredentialFileName) ||
            !Path.GetFileName(CredentialFileName).Equals(CredentialFileName, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("credentialFileName must be a filename only, not a path.");

        if (string.IsNullOrWhiteSpace(IeDriverDirectory))
            throw new InvalidOperationException("ieDriverDirectory cannot be empty.");

        if (string.IsNullOrWhiteSpace(Supplier))
            throw new InvalidOperationException("supplier cannot be empty.");

        if (!SelectionMode.Equals("Timely", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("This workflow is configured for the demonstrated Timely selection.");
        if (!PlantScope.Equals("Plant Wise", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("This workflow is configured for the demonstrated Plant Wise selection.");

        if (WaitSeconds < 5 || WaitSeconds > 300)
            throw new InvalidOperationException("waitSeconds must be between 5 and 300.");

        if (InteractionPauseMilliseconds < 250 || InteractionPauseMilliseconds > 5000)
            throw new InvalidOperationException("interactionPauseMilliseconds must be between 250 and 5000.");

        var enabled = Plants.Where(p => p.Enabled).ToList();
        if (enabled.Count == 0)
            throw new InvalidOperationException("At least one plant must be enabled.");

        foreach (var plant in enabled)
        {
            if (string.IsNullOrWhiteSpace(plant.Code) || string.IsNullOrWhiteSpace(plant.Version))
                throw new InvalidOperationException("Every enabled plant must have both a code and a version.");

            if (plant.Code.IndexOf("get variant", StringComparison.OrdinalIgnoreCase) >= 0 ||
                plant.Version.IndexOf("get variant", StringComparison.OrdinalIgnoreCase) >= 0)
                throw new InvalidOperationException("Invalid plant configuration.");
        }

        _ = GetPlanningDate();
    }
}

internal sealed class PlantJob
{
    public string Code { get; set; } = "";
    public string Version { get; set; } = "";
    public bool Enabled { get; set; }
}
