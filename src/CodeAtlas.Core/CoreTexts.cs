namespace CodeAtlas.Core;

/// <summary>All message text of Core exceptions.</summary>
public static class CoreTexts
{
    public const string CountMismatch = "Node, edge or diagnostic count does not match the manifest.";
    public const string UnknownRecordType = "Unknown record type in graph.jsonl.";

    public static string WrongSchema(string actual, string expected) => $"Unsupported snapshot schema '{actual}'. Expected '{expected}'.";
    public static string IdMismatch(string manifestId, string actual) => $"Snapshot ID mismatch: manifest says {manifestId}, content hashes to {actual}.";
    public static string CannotRead(string detail) => $"Cannot read snapshot: {detail}";
    public static string NotAString(string property) => $"Property '{property}' is missing or not a string.";
    public static string DuplicateNodeId(string id) => $"Node ID '{id}' occurs twice in graph.jsonl.";
    public static string UnknownConfidence(string name) => $"Unknown edge confidence '{name}'.";
    public static string NodeConflict(string id) => $"Node '{id}' was added twice with different content.";

    public static string DuplicateId(string id) => $"Node ID '{id}' occurs more than once.";
    public static string DanglingEdge(string end, string id) => $"Edge {end} '{id}' is not a node ID.";
    public static string UnknownNodeKind(string kind) => $"Node kind '{kind}' is not allowed.";
    public static string UnknownEdgeKind(string kind) => $"Edge kind '{kind}' is not allowed.";
    public static string BadPath(string path) => $"Path '{path}' must be relative, use '/', have no '.' or '..' segment, be non-empty and be NFC.";
    public static string BadSpan(SourceSpan s) => $"Span {s.StartLine}:{s.StartColumn}-{s.EndLine}:{s.EndColumn} is invalid.";
    public static string BadFacetKey(string key) => $"Facet key '{key}' must match <namespace>.<name>.";
    public static string EmptyField(string field) => $"{field} must not be empty.";
    public static string BadConfidence(int value) => $"Confidence value {value} is not defined.";
    public static string DuplicateNodeDropped(string id) => $"Node ID '{id}' occurs more than once; the first node is kept.";

    public const string GlobPatternEmpty = "Glob pattern has no characters besides '/'.";
    public const string GlobPatternInvalid = "Glob pattern cannot be compiled.";
}
