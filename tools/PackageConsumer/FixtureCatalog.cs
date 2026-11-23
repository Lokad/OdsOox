using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Lokad.OdsOox.PackageVerification;

public sealed record PackageFixture(string Name, string Family, string Source, string Expectations, string[] Intents)
{
    [JsonIgnore] public string InputName => Name + "." + Family;
    [JsonIgnore] public string OutputName => Name + (Family == "ods" ? ".xlsx" : ".docx");
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public ExpectedFixtureLoss? ExpectedLoss { get; init; }
}

public sealed record ExpectedFixtureLoss(string Part, string Message);

public sealed record ExercisedFixture(string Name, string Family, string InputSha256, string OutputSha256, long OutputBytes, bool BorrowedOwnershipVerified,
    string BufferedOutputSha256, long BufferedOutputBytes, bool BufferedOwnershipVerified)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public ExpectedFixtureLoss? VerifiedLoss { get; init; }
}
public sealed record ConsumerRun(string CatalogSha256, string Framework, string RuntimeAssembly, string RuntimeAssemblySha256,
    string RuntimeVersion, ExercisedFixture[] Fixtures);

public static class FixtureCatalog
{
    public static JsonSerializerOptions Json { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static PackageFixture[] Read(string path)
    {
        var fixtures = ReadJson<PackageFixture[]>(path);
        if (fixtures.Length == 0) { throw new InvalidDataException("The installed-fixture catalog is empty."); }
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var fixture in fixtures)
        {
            if (fixture is null) { throw new InvalidDataException("A fixture record cannot be null."); }
            if (fixture.Name.Length == 0 || fixture.Name.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_'))
                || !names.Add(fixture.Name)) { throw new InvalidDataException("Fixture names must be unique simple identifiers."); }
            if (fixture.Family is not ("ods" or "odt")) { throw new InvalidDataException("Unknown fixture family."); }
            if (!fixture.Source.EndsWith("." + fixture.Family + ".xml", StringComparison.Ordinal)
                && !fixture.Source.EndsWith("." + fixture.Family, StringComparison.Ordinal))
            { throw new InvalidDataException("The source filename does not match its fixture family."); }
            CheckRelative(fixture.Source);
            CheckRelative(fixture.Expectations);
            if (fixture.Intents.Length == 0 || fixture.Intents.Any(string.IsNullOrWhiteSpace)
                || fixture.Intents.Distinct(StringComparer.Ordinal).Count() != fixture.Intents.Length)
            { throw new InvalidDataException("Every fixture needs distinct named intent checks."); }
            if (fixture.ExpectedLoss is { } loss && (string.IsNullOrWhiteSpace(loss.Part) || string.IsNullOrWhiteSpace(loss.Message)))
            { throw new InvalidDataException("An expected loss requires its source part and full diagnostic message."); }
        }
        return fixtures;
    }

    public static T ReadJson<T>(string path) where T : class
        => JsonSerializer.Deserialize<T>(File.ReadAllBytes(path), Json) ?? throw new InvalidDataException("A verification manifest cannot be null.");

    public static void WriteJson<T>(string path, T value)
    {
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        JsonSerializer.Serialize(file, value, Json);
    }

    public static string Hash(string path)
    {
        using var file = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(file));
    }

    private static void CheckRelative(string path)
    {
        if (Path.IsPathRooted(path) || path.Contains(':') || path.Split('/', '\\').Any(p => p is "" or "." or ".."))
        { throw new InvalidDataException("Catalog sources and expectations use repository-relative paths."); }
    }
}
