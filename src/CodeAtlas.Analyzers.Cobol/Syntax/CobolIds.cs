using CodeAtlas.Analyzers.Cobol.Support;

namespace CodeAtlas.Analyzers.Cobol.Syntax;

/// <summary>
/// The only place that builds node ids (contract section 4). Every part goes through <see cref="CobolText"/>; the whole id goes through it
/// again so an id never passes 2,048 characters. Names are expected upper case (the parser did that).
/// </summary>
internal static class CobolIds
{
    public const string ExtProgram = "ext::cobol:program:", ExtFile = "ext::cobol:file:", ExtSqlTable = "ext::sql:table:", ExtCics = "ext::cics:";

    // The "out bool cut" overloads say whether the id lost characters to the cap (exact, from CobolText.Id). A cut inside a part cuts the whole id too.
    public static string File(string path) => File(path, out _);

    public static string File(string path, out bool cut) => CobolText.Id("file::" + CobolText.Id(path), out cut);

    public static string Program(string path, string program) => Program(path, program, out _);

    public static string Program(string path, string program, out bool cut) =>
        CobolText.Id("cobol::" + CobolText.Id(path) + "#" + CobolText.Id(program), out cut);

    public static string Section(string path, string program, string section) => Section(path, program, section, out _);

    public static string Section(string path, string program, string section, out bool cut) =>
        CobolText.Id(Program(path, program) + "/S:" + CobolText.Id(section), out cut);

    public static string Paragraph(string path, string program, string? section, string paragraph) => Paragraph(path, program, section, paragraph, out _);

    public static string Paragraph(string path, string program, string? section, string paragraph, out bool cut) =>
        CobolText.Id((section is null ? Program(path, program) : Section(path, program, section)) + "/P:" + CobolText.Id(paragraph), out cut);

    /// <summary>A data item under <paramref name="parentId"/> (a program or an item id). <paramref name="part"/> is the name, or <c>NAME#n</c>.</summary>
    public static string DataItem(string parentId, string part) => DataItem(parentId, part, out _);

    public static string DataItem(string parentId, string part, out bool cut) => CobolText.Id(parentId + "/D:" + CobolText.Id(part), out cut);

    public static string ExternalProgram(string name) => CobolText.Id(ExtProgram + CobolText.Id(name));

    public static string ExternalFile(string name) => ExternalFile(name, out _);

    public static string ExternalFile(string name, out bool cut) => CobolText.Id(ExtFile + CobolText.Id(name), out cut);

    /// <summary>
    /// Whether the external id <paramref name="id"/> (built by <see cref="ExternalProgram"/>, <see cref="ExternalTable"/> or <see cref="ExternalCics"/>
    /// from <paramref name="name"/>) lost characters to the cap. The id is built again from its prefix; the prefix is the one the id starts with.
    /// </summary>
    public static bool ExternalIdCut(string id, string name)
    {
        foreach (var prefix in ExternalPrefixes)
        {
            if (!id.StartsWith(prefix, StringComparison.Ordinal)) continue;
            CobolText.Id(prefix + CobolText.Id(name), out var cut);
            return cut;
        }
        return false;
    }

    private static readonly string[] ExternalPrefixes =
        [ExtProgram, ExtSqlTable, ExtCics + "program:", ExtCics + "file:", ExtCics + "transid:", ExtCics + "queue:"];

    public static string ExternalTable(string name) => CobolText.Id(ExtSqlTable + CobolText.Id(name));

    /// <summary><paramref name="kind"/> is program, file, transid or queue.</summary>
    public static string ExternalCics(string kind, string name) => CobolText.Id(ExtCics + kind + ":" + CobolText.Id(name));

    public static string FileName(string path)
    {
        var i = path.LastIndexOf('/');
        return i < 0 ? path : path[(i + 1)..];
    }
}
