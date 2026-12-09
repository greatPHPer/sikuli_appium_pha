using System.Globalization;
using System.Text.Json;

namespace SikuliAppiumPha.Bot;

internal sealed class BotConfig
{
    public string PortalUrl { get; set; } = "https://hvn.hmil.net/irj/portal";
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
    public List<PlantJob> Plants { get; set; } = [];

    public static BotConfig Load(string path)
    {
        var json = File.ReadAllText(path);
        return JsonSerializer.Deserialize<BotConfig>(json, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        }) ?? throw new InvalidOperationException("Could not read the JSON configuration.");
    }

    public DateOnly GetPlanningDate()
    {
        if (string.IsNullOrWhiteSpace(PlanningDate) ||
            PlanningDate.Equals("today", StringComparison.OrdinalIgnoreCase))
            return DateOnly.FromDateTime(DateTime.Now);

        if (!DateOnly.TryParseExact(PlanningDate, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var date))
            throw new InvalidOperationException("planningDate must be 'today' or use yyyy-MM-dd.");

        return date;
    }

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(CredentialFileName) ||
            !Path.GetFileName(CredentialFileName).Equals(CredentialFileName, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("credentialFileName must be a filename only.");

        if (!Uri.TryCreate(PortalUrl, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            throw new InvalidOperationException("portalUrl must be a valid HTTP or HTTPS URL.");

        if (string.IsNullOrWhiteSpace(Supplier))
            throw new InvalidOperationException("supplier cannot be empty.");

        if (!SelectionMode.Equals("Timely", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("This workflow is configured for the demonstrated Timely selection.");
        if (!PlantScope.Equals("Plant Wise", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("This workflow is configured for the demonstrated Plant Wise selection.");

        if (WaitSeconds < 5 || WaitSeconds > 300)
            throw new InvalidOperationException("waitSeconds must be between 5 and 300.");

        var enabled = Plants.Where(p => p.Enabled).ToList();
        if (enabled.Count == 0)
            throw new InvalidOperationException("At least one plant must be enabled.");

        foreach (var plant in enabled)
        {
            if (string.IsNullOrWhiteSpace(plant.Code) || string.IsNullOrWhiteSpace(plant.Version))
                throw new InvalidOperationException("Every enabled plant must have both a code and a version.");

            if (plant.Code.Contains("get variant", StringComparison.OrdinalIgnoreCase) ||
                plant.Version.Contains("get variant", StringComparison.OrdinalIgnoreCase))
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
