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
        var saveDialog = WaitForSaveDialog(TimeSpan.FromSeconds(Math.Max(10, waitSeconds)));
        if (saveDialog == IntPtr.Zero)
        {
            Console.WriteLine("The SAP Save In / File Name dialog was not detected automatically.");
            Console.WriteLine($"Please save the workbook into: {Path.GetDirectoryName(targetPath)}");
            Console.WriteLine($"Use this exact filename: {Path.GetFileName(targetPath)}");
            Console.WriteLine("Press Enter after saving the export.");
            Console.ReadLine();
            return;
        }

        SetForegroundWindow(saveDialog);
        Thread.Sleep(350);

        var dialogText = GetWindowTreeText(saveDialog);
        var expectedFolder = Path.GetFileName(Path.GetDirectoryName(targetPath)?.TrimEnd(Path.DirectorySeparatorChar) ?? "");
        if (!string.IsNullOrWhiteSpace(expectedFolder) &&
            !dialogText.Contains(expectedFolder, StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine("The Save In folder does not appear to match the configured output folder.");
            Console.WriteLine($"Expected folder: {Path.GetDirectoryName(targetPath)}");
            Console.WriteLine("Navigate to that folder in the file chooser, enter the filename below, and save:");
            Console.WriteLine(Path.GetFileName(targetPath));
            Console.WriteLine("Press Enter only after the file is saved.");
            Console.ReadLine();
            return;
        }

        // This is the Java/SAP Save In dialog shown in the recording.
        // Alt+N focuses the File Name field; only the filename is entered because
        // the dialog's current folder is verified separately above.
        SendKeys.SendWait("%n");
        SendKeys.SendWait("^a");
        SendKeys.SendWait(EscapeSendKeys(Path.GetFileName(targetPath)));
        SendKeys.SendWait("{ENTER}");

        var deadline = DateTime.UtcNow.AddSeconds(Math.Max(15, waitSeconds));
        while (DateTime.UtcNow < deadline)
        {
            var overwrite = FindOverwriteConfirmation();
            if (overwrite != IntPtr.Zero)
            {
                if (allowOverwrite)
                {
                    if (!ClickChildButton(overwrite, "Yes"))
                        throw new IOException("The overwrite confirmation was detected, but its Yes button could not be selected.");
                    Console.WriteLine("Confirmed replacement after creating a backup of the old export.");
                }
                else
                {
                    ClickChildButton(overwrite, "No");
                    throw new IOException("SAP asked to replace an existing export. The bot selected No to preserve the existing file.");
                }
            }

            if (File.Exists(targetPath) && new FileInfo(targetPath).Length > 0)
                return;

            Thread.Sleep(300);
        }

        Console.WriteLine("The export file was not verified automatically.");
        Console.WriteLine($"Please check: {targetPath}");
        Console.WriteLine("Press Enter only after confirming the file exists and is complete.");
        Console.ReadLine();
    }

    public static void DismissKnownExcelPrompts()
    {
        // Wait briefly for the exact file-format warning shown after opening the exported workbook.
        var warningDeadline = DateTime.UtcNow.AddSeconds(8);
        while (DateTime.UtcNow < warningDeadline)
        {
            var excelWarning = FindWindowWithTitleAndText("Microsoft Excel", "file format and extension");
            if (excelWarning != IntPtr.Zero)
            {
                if (ClickChildButton(excelWarning, "No"))
                    Console.WriteLine("Dismissed the Excel extension warning with No.");
                break;
            }

            Thread.Sleep(250);
        }

        // Close only the Office activation notice visible in the recording; do not alter activation settings.
        var activation = FindWindowTitle("Microsoft Office Activation Wizard");
        if (activation != IntPtr.Zero && ClickChildButton(activation, "Close"))
            Console.WriteLine("Closed the Office activation notice.");
    }

    private static IntPtr WaitForSaveDialog(TimeSpan timeout)
    {
        var until = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < until)
        {
            var dialog = FindSaveDialog();
            if (dialog != IntPtr.Zero)
                return dialog;
            Thread.Sleep(250);
        }
        return IntPtr.Zero;
    }

    private static IntPtr FindSaveDialog()
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((hWnd, _) =>
        {
            if (!IsWindowVisible(hWnd))
                return true;

            var text = GetWindowTreeText(hWnd);
            var hasSaveIn = text.Contains("Save In:", StringComparison.OrdinalIgnoreCase) ||
                            text.Contains("Save in:", StringComparison.OrdinalIgnoreCase);
            var hasFileName = text.Contains("File Name:", StringComparison.OrdinalIgnoreCase) ||
                              text.Contains("File name:", StringComparison.OrdinalIgnoreCase);
            var hasSaveButton = HasChildButton(hWnd, "Save");

            if (hasSaveIn && hasFileName && hasSaveButton)
            {
                found = hWnd;
                return false;
            }

            return true;
        }, IntPtr.Zero);

        return found;
    }

    private static IntPtr FindOverwriteConfirmation()
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((hWnd, _) =>
        {
            if (!IsWindowVisible(hWnd))
                return true;

            var text = GetWindowTreeText(hWnd);
            if (text.Contains("already exists", StringComparison.OrdinalIgnoreCase) &&
                text.Contains("replace the file", StringComparison.OrdinalIgnoreCase) &&
                HasChildButton(hWnd, "Yes") &&
                HasChildButton(hWnd, "No"))
            {
                found = hWnd;
                return false;
            }

            return true;
        }, IntPtr.Zero);
        return found;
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

    private static bool HasChildButton(IntPtr parent, string buttonText)
    {
        var found = false;
        EnumChildWindows(parent, (hWnd, _) =>
        {
            var className = GetClassNameValue(hWnd);
            var text = GetWindowTextValue(hWnd);
            if (className.Equals("Button", StringComparison.OrdinalIgnoreCase) &&
                text.Trim().Equals(buttonText, StringComparison.OrdinalIgnoreCase))
            {
                found = true;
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

        SetForegroundWindow(parent);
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
