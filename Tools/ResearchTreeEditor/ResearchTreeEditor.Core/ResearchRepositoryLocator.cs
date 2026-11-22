namespace ResearchTreeEditor.Core;

public static class ResearchRepositoryLocator
{
    public static string FindRoot(string? explicitRoot = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitRoot))
        {
            var full = Path.GetFullPath(explicitRoot);
            if (Directory.Exists(Path.Combine(full, "Resources", "Prototypes", "Research")))
                return full;

            throw new DirectoryNotFoundException($"Research prototypes not found under {full}");
        }

        var env = Environment.GetEnvironmentVariable("CC14_ROOT");
        if (!string.IsNullOrWhiteSpace(env))
        {
            var full = Path.GetFullPath(env);
            if (Directory.Exists(Path.Combine(full, "Resources", "Prototypes", "Research")))
                return full;
        }

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "Resources", "Prototypes", "Research")))
                return dir.FullName;

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repo root containing Resources/Prototypes/Research");
    }
}
