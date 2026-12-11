namespace CodeAtlas.Linkers;

/// <summary>All message text of the linkers. Messages carry no machine data (the span and the edge hold it).</summary>
public static class LinkerTexts
{
    public const string HttpDynamic = "The HTTP call site has no literal URL, so no endpoint can be linked.";
    public const string HttpNoEndpoint = "No endpoint matches the HTTP method and path of this call site.";
    public const string HttpTooManyCandidates = "Too many endpoints match this HTTP call site, so no single endpoint is linked.";
}
