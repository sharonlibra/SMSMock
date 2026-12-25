using System.Text.Json;
using System.Text.Json.Nodes;
using SMSMock.Core;

namespace SMSMock.Config;

/// <summary>
/// Loads the "Mock" section directly with System.Text.Json so arbitrary JSON can be bound
/// without ConfigurationBinder limits.
/// </summary>
public static class MockConfigLoader
{
    public static string? LastLoadedPath { get; private set; }

    public static (MockOptions Options, JsonObject Node) Load(
        string contentRoot, string baseDirectory, string? explicitPath)
    {
        var path = ResolvePath(contentRoot, baseDirectory, explicitPath);
        LastLoadedPath = path;

        var section = new JsonObject();
        if (path is not null)
        {
            try
            {
                var root = JsonNode.Parse(
                    File.ReadAllText(path),
                    documentOptions: new JsonDocumentOptions
                    {
                        AllowTrailingCommas = true,
                        CommentHandling = JsonCommentHandling.Skip,
                    });

                if (root is JsonObject rootObject)
                {
                    section = rootObject["Mock"] is JsonObject mock
                        ? (JsonObject)mock.DeepClone()
                        : (JsonObject)rootObject.DeepClone();
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[SMSMock] Failed to load config '{path}': {ex.Message}. Using defaults.");
            }
        }

        MockOptions options;
        try
        {
            options = JsonSerializer.Deserialize<MockOptions>(section, JsonUtil.Options) ?? new MockOptions();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[SMSMock] Invalid Mock config: {ex.Message}. Using defaults.");
            options = new MockOptions();
            section = new JsonObject();
        }

        options.NormalizeAndValidate();
        return (options, section);
    }

    private static string? ResolvePath(string contentRoot, string baseDirectory, string? explicitPath)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath))
            return Path.GetFullPath(explicitPath);

        var candidates = new[]
        {
            Path.Combine(contentRoot, "appsettings.json"),
            Path.Combine(baseDirectory, "appsettings.json"),
            Path.Combine(AppContext.BaseDirectory, "appsettings.json"),
        };

        return candidates.FirstOrDefault(File.Exists);
    }
}
