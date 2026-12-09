using System.Diagnostics;
using System.Runtime.InteropServices;

namespace SikuliAppiumPha.Bot;

internal static class CredentialFileReader
{
    public static PortalCredentials LoadFromOpenExplorer(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName) || !Path.GetFileName(fileName).Equals(fileName, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("credentialFileName must be a filename only, not a path.");

        var explorerDirectory = ExplorerFolderLocator.GetSingleOpenExplorerDirectory();
        var credentialPath = Path.Combine(explorerDirectory, fileName);

        if (!File.Exists(credentialPath))
        {
            throw new FileNotFoundException(
                $"The credential file '{fileName}' was not found in the currently open File Explorer directory: {explorerDirectory}",
                credentialPath);
        }

        // Open the exact file in Notepad so the operator can see which credential file is being used.
        // Values are read directly from disk; they are never copied to the clipboard or printed.
        var notepad = Process.Start(new ProcessStartInfo
        {
            FileName = "notepad.exe",
            UseShellExecute = true,
            Arguments = "\"" + credentialPath.Replace("\"", "\\\"") + "\""
        });

        if (notepad is null)
            throw new InvalidOperationException("Windows could not open the credential file in Notepad.");

        Thread.Sleep(500);

        var lines = File.ReadAllLines(credentialPath);
        if (lines.Length < 3)
            throw new InvalidDataException(
                $"The credential file '{fileName}' must contain at least three lines: portal URL, username, and password.");

        var portalUrl = lines[0].Trim();
        var username = lines[1].Trim();
        var password = lines[2].ToCharArray();

        if (!Uri.TryCreate(portalUrl, UriKind.Absolute, out var parsedUrl) ||
            (parsedUrl.Scheme != Uri.UriSchemeHttps && parsedUrl.Scheme != Uri.UriSchemeHttp))
        {
            Array.Clear(password, 0, password.Length);
            throw new InvalidDataException(
                $"The first line of '{fileName}' must be a valid HTTP or HTTPS portal URL.");
        }

        if (string.IsNullOrWhiteSpace(username) || password.Length == 0)
        {
            Array.Clear(password, 0, password.Length);
            throw new InvalidDataException(
                $"The second and third lines of '{fileName}' must contain a username and password.");
        }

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
        {
            throw new InvalidOperationException(
                $"Expected exactly one open File Explorer folder, but found {directories.Count}. " +
                "Open one File Explorer window directly in the folder containing the credential file, and close other Explorer windows before starting the bot.");
        }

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

internal sealed class PortalCredentials : IDisposable
{
    private char[] _password;
    private bool _disposed;

    public string PortalUrl { get; }
    public string Username { get; }
    public string CredentialPath { get; }

    public PortalCredentials(string portalUrl, string username, char[] password, string credentialPath)
    {
        PortalUrl = portalUrl;
        Username = username;
        _password = password;
        CredentialPath = credentialPath;
    }

    public string GetPasswordForLogin()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(PortalCredentials));
        return new string(_password);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        Array.Clear(_password, 0, _password.Length);
        _password = [];
        _disposed = true;
    }
}
