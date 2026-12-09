namespace SikuliAppiumPha.Bot;

internal static class StringExtensions
{
    // .NET Framework 4.8 does not include string.Contains(string, StringComparison).
    public static bool Contains(this string source, string value, StringComparison comparison)
    {
        if (source == null)
            return false;

        return source.IndexOf(value, comparison) >= 0;
    }
}
