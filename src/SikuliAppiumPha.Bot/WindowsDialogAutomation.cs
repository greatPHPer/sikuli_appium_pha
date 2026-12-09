using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace SikuliAppiumPha.Bot;

internal static class WindowsDialogAutomation
{
    private const uint BmClick = 0x00F5;
    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    public static void SaveExport(string targetPath, int waitSeconds, bool allowOverwrite)
    {
        var dialog = WaitForWindowTitle("Save", TimeSpan.FromSeconds(Math.Max(10, waitSeconds)));
        if (dialog == IntPtr.Zero)
        {
            Console.WriteLine("Save As dialog was not detected.");
            Console.WriteLine("If a SAP Java security prompt is visible, review it and approve only if expected.");
            Console.WriteLine($"Complete the Save As dialog manually with this filename: {targetPath}");
            Console.WriteLine("Press Enter after saving the export.");
            Console.ReadLine();
            return;
        }

        SetForegroundWindow(dialog);
        Thread.Sleep(300);

        // In the SAP Java Save As dialog, Alt+N focuses the File Name field.
        SendKeys.SendWait("%n");
        SendKeys.SendWait("^a");
        SendKeys.SendWait(EscapeSendKeys(targetPath));
        SendKeys.SendWait("{ENTER}");

        var deadline = DateTime.UtcNow.AddSeconds(Math.Max(15, waitSeconds));
        while (DateTime.UtcNow < deadline)
        {
            var overwriteDialog = FindWindowTitle("Save File As");
            if (overwriteDialog != IntPtr.Zero)
            {
                var message = GetWindowTreeText(overwriteDialog);
                if (message.Contains("already exists", StringComparison.OrdinalIgnoreCase) ||
                    message.Contains("replace the file", StringComparison.OrdinalIgnoreCase))
                {
                    ClickChildButton(overwriteDialog, allowOverwrite ? "Yes" : "No");
                    if (!allowOverwrite)
                        throw new IOException("The target export already exists; overwrite was blocked.");
                }
            }

            if (File.Exists(targetPath) && new FileInfo(targetPath).Length > 0)
                return;

            Thread.Sleep(300);
        }

        Console.WriteLine("Automatic Save As did not verify the export.");
        Console.WriteLine($"Please confirm the file has been saved to: {targetPath}");
        Console.WriteLine("Press Enter to continue after checking the file.");
        Console.ReadLine();
    }

    public static void DismissKnownExcelPrompts()
    {
        // Dismiss only the exact warning seen in the recording, and choose No.
        var excelWarning = FindWindowWithTitleAndText("Microsoft Excel", "file format and extension");
        if (excelWarning != IntPtr.Zero)
        {
            if (ClickChildButton(excelWarning, "No"))
                Console.WriteLine("Dismissed the Excel extension warning with No.");
        }

        // The recording also showed the Office activation notice; Close only dismisses that notice.
        var activation = FindWindowTitle("Microsoft Office Activation Wizard");
        if (activation != IntPtr.Zero && ClickChildButton(activation, "Close"))
            Console.WriteLine("Closed the Office activation notice.");
    }

    private static IntPtr WaitForWindowTitle(string contains, TimeSpan timeout)
    {
        var until = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < until)
        {
            var window = FindWindowTitle(contains);
            if (window != IntPtr.Zero)
                return window;
            Thread.Sleep(250);
        }
        return IntPtr.Zero;
    }

    private static IntPtr FindWindowTitle(string contains)
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((hWnd, _) =>
        {
            if (!IsWindowVisible(hWnd))
                return true;

            var title = GetWindowTextValue(hWnd);
            if (title.Contains(contains, StringComparison.OrdinalIgnoreCase))
            {
                found = hWnd;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    private static IntPtr FindWindowWithTitleAndText(string titlePart, string textPart)
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((hWnd, _) =>
        {
            if (!IsWindowVisible(hWnd))
                return true;

            var title = GetWindowTextValue(hWnd);
            if (title.Contains(titlePart, StringComparison.OrdinalIgnoreCase) &&
                GetWindowTreeText(hWnd).Contains(textPart, StringComparison.OrdinalIgnoreCase))
            {
                found = hWnd;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    private static bool ClickChildButton(IntPtr parent, string buttonText)
    {
        IntPtr target = IntPtr.Zero;
        EnumChildWindows(parent, (hWnd, _) =>
        {
            var className = GetClassNameValue(hWnd);
            var text = GetWindowTextValue(hWnd);
            if (className.Equals("Button", StringComparison.OrdinalIgnoreCase) &&
                text.Trim().Equals(buttonText, StringComparison.OrdinalIgnoreCase))
            {
                target = hWnd;
                return false;
            }
            return true;
        }, IntPtr.Zero);

        if (target == IntPtr.Zero)
            return false;

        SendMessage(target, BmClick, IntPtr.Zero, IntPtr.Zero);
        return true;
    }

    private static string GetWindowTreeText(IntPtr parent)
    {
        var builder = new StringBuilder();
        builder.Append(GetWindowTextValue(parent)).Append(' ');

        EnumChildWindows(parent, (hWnd, _) =>
        {
            var text = GetWindowTextValue(hWnd);
            if (!string.IsNullOrWhiteSpace(text))
                builder.Append(text).Append(' ');
            return true;
        }, IntPtr.Zero);

        return builder.ToString();
    }

    private static string EscapeSendKeys(string value)
    {
        return value
            .Replace("{", "{{").Replace("}", "}}")
            .Replace("+", "{+}").Replace("^", "{^}")
            .Replace("%", "{%}").Replace("~", "{~}")
            .Replace("(", "{(}").Replace(")", "{)}");
    }

    private static string GetWindowTextValue(IntPtr hWnd)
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

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(IntPtr parent, EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int maxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder className, int maxCount);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam);
}
