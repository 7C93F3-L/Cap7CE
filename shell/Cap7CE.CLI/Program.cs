using System.Text;
using Cap7CE.Core.Catalog;

namespace Cap7CE.CLI;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        if (args is [] or ["--help"] or ["-h"] or ["search", "--help"])
        {
            Console.WriteLine("""
                Cap7CE.CLI search "架子灯" [--drive E] [--ext png] [--limit 20] [--cursor TOKEN]
                Cap7CE.CLI mcp
                Search the current user's existing index only. Results may be stale.
                For an isolated local index, prefix the command with --catalog ABSOLUTE_DB_PATH.
                """);
            return 0;
        }
        string path;
        if (args is ["--catalog", var file, ..])
        {
            if (!Path.IsPathFullyQualified(file) || !char.IsAsciiLetter(file[0]) || file[1] != ':' || file.Contains('\0'))
                return Print(SearchReply.Invalid("Expected an absolute local Catalog path."));
            path = file;
            args = args[2..];
        }
        else
        {
            try { path = CatalogV2Database.DefaultCatalogPath(); }
            catch (InvalidOperationException) { return Print(SearchReply.Error("index_unavailable", "Local application data unavailable.")); }
        }
        var search = new IndexSearch(path);
        if (args is ["mcp"]) return await SearchServer.RunAsync(search);
        if (args is not ["search", var query, ..] || args.Length % 2 != 0)
            return Print(SearchReply.Invalid("See Cap7CE.CLI --help."));
        var options = new Dictionary<string, string>();
        for (var i = 2; i < args.Length; i += 2)
            if (args[i] is not ("--drive" or "--ext" or "--limit" or "--cursor") || !options.TryAdd(args[i], args[i + 1]))
                return Print(SearchReply.Invalid("Unknown or repeated option."));
        if (!int.TryParse(options.GetValueOrDefault("--limit", "20"), out var limit))
            return Print(SearchReply.Invalid("limit must be 1-100."));
        return Print(await search.RunAsync(new(query, options.GetValueOrDefault("--drive"),
            options.GetValueOrDefault("--ext"), limit, options.GetValueOrDefault("--cursor")), CancellationToken.None));
    }

    private static int Print(SearchReply reply)
    {
        Console.WriteLine(reply.Encode());
        return reply.ExitCode;
    }
}
