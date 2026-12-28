using System.Text.RegularExpressions;

namespace CleanSnap.Models;

internal static class MenuLabel
{
    /// <summary>
    /// Recognizes Paste by its English name, or in any language by its Ctrl+V shortcut.
    /// Chrome and Electron put the shortcut in the name; other apps report it separately.
    /// </summary>
    public static bool IsPaste(string name, string shortcut) => Regex.IsMatch(
        $"{name.Replace("&", "")} {shortcut}".Trim(),
        @"^Paste(\s+\S+\+\S+)?$|(^|\s)(Ctrl|Control|Strg)\s?\+\s?V$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
}
