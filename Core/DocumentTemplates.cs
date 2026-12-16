using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Assistant;

public record TemplateGroup(string Scope, string Directory, DocumentTemplate[] Items, bool Invalid = false);

public record DocumentTemplate(string Name, string File, string Template, string Instructions = "",
    bool SourceDefault = false, string Text = "", string Scope = "", string[]? Extensions = null)
{
    public DocumentTemplate Expand(string project, string projects, string files, int count) =>
        this with { Text = Regex.Replace(Text, @"\{\{(\w+)\}\}", m => m.Groups[1].Value switch
        {
            "project" => project, "projects" => projects, "files" => files,
            "count" => count.ToString(), _ => m.Value
        }) };

    public string? Context { get; init; }
    public string ContextPath => Template.Contains('/') ? Template.Split('/')[0] + "/context.md"
        : Path.ChangeExtension(Template, ".context.md");
    public bool Matches(string source) => Extensions?.Contains(Path.GetExtension(source),StringComparer.OrdinalIgnoreCase) == true;
    public string Id => Scope + "/" + Template;
    public string DisplayName => $"[{Scope}] {Name}";

    public static TemplateGroup Load(string scope, string directory)
    {
        try
        {
            using var folder = new Checkout(directory);
            string Read(string name) => folder.ReadTemplate(name, scope == "Root");
            var definitions = JsonSerializer.Deserialize<DocumentTemplate[]>(Read("index.json"), JsonSerializerOptions.Web);
            if (definitions is not { Length: > 0 and <= 32 }) throw new Failure(409);
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool Markdown(string? name) => name != null && Checkout.Safe(name) && name.EndsWith(".md", StringComparison.Ordinal);
            bool Outline(string? name) => Markdown(name) ||
                name?.Split('/') is [var category, "template.md"] && Checkout.Safe(category);
            var extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in definitions)
                if (item == null || !Markdown(item.File) || !Outline(item.Template) || !names.Add(item.Template) ||
                    item.Extensions?.Any(x => x == null || !Regex.IsMatch(x, @"\A\.[a-zA-Z0-9]{1,16}\z") || !extensions.Add(x)) == true ||
                    string.IsNullOrWhiteSpace(item.Name) || item.Instructions is not { Length: <= 2000 })
                    throw new Failure(409);
            if (definitions.Count(t => t.SourceDefault) > 1) throw new Failure(409);
            return new(scope, directory, definitions.Select(t =>
            {
                var path = t.Template.Contains('/') ? Path.Combine(directory,t.Template.Split('/')[0]) : directory;
                using var category = new Checkout(path);
                var context = Path.GetFileName(t.ContextPath);
                return t with { Text = category.ReadTemplate(Path.GetFileName(t.Template),scope == "Root"), Scope = scope,
                    Context = System.IO.File.Exists(Path.Combine(path,context)) ? category.ReadTemplate(context,scope == "Root") : null };
            }).ToArray());
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or DecoderFallbackException or Failure)
        {
            return new(scope, directory, [], true);
        }
    }
}
