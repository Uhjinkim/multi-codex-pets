using System.Diagnostics;
using System.IO;
using System.Xml.Linq;
using Microsoft.Win32;
using MultiCodexPets.Core;

namespace MultiCodexPets;

/// <summary>Locates the installed agent apps, including Microsoft Store packages.</summary>
internal static class AgentApps
{
    private const string CodexPackage = "OpenAI.Codex", CodexPublisher = "2p2nqsd0c76g0";
    private const string ClaudePackage = "Claude", ClaudePublisher = "pzs8sxrjxfjjc";
    private static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    private static readonly string[] ProgramFolders =
        [Path.Combine(Local, "Programs"), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)];

    /// <summary>The folder that contains the Codex app, or null.</summary>
    public static string? CodexFolder() =>
        Environment.GetEnvironmentVariable("CODEX_APP_PATH") is { } path && !string.IsNullOrWhiteSpace(path) ? path.Trim()
            : Package(CodexPackage, CodexPublisher);

    public static string? OrcaCli(IEnumerable<ProcessEntry> processes)
    {
        var running = processes.Select(process => process.Path)
            .Where(path => Path.IsPathRooted(path) && Path.GetFileName(path).Equals("Orca.exe", StringComparison.OrdinalIgnoreCase))
            .Select(path => Path.Combine(Path.GetDirectoryName(path)!, "resources", "bin", "orca.exe"));
        return new[] { Environment.GetEnvironmentVariable("ORCA_CLI_COMMAND") ?? "" }.Concat(running)
            .Concat(ProgramFolders.Select(folder => Path.Combine(folder, "Orca", "resources", "bin", "orca.exe")))
            .FirstOrDefault(path => Path.IsPathRooted(path) && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(path));
    }

    public static bool Open(AgentKind kind) => kind switch
    {
        AgentKind.Codex => OpenPackage(CodexPackage, CodexPublisher),
        AgentKind.Claude => OpenPackage(ClaudePackage, ClaudePublisher)
            || OpenFirst([Path.Combine(Local, "AnthropicClaude", "claude.exe")]),
        AgentKind.Orca => OpenFirst(ProgramFolders.Select(folder => Path.Combine(folder, "Orca", "Orca.exe"))),
        _ => OpenFirst(ProgramFolders.SelectMany(folder => new[] { "Antigravity", "Antigravity IDE" }
            .Select(name => Path.Combine(folder, name, name + ".exe")))),
    };

    /// <summary>Opens a folder, web page, or settings page with its default app.</summary>
    public static bool OpenShell(string target)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            return true;
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or IOException) { return false; }
    }

    private static bool OpenFirst(IEnumerable<string> paths) => paths.FirstOrDefault(File.Exists) is { } path && OpenShell(path);

    private static bool OpenPackage(string name, string publisher)
    {
        if (Package(name, publisher) is not { } folder) return false;
        try
        {
            var id = XDocument.Load(Path.Combine(folder, "AppxManifest.xml")).Descendants()
                .FirstOrDefault(element => element.Name.LocalName == "Application")?.Attribute("Id")?.Value;
            return id is not null && OpenShell($@"shell:AppsFolder\{name}_{publisher}!{id}");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Xml.XmlException) { return false; }
    }

    /// <summary>Full names look like Name_Version_Architecture_Resource_Publisher.</summary>
    private static string? Package(string name, string publisher)
    {
        using var packages = Registry.CurrentUser.OpenSubKey(
            @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages");
        return packages?.GetSubKeyNames().Select(full => (Full: full, Parts: full.Split('_')))
            .Where(package => package.Parts.Length == 5 && package.Parts[0] == name && package.Parts[4] == publisher)
            .OrderByDescending(package => Version.TryParse(package.Parts[1], out var version) ? version : new())
            .Select(package =>
            {
                using var key = packages.OpenSubKey(package.Full);
                return key?.GetValue("PackageRootFolder") as string;
            }).FirstOrDefault(Directory.Exists);
    }
}
