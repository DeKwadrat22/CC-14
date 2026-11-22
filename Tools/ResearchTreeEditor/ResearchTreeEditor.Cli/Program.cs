using System.Text.Json;
using ResearchTreeEditor.Core;

var root = ResearchRepositoryLocator.FindRoot(ReadOption(args, "--repo"));
var repository = new ResearchRepository(root);
var command = args.FirstOrDefault(x => !x.StartsWith("--", StringComparison.Ordinal));

switch (command)
{
    case "dump":
        Console.WriteLine(JsonSerializer.Serialize(repository.Load(), new JsonSerializerOptions { WriteIndented = true }));
        return 0;

    case "validate":
        var issues = repository.Load().Issues;
        foreach (var issue in issues)
            Console.WriteLine($"{issue.Severity}: {issue.Message} [{issue.TechId}]");

        return issues.Any(x => x.Severity == "error") ? 1 : 0;

    default:
        Console.WriteLine("Usage: ResearchTreeEditor.Cli <dump|validate> [--repo path]");
        return 2;
}

static string? ReadOption(string[] args, string name)
{
    for (var i = 0; i < args.Length - 1; i++)
    {
        if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
            return args[i + 1];
    }

    return null;
}
