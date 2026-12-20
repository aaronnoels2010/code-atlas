namespace CodeAtlas.History;

public static class HistoryTexts
{
    public const string Schema = "history/1";
    public const string ConfigSchema = "history/1";

    public const string ConfigUnreadableCode = "history.config-unreadable";
    public const string ConfigTooLargeCode = "history.config-too-large";
    public const string ConfigInvalidJsonCode = "history.config-invalid-json";
    public const string ConfigInvalidShapeCode = "history.config-invalid-shape";
    public const string ConfigInvalidFieldCode = "history.config-invalid-field";
    public const string ConfigUnknownKeyCode = "history.config-unknown-key";

    public const string ConfigUnreadableMessage = "The history config could not be read.";
    public const string ConfigTooLargeMessage = "The history config is too large.";
    public const string ConfigInvalidJsonMessage = "The history config is not valid JSON.";
    public const string ConfigInvalidShapeMessage = "The history config must be a JSON object.";

    public const string UnavailableCode = "history.unavailable";
    public const string GitUnavailableCode = "history.git-unavailable";
    public const string TimeoutCode = "history.timeout";
    public const string CancelledCode = "history.cancelled";
    public const string TooLargeCode = "history.too-large";
    public const string InvalidOutputCode = "history.invalid-output";
    public const string TruncatedCode = "history.truncated";

    public const string UnavailableMessage = "The repository path is not available.";
    public const string GitUnavailableMessage = "Git history is unavailable for this repository.";
    public const string TimeoutMessage = "Reading Git history exceeded the time limit.";
    public const string CancelledMessage = "Reading Git history was cancelled.";
    public const string TooLargeMessage = "Git history output exceeded the size limit.";
    public const string InvalidOutputMessage = "Git history output could not be read.";
    public const string TruncatedMessage = "History was truncated by configured limits.";

    public static readonly IReadOnlySet<string> AuthorModes = new HashSet<string>(StringComparer.Ordinal) { "hash", "name", "omit" };

    public static string ConfigInvalidFieldMessage(string field) => $"Invalid value for history config field '{field}'.";
    public static string ConfigUnknownKeyMessage(string key) => $"Unknown history config key '{key}'.";
}
