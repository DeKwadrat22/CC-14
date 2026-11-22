using ResearchTreeEditor.Core;

var repoRoot = ReadOption(args, "--repo");
var root = ResearchRepositoryLocator.FindRoot(repoRoot);

var builder = WebApplication.CreateBuilder(args);
if (!args.Any(x => x.StartsWith("--urls", StringComparison.OrdinalIgnoreCase)))
    builder.WebHost.UseUrls("http://localhost:5199");

builder.Services.AddSingleton(new ResearchRepository(root));

var app = builder.Build();
app.UseStaticFiles();

var textureRoot = Path.GetFullPath(Path.Combine(root, "Resources", "Textures"));
app.MapGet("/textures/{**path}", (string path) =>
{
    var full = Path.GetFullPath(Path.Combine(textureRoot, path.Replace('/', Path.DirectorySeparatorChar)));
    if (!full.StartsWith(textureRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) &&
        !string.Equals(full, textureRoot, StringComparison.OrdinalIgnoreCase))
    {
        return Results.NotFound();
    }

    return File.Exists(full) ? Results.File(full, "image/png") : Results.NotFound();
});

app.MapGet("/api/state", (ResearchRepository repository) => Results.Json(repository.Load()));

app.MapPost("/api/validate", (ResearchRepository repository, ResearchEditorState state) =>
    Results.Json(repository.Validate(state)));

app.MapPost("/api/save", (ResearchRepository repository, SaveRequest request) =>
    Results.Json(repository.Save(request)));

app.MapFallbackToFile("index.html");

app.Run();

static string? ReadOption(string[] args, string name)
{
    for (var i = 0; i < args.Length - 1; i++)
    {
        if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
            return args[i + 1];
    }

    return null;
}
