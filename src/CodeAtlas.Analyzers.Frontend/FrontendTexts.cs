namespace CodeAtlas.Analyzers.Frontend;

/// <summary>Diagnostic codes, message templates and fixed names of this project (kept in one place).</summary>
internal static class FrontendTexts
{
    public const string Extractor = "frontend-ts";
    public const string Version = "0.1.0";

    /// <summary>Same text as the JavaScript stub (WebTexts.DynamicPath) so the HTTP route linker treats both alike.</summary>
    public const string DynamicPath = "<dynamic>";

    public const string NodeMissingCode = "frontend.node-missing";
    public const string NodeTooOldCode = "frontend.node-too-old";
    public const string ToolchainMissingCode = "frontend.toolchain-missing";
    public const string VueCompilerMissingCode = "frontend.vue-compiler-missing";
    public const string NodeFailedCode = "frontend.node-failed";
    public const string NodeTimeoutCode = "frontend.node-timeout";
    public const string NodeProtocolCode = "frontend.node-protocol";
    public const string ElementDroppedCode = "frontend.element-dropped";
    public const string ExtraRootSkippedCode = "frontend.extra-root-skipped";

    public const string ExtraRootSkippedMessage = "{0} TypeScript, Vue or Angular template files in extra scan roots were not analyzed, because the TypeScript compiler host reads the main root only.";
    public const string NodeMissingMessage = "Node.js was not found or could not run. Install Node.js 18 or newer, or set CODEATLAS_NODE. TypeScript and Vue files are not analyzed.";
    public const string NodeTooOldMessage = "Node.js {0} is older than the minimum version {1}. TypeScript and Vue files are not analyzed.";
    public const string ToolchainMissingMessage = "The TypeScript toolchain was not found. Run: npm ci --ignore-scripts --prefix src/CodeAtlas.Analyzers.Frontend/node (or set CODEATLAS_NODE_MODULES). TypeScript and Vue files are not analyzed.";
    public const string VueCompilerMissingMessage = "The toolchain has no @vue/compiler-sfc. Vue files give file nodes only.";
    public const string NodeFailedMessage = "The Node process failed (exit code {0}). Stderr tail: {1}";
    public const string NodeTimeoutMessage = "Node did not finish within {0:0.#} s and was stopped.";
    public const string NodeProtocolMessage = "The Node process gave an invalid answer: {0}";
    public const string OutputTooLargeMessage = "the answer is larger than {0} bytes";
    public const string NotJsonMessage = "stdout is not valid JSON ({0})";
    public const string BadProtocolMessage = "unsupported protocol version";
    public const string BadFieldMessage = "{0}: field '{1}' is missing or has the wrong type";
    public const string BadValueMessage = "{0}: unknown {1} '{2}'";
    public const string DuplicateMessage = "{0}: duplicate '{1}'";
    public const string BadTextMessage = "a string in the answer is not well formed ({0})";
    public const string ElementDroppedMessage = "The mapper dropped one {0}: {1}.";
    public const string EmptyIdReason = "the text is empty";
    public const string BadTextReason = "the text is not well formed (lone surrogate)";
    public const string DuplicateIdReason = "the text repeats after cleaning";
    public const string BadSpanReason = "a span number is out of range";
    public const string CappedReason = "{0} more were over the cap";
    public const string RootMessage = "the answer is not a JSON object";
    public const string ElementMessage = "{0}: element is not a JSON object";
}
