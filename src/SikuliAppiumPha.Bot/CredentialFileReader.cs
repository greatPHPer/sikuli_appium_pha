using System.Runtime.InteropServices;

namespace SikuliAppiumPha.Bot;

internal static class CredentialFileReader
{
    public static PortalCredentials LoadFromOpenExplorer(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName) ||
            !Path.GetFileName(fileName).Equals(fileName, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("credentialFileName must be a filename only, not a path.");

        var explorerDirectory = ExplorerFolderLocator.GetSingleOpenExplorerDirectory();
        var credentialPath = Path.Combine(explorerDirectory, fileName);

        if (!File.Exists(credentialPath))
            throw new FileNotFoundException(
                $"The portal settings file '{fileName}' was not found in the currently open File Explorer directory: {explorerDirectory}",
                credentialPath);

        var lines = File.ReadAllLines(credentialPath);
        if (lines.Length < 3)
            throw new InvalidDataException(
                $"The portal settings file '{fileName}' must contain at least three lines: URL, username, and password.");

        var portalUrl = lines[0].Trim();
        var username = lines[1].Trim();
        // Do not trim the password: leading/trailing spaces can be significant.
        var password = lines[2];

        if (!Uri.TryCreate(portalUrl, UriKind.Absolute, out var parsedUrl) ||
            (parsedUrl.Scheme != Uri.UriSchemeHttps && parsedUrl.Scheme != Uri.UriSchemeHttp))
            throw new InvalidDataException($"The first line of '{fileName}' must be a valid HTTP or HTTPS portal URL.");

        if (string.IsNullOrWhiteSpace(username))
            throw new InvalidDataException($"The second line of '{fileName}' must contain the SAP username.");

        if (string.IsNullOrEmpty(password))
            throw new InvalidDataException($"The third line of '{fileName}' must contain the SAP password.");

        return new PortalCredentials(portalUrl, username, password, credentialPath);
    }
}

internal static class ExplorerFolderLocator
{
    public static string GetSingleOpenExplorerDirectory()
    {
        var shellType = Type.GetTypeFromProgID("Shell.Application");
        if (shellType is null)
            throw new InvalidOperationException("Windows Shell automation is unavailable.");

        object? shellObject = null;
        object? windowsObject = null;
        var directories = new List<string>();

        try
        {
            shellObject = Activator.CreateInstance(shellType)
                ?? throw new InvalidOperationException("Could not connect to Windows File Explorer.");

            dynamic shell = shellObject;
            windowsObject = shell.Windows();
            dynamic windows = windowsObject;
            var count = (int)windows.Count;

            for (var index = 0; index < count; index++)
            {
                object? windowObject = null;
                object? documentObject = null;
                object? folderObject = null;
                object? selfObject = null;

                try
                {
                    windowObject = windows.Item(index);
                    if (windowObject is null)
                        continue;

                    dynamic window = windowObject;
                    var fullName = Convert.ToString(window.FullName) ?? "";
                    if (!Path.GetFileName(fullName).Equals("explorer.exe", StringComparison.OrdinalIgnoreCase))
                        continue;

                    documentObject = window.Document;
                    dynamic document = documentObject;
                    folderObject = document.Folder;
                    dynamic folder = folderObject;
                    selfObject = folder.Self;
                    dynamic self = selfObject;

                    var path = Convert.ToString(self.Path) ?? "";
                    if (Directory.Exists(path))
                        directories.Add(Path.GetFullPath(path));
                }
                catch
                {
                    // Ignore shell views that are not ordinary local File Explorer folders.
                }
                finally
                {
                    ReleaseComObject(selfObject);
                    ReleaseComObject(folderObject);
                    ReleaseComObject(documentObject);
                    ReleaseComObject(windowObject);
                }
            }
        }
        catch (COMException ex)
        {
            throw new InvalidOperationException("Could not inspect the open File Explorer window.", ex);
        }
        finally
        {
            ReleaseComObject(windowsObject);
            ReleaseComObject(shellObject);
        }

        if (directories.Count != 1)
            throw new InvalidOperationException(
                $"Expected exactly one open File Explorer folder, but found {directories.Count}. " +
                "Open one File Explorer window directly in the folder containing the portal settings file, and close other Explorer windows before starting the bot.");

        return directories[0];
    }

    private static void ReleaseComObject(object? value)
    {
        if (value is not null && Marshal.IsComObject(value))
        {
            try { Marshal.ReleaseComObject(value); }
            catch (InvalidComObjectException) { }
        }
    }
}

internal sealed class PortalCredentials
{
    public string PortalUrl { get; }
    public string Username { get; }
    public string Password { get; }
    public string SettingsPath { get; }

    public PortalCredentials(string portalUrl, string username, string password, string settingsPath)
    {
        PortalUrl = portalUrl;
        Username = username;
        Password = password;
        SettingsPath = settingsPath;
    }
}
