namespace ResearchTreeEditor.Core;

public sealed class ResearchEditorState
{
    public string Root { get; set; } = string.Empty;
    public List<DisciplineDto> Disciplines { get; set; } = [];
    public List<CategoryDto> Categories { get; set; } = [];
    public List<TechnologyDto> Technologies { get; set; } = [];
    public Dictionary<string, string> DisplayNames { get; set; } = new();
    public List<ValidationIssueDto> Issues { get; set; } = [];
}

public sealed class DisciplineDto
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Color { get; set; } = "#ffffff";
    public string IconSprite { get; set; } = string.Empty;
    public string IconState { get; set; } = string.Empty;
    public string UiName { get; set; } = string.Empty;
    public Dictionary<string, double> TierPrerequisites { get; set; } = new();
}

public sealed class CategoryDto
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string SourceFile { get; set; } = string.Empty;
}

public sealed class TechnologyDto
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string SourceFile { get; set; } = string.Empty;
    public int Line { get; set; }
    public string Category { get; set; } = string.Empty;
    public string Discipline { get; set; } = string.Empty;
    public int Tier { get; set; }
    public int Cost { get; set; }
    public bool Hidden { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public bool Placed { get; set; }
    public bool UsedInTree { get; set; }
    public List<string> Prerequisites { get; set; } = [];
    public List<string> RecipeUnlocks { get; set; } = [];
    public Dictionary<string, string> LineConnectSides { get; set; } = new();
    public string LineColor { get; set; } = string.Empty;
    public string IconSprite { get; set; } = string.Empty;
    public string IconState { get; set; } = string.Empty;
}

public sealed class ValidationIssueDto
{
    public string Severity { get; set; } = "error";
    public string Message { get; set; } = string.Empty;
    public string TechId { get; set; } = string.Empty;
    public string SourceFile { get; set; } = string.Empty;
}

public sealed class SaveRequest
{
    public List<TechnologyDto> Technologies { get; set; } = [];
}

public sealed class SaveResult
{
    public bool Saved { get; set; }
    public List<ValidationIssueDto> Issues { get; set; } = [];
    public List<string> ChangedFiles { get; set; } = [];
}
