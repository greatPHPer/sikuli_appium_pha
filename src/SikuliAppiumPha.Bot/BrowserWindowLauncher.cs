using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace SikuliAppiumPha.Bot;

internal static class BrowserWindowLauncher
{
    private const int SwMaximize = 3;
    private const uint WmClose = 0x0010;

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    public static IntPtr Launch(BotConfig config, string portalUrl)
    {
        if (!Uri.TryCreate(portalUrl, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            throw new InvalidOperationException("The portal URL in credential-file line 1 is invalid.");

        var edgePath = ResolveEdgePath(config);
        var existingWindows = GetEdgeWindowHandles();

        Console.WriteLine("Launching Microsoft Edge directly with the SAP portal URL.");
        Console.WriteLine("No Selenium or Internet Explorer Driver session will be created.");
        Console.WriteLine("Edge will apply the IE-mode site configuration already saved on this computer.");

        var arguments = "--new-window " + QuoteArgument(portalUrl);
        using var launchedProcess = Process.Start(new ProcessStartInfo
        {
            FileName = edgePath,
            Arguments = arguments,
            UseShellExecute = true
        }) ?? throw new InvalidOperationException("Windows could not start Microsoft Edge.");

        var deadline = DateTime.UtcNow.AddSeconds(Math.Max(30, config.WaitSeconds));
        IntPtr selectedWindow = IntPtr.Zero;

        while (DateTime.UtcNow < deadline)
        {
            var newWindows = GetEdgeWindows()
                .Where(w => !existingWindows.Contains(w.Handle))
                .OrderByDescending(w => w.Title.Length)
                .ToList();

            if (newWindows.Count > 0)
            {
                selectedWindow = newWindows[0].Handle;
                if (!string.IsNullOrWhiteSpace(newWindows[0].Title))
                    break;
            }

            var foreground = GetForegroundWindow();
            if (foreground != IntPtr.Zero &&
                IsEdgeWindow(foreground) &&
                !existingWindows.Contains(foreground))
            {
                selectedWindow = foreground;
                if (!string.IsNullOrWhiteSpace(GetWindowTitle(foreground)))
                    break;
            }

            Thread.Sleep(300);
        }

        if (selectedWindow == IntPtr.Zero || !IsWindow(selectedWindow))
        {
            throw new TimeoutException(
                "Edge was launched, but its browser window could not be located. " +
                "Check that Microsoft Edge is installed and that the desktop is unlocked.");
        }

        ShowWindow(selectedWindow, SwMaximize);
        SetForegroundWindow(selectedWindow);
        Thread.Sleep(1500);

        Console.WriteLine("Edge window detected and maximized.");
        Console.WriteLine("Waiting for the SAP page to expose its Windows accessibility controls.");
        return selectedWindow;
    }

    public static string GetTitleForDiagnostic(IntPtr window) => GetWindowTitle(window);

    public static void CloseWindow(IntPtr window)
    {
        if (window != IntPtr.Zero && IsWindow(window))
            PostMessage(window, WmClose, IntPtr.Zero, IntPtr.Zero);
    }

    private static string ResolveEdgePath(BotConfig config)
    {
        if (!string.IsNullOrWhiteSpace(config.EdgeExecutablePath))
        {
            var configured = Environment.ExpandEnvironmentVariables(config.EdgeExecutablePath);
            if (File.Exists(configured))
                return configured;

            throw new FileNotFoundException("The configured Microsoft Edge executable was not found.", configured);
        }

        var candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                "Microsoft", "Edge", "Application", "msedge.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "Microsoft", "Edge", "Application", "msedge.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Microsoft", "Edge", "Application", "msedge.exe")
        };

        return candidates.FirstOrDefault(File.Exists)
            ?? throw new FileNotFoundException(
                "Could not locate msedge.exe. Set edgeExecutablePath in the optional appsettings.json.");
    }

    private static string QuoteArgument(string value)
    {
        return "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    }

    private static HashSet<IntPtr> GetEdgeWindowHandles()
    {
        return GetEdgeWindows().Select(w => w.Handle).ToHashSet();
    }

    private static List<EdgeWindow> GetEdgeWindows()
    {
        var windows = new List<EdgeWindow>();

        EnumWindows((hWnd, _) =>
        {
            if (!IsWindowVisible(hWnd))
                return true;

            var className = GetClassNameValue(hWnd);
            if (!className.Equals("Chrome_WidgetWin_1", StringComparison.OrdinalIgnoreCase))
                return true;

            GetWindowThreadProcessId(hWnd, out var processId);
            if (processId == 0)
                return true;

            try
            {
                using var process = Process.GetProcessById((int)processId);
                if (!process.ProcessName.Equals("msedge", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            catch
            {
                return true;
            }

            windows.Add(new EdgeWindow(hWnd, GetWindowTitle(hWnd)));
            return true;
        }, IntPtr.Zero);

        return windows;
    }

    private static bool IsEdgeWindow(IntPtr hWnd)
    {
        if (!IsWindow(hWnd) || !IsWindowVisible(hWnd))
            return false;

        var className = GetClassNameValue(hWnd);
        if (!className.Equals("Chrome_WidgetWin_1", StringComparison.OrdinalIgnoreCase))
            return false;

        GetWindowThreadProcessId(hWnd, out var processId);
        if (processId == 0)
            return false;

        try
        {
            using var process = Process.GetProcessById((int)processId);
            return process.ProcessName.Equals("msedge", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static string GetWindowTitle(IntPtr hWnd)
    {
        var builder = new StringBuilder(1024);
        GetWindowText(hWnd, builder, builder.Capacity);
        return builder.ToString();
    }

    private static string GetClassNameValue(IntPtr hWnd)
    {
        var builder = new StringBuilder(256);
        GetClassName(hWnd, builder, builder.Capacity);
        return builder.ToString();
    }

    private sealed class EdgeWindow
    {
        public IntPtr Handle { get; }
        public string Title { get; }

        public EdgeWindow(IntPtr handle, string title)
        {
            Handle = handle;
            Title = title;
        }
    }

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int maxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder className, int maxCount);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int command);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam);
}
