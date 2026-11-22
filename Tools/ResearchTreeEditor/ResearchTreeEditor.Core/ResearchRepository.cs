using System.Globalization;
using System.Text.RegularExpressions;
using YamlDotNet.RepresentationModel;

namespace ResearchTreeEditor.Core;

public sealed class ResearchRepository
{
    private readonly object _ioLock = new();
    private readonly string _root;
    private readonly string _researchDir;

    public ResearchRepository(string root)
    {
        _root = Path.GetFullPath(root);
        _researchDir = Path.Combine(_root, "Resources", "Prototypes", "Research");
        if (!Directory.Exists(_researchDir))
            throw new DirectoryNotFoundException(_researchDir);
    }

    public ResearchEditorState Load()
    {
        lock (_ioLock)
            return LoadCore();
    }

    private ResearchEditorState LoadCore()
    {
        var state = new ResearchEditorState
        {
            Root = _root,
            DisplayNames = LoadDisplayNames()
        };

        var disciplinePath = Path.Combine(_researchDir, "disciplines.yml");
        if (File.Exists(disciplinePath))
            state.Disciplines = ParseDisciplines(ReadAllTextShared(disciplinePath));

        var researchFiles = Directory.EnumerateFiles(_researchDir, "*.yml")
            .Select(path => (Path: path, Category: Path.GetFileNameWithoutExtension(path)));

        var clawCommandRoot = Path.Combine(_root, "Resources", "Prototypes", "_ClawCommand");
        if (Directory.Exists(clawCommandRoot))
        {
            researchFiles = researchFiles.Concat(
                Directory.EnumerateFiles(clawCommandRoot, "*.yml", SearchOption.AllDirectories)
                    .Where(path => !string.Equals(Path.GetFileNameWithoutExtension(path), "disciplines", StringComparison.OrdinalIgnoreCase))
                    .Select(path =>
                    {
                        var name = Path.GetFileNameWithoutExtension(path);
                        var parent = Path.GetFileName(Path.GetDirectoryName(path));
                        var category = string.Equals(parent, "Research", StringComparison.OrdinalIgnoreCase)
                            ? name
                            : $"{parent}_{name}";
                        return (Path: path, Category: category);
                    }));
        }

        var seenCategories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in researchFiles
                     .OrderBy(x => x.Category, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(x => x.Path, StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileNameWithoutExtension(entry.Path);
            if (string.Equals(name, "disciplines", StringComparison.OrdinalIgnoreCase))
                continue;

            var relative = Relative(entry.Path);
            var text = ReadAllTextShared(entry.Path);
            List<TechnologyDto> techs;
            try
            {
                techs = ParseTechnologies(text, relative, entry.Category, state.DisplayNames).ToList();
            }
            catch (Exception ex)
            {
                throw new InvalidDataException($"Failed to parse research YAML: {relative}", ex);
            }
            if (techs.Count == 0)
                continue;

            var categoryId = entry.Category;
            if (!seenCategories.Add(categoryId))
                categoryId = $"{categoryId}_{seenCategories.Count}";

            state.Categories.Add(new CategoryDto
            {
                Id = categoryId,
                Name = categoryId,
                SourceFile = relative
            });

            foreach (var tech in techs)
            {
                tech.Category = categoryId;
                state.Technologies.Add(tech);
            }
        }

        state.Issues = Validate(state);
        return state;
    }

    public List<ValidationIssueDto> Validate(ResearchEditorState state)
    {
        var issues = new List<ValidationIssueDto>();
        var byId = new Dictionary<string, TechnologyDto>(StringComparer.Ordinal);

        foreach (var tech in state.Technologies)
        {
            if (string.IsNullOrWhiteSpace(tech.Id))
            {
                issues.Add(Issue("error", "Technology has no id", tech));
                continue;
            }

            if (!byId.TryAdd(tech.Id, tech))
                issues.Add(Issue("error", $"Duplicate technology id {tech.Id}", tech));

            if (string.IsNullOrWhiteSpace(tech.Discipline))
                issues.Add(Issue("error", "Technology has no discipline", tech));

            var discipline = state.Disciplines.FirstOrDefault(x => x.Id == tech.Discipline);
            if (!string.IsNullOrWhiteSpace(tech.Discipline) && discipline == null)
                issues.Add(Issue("error", $"Unknown discipline {tech.Discipline}", tech));

            if (tech.Tier < 1)
                issues.Add(Issue("error", $"Technology has invalid tier {tech.Tier}", tech));
            else if (tech.Tier > 1 && discipline != null && !discipline.TierPrerequisites.ContainsKey(tech.Tier.ToString(CultureInfo.InvariantCulture)))
                issues.Add(Issue("error", $"Discipline {tech.Discipline} has no tier {tech.Tier} prerequisite", tech));

            if (!state.DisplayNames.ContainsKey(tech.Name))
                issues.Add(Issue("warning", $"Missing locale {tech.Name}", tech));

            foreach (var prerequisite in tech.Prerequisites)
            {
                if (string.Equals(prerequisite, tech.Id, StringComparison.Ordinal))
                    issues.Add(Issue("error", $"Technology {tech.Id} requires itself", tech));
            }
        }

        foreach (var tech in state.Technologies)
        {
            foreach (var prerequisite in tech.Prerequisites)
            {
                if (!byId.TryGetValue(prerequisite, out var other))
                {
                    issues.Add(Issue("error", $"Missing prerequisite {prerequisite}", tech));
                    continue;
                }

                if (other.Tier > tech.Tier)
                    issues.Add(Issue("warning", $"Prerequisite {prerequisite} has higher tier than {tech.Id}", tech));

                if (!string.IsNullOrWhiteSpace(other.Discipline) &&
                    !string.IsNullOrWhiteSpace(tech.Discipline) &&
                    other.Discipline != tech.Discipline)
                {
                    issues.Add(Issue("warning", $"Prerequisite {prerequisite} belongs to discipline {other.Discipline}", tech));
                }
            }
        }

        var colors = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var tech in state.Technologies)
            Visit(tech.Id, byId, colors, issues, new HashSet<string>(StringComparer.Ordinal));

        return issues;
    }

    public SaveResult Save(SaveRequest request)
    {
        lock (_ioLock)
            return SaveCore(request);
    }

    private SaveResult SaveCore(SaveRequest request)
    {
        var result = new SaveResult();
        var current = LoadCore();
        current.Technologies = request.Technologies;

        result.Issues = Validate(current);
        if (result.Issues.Any(x => x.Severity == "error"))
            return result;

        var groups = request.Technologies
            .GroupBy(x => x.SourceFile, StringComparer.OrdinalIgnoreCase)
            .Where(x => !string.IsNullOrWhiteSpace(x.Key));

        foreach (var group in groups)
        {
            var path = ResolveRelative(group.Key);
            if (!File.Exists(path))
            {
                result.Issues.Add(new ValidationIssueDto
                {
                    Severity = "error",
                    Message = $"Source file not found: {group.Key}"
                });
                continue;
            }

            try
            {
                var originalLines = ReadAllLinesShared(path);
                var lines = new List<string>(originalLines);
                PatchLines(lines, group.ToList());
                if (!lines.SequenceEqual(originalLines))
                {
                    WriteAllLinesShared(path, lines);
                    result.ChangedFiles.Add(group.Key);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                result.Issues.Add(new ValidationIssueDto
                {
                    Severity = "error",
                    Message = $"Could not update {group.Key}: {ex.Message}",
                    SourceFile = group.Key
                });
            }
        }

        result.Saved = result.Issues.All(x => x.Severity != "error");
        return result;
    }

    private string Relative(string path) => Path.GetRelativePath(_root, path).Replace('\\', '/');

    private string ResolveRelative(string relative) =>
        Path.GetFullPath(Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar)));

    private static string ReadAllTextShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static List<string> ReadAllLinesShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        var lines = new List<string>();
        while (reader.ReadLine() is { } line)
            lines.Add(line);

        return lines;
    }

    private static IEnumerable<string> ReadLinesShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line)
            yield return line;
    }

    private static void WriteAllLinesShared(string path, IReadOnlyList<string> lines)
    {
        const int maxAttempts = 10;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                using var writer = new StreamWriter(stream);
                foreach (var line in lines)
                    writer.WriteLine(line);

                return;
            }
            catch (IOException) when (attempt < maxAttempts)
            {
                Thread.Sleep(Math.Min(500, 100 * attempt));
            }
        }
    }

    private Dictionary<string, string> LoadDisplayNames()
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var localeRoot = Path.Combine(_root, "Resources", "Locale", "en-US");
        if (!Directory.Exists(localeRoot))
            return result;

        foreach (var path in Directory.EnumerateFiles(localeRoot, "*.ftl", SearchOption.AllDirectories))
        {
            foreach (var line in ReadLinesShared(path))
            {
                if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith('#'))
                    continue;

                var equals = line.IndexOf('=');
                if (equals <= 0)
                    continue;

                var key = line[..equals].Trim();
                var value = line[(equals + 1)..].Trim();
                if (!string.IsNullOrWhiteSpace(key))
                    result.TryAdd(key, value);
            }
        }

        return result;
    }

    private static List<DisciplineDto> ParseDisciplines(string text)
    {
        var result = new List<DisciplineDto>();
        foreach (var mapping in ParseRootMappings(text, "techDiscipline"))
        {
            var icon = GetNode(mapping, "icon") as YamlMappingNode;
            var discipline = new DisciplineDto
            {
                Id = GetScalar(mapping, "id") ?? string.Empty,
                Name = GetScalar(mapping, "name") ?? string.Empty,
                Color = GetScalar(mapping, "color") ?? "#ffffff",
                UiName = GetScalar(mapping, "uiName") ?? string.Empty,
                IconSprite = icon == null ? string.Empty : GetScalar(icon, "sprite") ?? string.Empty,
                IconState = icon == null ? string.Empty : GetScalar(icon, "state") ?? string.Empty
            };

            var tiers = GetNode(mapping, "tierPrerequisites") as YamlMappingNode;
            if (tiers != null)
            {
                foreach (var pair in tiers.Children)
                {
                    if (pair.Key is not YamlScalarNode key || pair.Value is not YamlScalarNode value)
                        continue;

                    if (double.TryParse(value.Value, NumberStyles.Any, CultureInfo.InvariantCulture, out var number))
                        discipline.TierPrerequisites[key.Value ?? string.Empty] = number;
                }
            }

            result.Add(discipline);
        }

        return result;
    }

    private static List<TechnologyDto> ParseTechnologies(
        string text,
        string sourceFile,
        string category,
        IReadOnlyDictionary<string, string> displayNames)
    {
        var result = new List<TechnologyDto>();
        var lines = text.Split('\n');

        foreach (var mapping in ParseRootMappings(text, "technology"))
        {
            var id = GetScalar(mapping, "id") ?? string.Empty;
            var name = GetScalar(mapping, "name") ?? string.Empty;
            var (x, y) = ParsePosition(GetScalar(mapping, "position"));
            var icon = GetNode(mapping, "icon") as YamlMappingNode;

            var tech = new TechnologyDto
            {
                Id = id,
                Name = name,
                DisplayName = displayNames.TryGetValue(name, out var display) ? display : name,
                SourceFile = sourceFile,
                Line = FindIdLine(lines, id),
                Category = category,
                Discipline = GetScalar(mapping, "discipline") ?? string.Empty,
                Tier = ParseInt(GetScalar(mapping, "tier")),
                Cost = ParseInt(GetScalar(mapping, "cost")),
                Hidden = bool.TryParse(GetScalar(mapping, "hidden"), out var hidden) && hidden,
                X = x,
                Y = y,
                Placed = true,
                UsedInTree = IsPlaced(mapping),
                Prerequisites = ParseSequence(mapping, "technologyPrerequisites"),
                RecipeUnlocks = ParseSequence(mapping, "recipeUnlocks"),
                LineConnectSides = ParseMapping(mapping, "lineConnectSides"),
                LineColor = GetScalar(mapping, "lineColor") ?? string.Empty,
                IconSprite = icon == null ? string.Empty : GetScalar(icon, "sprite") ?? string.Empty,
                IconState = icon == null ? string.Empty : GetScalar(icon, "state") ?? string.Empty
            };

            result.Add(tech);
        }

        return result;
    }

    private static IEnumerable<YamlMappingNode> ParseRootMappings(string text, string type)
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(text));
        if (stream.Documents.Count == 0 || stream.Documents[0].RootNode is not YamlSequenceNode sequence)
            yield break;

        foreach (var node in sequence.Children)
        {
            if (node is not YamlMappingNode mapping)
                continue;

            if (string.Equals(GetScalar(mapping, "type"), type, StringComparison.Ordinal))
                yield return mapping;
        }
    }

    private static YamlNode? GetNode(YamlMappingNode mapping, string key)
    {
        foreach (var pair in mapping.Children)
        {
            if (pair.Key is YamlScalarNode scalar && string.Equals(scalar.Value, key, StringComparison.Ordinal))
                return pair.Value;
        }

        return null;
    }

    private static string? GetScalar(YamlMappingNode? mapping, string key)
    {
        if (mapping == null)
            return null;

        return GetNode(mapping, key) is YamlScalarNode scalar ? scalar.Value : null;
    }

    private static List<string> ParseSequence(YamlMappingNode mapping, string key)
    {
        var result = new List<string>();
        if (GetNode(mapping, key) is not YamlSequenceNode sequence)
            return result;

        foreach (var node in sequence.Children)
        {
            if (node is YamlScalarNode scalar && !string.IsNullOrWhiteSpace(scalar.Value))
                result.Add(scalar.Value!);
        }

        return result;
    }

    private static Dictionary<string, string> ParseMapping(YamlMappingNode mapping, string key)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (GetNode(mapping, key) is not YamlMappingNode node)
            return result;

        foreach (var pair in node.Children)
        {
            if (pair.Key is YamlScalarNode keyNode && pair.Value is YamlScalarNode valueNode)
                result[keyNode.Value ?? string.Empty] = valueNode.Value ?? string.Empty;
        }

        return result;
    }

    private static (int X, int Y) ParsePosition(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return (0, 0);

        var comma = value.IndexOf(',');
        if (comma < 0)
            return (0, 0);

        var x = int.TryParse(value[..comma].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedX) ? parsedX : 0;
        var y = int.TryParse(value[(comma + 1)..].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedY) ? parsedY : 0;
        return (x, y);
    }

    private static bool IsPlaced(YamlMappingNode mapping) => GetNode(mapping, "position") != null;

    private static int ParseInt(string? value) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result) ? result : 0;

    private static int FindIdLine(IReadOnlyList<string> lines, string id)
    {
        var regex = new Regex(@"^\s*id:\s*" + Regex.Escape(id) + @"\s*(?:#.*)?$");
        for (var i = 0; i < lines.Count; i++)
        {
            if (regex.IsMatch(lines[i]))
                return i + 1;
        }

        return 0;
    }

    private static ValidationIssueDto Issue(string severity, string message, TechnologyDto tech) => new()
    {
        Severity = severity,
        Message = message,
        TechId = tech.Id,
        SourceFile = tech.SourceFile
    };

    private static void Visit(
        string id,
        IReadOnlyDictionary<string, TechnologyDto> byId,
        Dictionary<string, int> colors,
        List<ValidationIssueDto> issues,
        HashSet<string> path)
    {
        if (colors.TryGetValue(id, out var state))
        {
            if (state == 1 && path.Contains(id))
            {
                var tech = byId[id];
                issues.Add(Issue("error", $"Dependency cycle through {id}", tech));
            }

            return;
        }

        if (!byId.TryGetValue(id, out var current))
            return;

        colors[id] = 1;
        path.Add(id);
        foreach (var prerequisite in current.Prerequisites)
            Visit(prerequisite, byId, colors, issues, path);

        path.Remove(id);
        colors[id] = 2;
    }

    private static void PatchLines(List<string> lines, List<TechnologyDto> technologies)
    {
        var starts = new List<int>();
        for (var i = 0; i < lines.Count; i++)
        {
            if (Regex.IsMatch(lines[i], @"^\s*-\s*type:\s*technology(?:\s+#.*)?\s*$"))
                starts.Add(i);
        }

        var blocks = new Dictionary<string, (int Start, int End)>(StringComparer.Ordinal);
        for (var i = 0; i < starts.Count; i++)
        {
            var start = starts[i];
            var end = i + 1 < starts.Count ? starts[i + 1] : lines.Count;
            var id = string.Empty;
            for (var line = start + 1; line < end; line++)
            {
                var match = Regex.Match(lines[line], @"^\s*id:\s*(\S+)\s*$");
                if (!match.Success)
                    continue;

                id = match.Groups[1].Value;
                break;
            }

            if (!string.IsNullOrWhiteSpace(id))
                blocks[id] = (start, end);
        }

        foreach (var tech in technologies.OrderByDescending(x => blocks.TryGetValue(x.Id, out var block) ? block.Start : -1))
        {
            if (!blocks.TryGetValue(tech.Id, out var block))
                continue;

            var fieldIndent = LeadingSpaces(lines[block.Start]) + 2;
            var end = FindBlockEnd(lines, block.Start);
            ReplaceScalar(lines, block.Start, end, "tier", tech.Tier.ToString(CultureInfo.InvariantCulture), fieldIndent);

            end = FindBlockEnd(lines, block.Start);
            ReplaceScalar(lines, block.Start, end, "cost", tech.Cost.ToString(CultureInfo.InvariantCulture), fieldIndent);

            end = FindBlockEnd(lines, block.Start);
            ReplaceScalar(lines, block.Start, end, "position", $"{tech.X},{tech.Y}", fieldIndent);

            end = FindBlockEnd(lines, block.Start);
            if (tech.Prerequisites.Count == 0)
                ReplaceScalar(lines, block.Start, end, "technologyPrerequisites", "[]", fieldIndent);
            else
                ReplaceSequence(lines, block.Start, end, "technologyPrerequisites", tech.Prerequisites, fieldIndent);

            end = FindBlockEnd(lines, block.Start);
            if (!string.IsNullOrWhiteSpace(tech.LineColor))
                ReplaceScalar(lines, block.Start, end, "lineColor", tech.LineColor.Trim(), fieldIndent);

            end = FindBlockEnd(lines, block.Start);
            if (tech.LineConnectSides.Count == 0)
                ReplaceMapping(lines, block.Start, end, "lineConnectSides", "{}", fieldIndent, false);
            else
                ReplaceMapping(lines, block.Start, end, "lineConnectSides", tech.LineConnectSides, fieldIndent, true);
        }
    }

    private static int LeadingSpaces(string line)
    {
        var count = 0;
        while (count < line.Length && line[count] == ' ')
            count++;

        return count;
    }

    private static int FindBlockEnd(IReadOnlyList<string> lines, int start)
    {
        for (var i = start + 1; i < lines.Count; i++)
        {
            if (Regex.IsMatch(lines[i], @"^\s*-\s*type:\s*technology(?:\s+#.*)?\s*$"))
                return i;
        }

        return lines.Count;
    }

    private static int FindField(IReadOnlyList<string> lines, int start, int end, string key)
    {
        var regex = new Regex(@"^\s*" + Regex.Escape(key) + @":\s*");
        for (var i = start + 1; i < end; i++)
        {
            if (regex.IsMatch(lines[i]))
                return i;
        }

        return -1;
    }

    private static void ReplaceScalar(
        List<string> lines,
        int start,
        int end,
        string key,
        string value,
        int insertIndent)
    {
        var index = FindField(lines, start, end, key);
        if (index >= 0)
        {
            var fieldIndent = LeadingSpaces(lines[index]);
            lines[index] = new string(' ', fieldIndent) + key + ": " + value;
            var last = index + 1;
            while (last < end)
            {
                var line = lines[last];
                if (string.IsNullOrWhiteSpace(line))
                {
                    last++;
                    continue;
                }

                var indent = LeadingSpaces(line);
                var trimmed = line.TrimStart();
                if (indent > fieldIndent)
                {
                    last++;
                    continue;
                }

                if (indent == fieldIndent && trimmed.StartsWith('-') && !Regex.IsMatch(line, @"^\s*-\s*type:\s*technology(?:\s+#.*)?\s*$"))
                {
                    last++;
                    continue;
                }

                break;
            }

            if (last > index + 1)
                lines.RemoveRange(index + 1, last - index - 1);
            return;
        }

        lines.Insert(FindBlockInsertIndex(lines, end), new string(' ', insertIndent) + key + ": " + value);
    }

    private static int FindBlockInsertIndex(IReadOnlyList<string> lines, int end)
    {
        var index = end;
        while (index > 0 && string.IsNullOrWhiteSpace(lines[index - 1]))
            index--;

        return index;
    }

    private static void ReplaceSequence(
        List<string> lines,
        int start,
        int end,
        string key,
        IReadOnlyList<string> values,
        int insertIndent)
    {
        var replacement = new List<string> { new string(' ', insertIndent) + key + ":" };
        replacement.AddRange(values.Select(x => new string(' ', insertIndent + 2) + "- " + x));

        var index = FindField(lines, start, end, key);
        if (index < 0)
        {
            lines.InsertRange(FindBlockInsertIndex(lines, end), replacement);
            return;
        }

        var fieldIndent = LeadingSpaces(lines[index]);
        var last = index + 1;
        while (last < end && LeadingSpaces(lines[last]) > fieldIndent && lines[last].TrimStart().StartsWith('-'))
            last++;

        replacement[0] = new string(' ', fieldIndent) + key + ":";
        lines.RemoveRange(index, last - index);
        lines.InsertRange(index, replacement);
    }

    private static void ReplaceMapping(
        List<string> lines,
        int start,
        int end,
        string key,
        string inlineValue,
        int insertIndent,
        bool existsInRequest)
    {
        var index = FindField(lines, start, end, key);
        if (index < 0)
        {
            if (existsInRequest)
                lines.Insert(FindBlockInsertIndex(lines, end), new string(' ', insertIndent) + key + ": " + inlineValue);

            return;
        }

        lines[index] = new string(' ', LeadingSpaces(lines[index])) + key + ": " + inlineValue;
        var fieldIndent = LeadingSpaces(lines[index]);
        var last = index + 1;
        while (last < end && LeadingSpaces(lines[last]) > fieldIndent && !string.IsNullOrWhiteSpace(lines[last]))
            last++;

        if (last > index + 1)
            lines.RemoveRange(index + 1, last - index - 1);
    }

    private static void ReplaceMapping(
        List<string> lines,
        int start,
        int end,
        string key,
        IReadOnlyDictionary<string, string> values,
        int insertIndent,
        bool unused)
    {
        var replacement = new List<string> { new string(' ', insertIndent) + key + ":" };
        replacement.AddRange(values.Select(pair => new string(' ', insertIndent + 2) + pair.Key + ": " + pair.Value));

        var index = FindField(lines, start, end, key);
        if (index < 0)
        {
            lines.InsertRange(FindBlockInsertIndex(lines, end), replacement);
            return;
        }

        var fieldIndent = LeadingSpaces(lines[index]);
        var last = index + 1;
        while (last < end && LeadingSpaces(lines[last]) > fieldIndent && !string.IsNullOrWhiteSpace(lines[last]))
            last++;

        replacement[0] = new string(' ', fieldIndent) + key + ":";
        lines.RemoveRange(index, last - index);
        lines.InsertRange(index, replacement);
    }
}
