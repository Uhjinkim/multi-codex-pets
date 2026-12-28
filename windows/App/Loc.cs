using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace MultiCodexPets;

/// <summary>Uses the macOS app's Localizable.strings; keys are the English text.</summary>
internal static partial class Loc
{
    private static readonly Dictionary<string, string> Strings = Load();

    public static string T(string key) => Strings.GetValueOrDefault(key, key);

    public static string F(string key, params object[] arguments)
    {
        var index = 0;
        return Placeholder().Replace(T(key), match =>
            match.Value == "%%" ? "%" : Convert.ToString(arguments[index++], CultureInfo.CurrentCulture) ?? "");
    }

    private static Dictionary<string, string> Load()
    {
        Dictionary<string, string> strings = [];
        string[] files = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ko" ? ["ko.strings", "windows.ko.strings"] : ["en.strings"];
        foreach (var file in files)
        {
            using var reader = new StreamReader(typeof(Loc).Assembly.GetManifestResourceStream(file)!);
            foreach (Match entry in Entry().Matches(reader.ReadToEnd())) strings[entry.Groups[1].Value] = entry.Groups[2].Value;
        }
        return strings;
    }

    [GeneratedRegex("%[@d%]")] private static partial Regex Placeholder();
    [GeneratedRegex("^\"([^\"]+)\" = \"([^\"]*)\";", RegexOptions.Multiline)] private static partial Regex Entry();
}
