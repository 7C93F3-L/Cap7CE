using System.Reflection;

namespace Cap7CE.CLI;

internal static class CliHelp
{
    public static int PrintVersion()
    {
        Console.WriteLine(typeof(CliHelp).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion);
        return 0;
    }

    private static string GuidePath()
    {
        // Installed app\cli, portable cli, or standalone directory.
        var folder = AppContext.BaseDirectory;
        var parent = Path.GetFullPath("..", folder);
        if (File.Exists(Path.Combine(parent, "cap7ce-native.json")))
            folder = File.Exists(Path.Combine(parent, "Cap7CE.exe")) ? Path.GetFullPath("..", parent) : parent;
        var guide = Path.Combine(folder, "CLI_MCP.md");
        return File.Exists(guide) ? guide : "CLI_MCP.md";
    }

    public static int PrintUsage()
    {
        Console.WriteLine($"""
            Cap7CE.CLI search [QUERY] [--under "E:\Photos"] [--drive E] [--ext png]
                [--limit 20 [--cursor TOKEN] | --batch 1..10000]
            Omit QUERY only with --under. Batch returns all matches or fails (8 MiB maximum).
            Cap7CE.CLI mcp
            Cap7CE.CLI --version
            Guide: {GuidePath()}
            Search the current user's existing index only. Results may be stale.
            For an isolated local index, prefix the command with --catalog ABSOLUTE_DB_PATH.
            """);
        return 0;
    }
}
