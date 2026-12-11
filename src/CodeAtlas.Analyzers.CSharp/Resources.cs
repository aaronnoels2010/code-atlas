namespace CodeAtlas.Analyzers.CSharp;

/// <summary>Diagnostic codes and message templates of this project (kept in one place).</summary>
internal static class Resources
{
    public const string ProjectCycleCode = "csharp.project-cycle";
    public const string ProjectCycleMessage = "Project reference cycle: '{0}' -> '{1}'. The back reference is dropped from the compilation.";
    public const string UnresolvedProjectRefCode = "csharp.unresolved-project-reference";
    public const string UnresolvedProjectRefMessage = "Project '{0}' references '{1}', which is not in the work order.";
    public const string MissingSourceCode = "csharp.missing-source";
    public const string MissingSourceMessage = "Source file '{0}' of project '{1}' could not be read.";
    public const string UnresolvedCallCode = "csharp.unresolved-call";
    public const string UnresolvedCallMessage = "Call '{0}' does not bind (missing reference or type).";
    public const string UnresolvedBaseCode = "csharp.unresolved-base-type";
    public const string UnresolvedBaseMessage = "Base type or interface '{0}' of '{1}' does not bind.";
    public const string ReferenceNotAvailableCode = "csharp.reference-not-available";
    public const string ReferenceNotAvailableMessage = "Project '{0}' references the assembly '{1}', which is not available to the scan. Types and calls from it do not bind. Pass its folder with --references.";
    public const string IdCollisionCode = "csharp.id-collision";
    public const string IdCollisionMessage = "Different symbols share the ID '{0}'. The first one in sorted order is kept.";
    public const string DuplicateProjectNameCode = "csharp.duplicate-project-name";
    public const string DuplicateProjectNameMessage = "Project '{1}' has the name '{0}', which another project already uses. Its ID segment is '{2}'.";
    public const string ProjectRefOutsideRootCode = "csharp.project-reference-outside-root";
    public const string ProjectRefOutsideRootMessage = "Project '{0}' references '{1}', which is outside the repository root. The reference is dropped.";

    public const string RouteInvalidCode = "csharp.route-invalid";
    public const string RouteInvalidMessage = "Route template '{0}' is not a valid path and gives no endpoint.";

    public const string RouteNonLiteralCode = "csharp.route-nonliteral";
    public const string RouteNonLiteralMapMessage = "Route path of the Map call '{0}' is not a string constant and gives no endpoint.";
    public const string RouteNonLiteralMessage = "Route template of attribute '{0}' is not a string constant and gives no endpoint.";

    public const string SourceTooLargeCode = "csharp.source-too-large";
    public const string SourceTooLargeMessage = "Source file '{0}' is larger than {1} bytes and is skipped.";
    public const string SourceTooDeepCode = "csharp.source-too-deep";
    public const string SourceTooDeepMessage = "Source file '{0}' nests brackets deeper than {1} levels and is skipped.";
    public const string GenericTooDeepMessage = "Source file '{0}' has generic-looking angle brackets nested deeper than {1} levels and is skipped.";
    public const string HoleTooLongMessage = "Source file '{0}' has an interpolation hole longer than {1} characters and is skipped.";
    public const string SyntaxTooDeepMessage = "Source file '{0}' has syntax nested deeper than {1} levels and is skipped.";
    public const string BracketBackstopMessage = "Source file '{0}' has more than {1} unclosed brackets, counted without regard to strings and comments, and is skipped.";
    public const string BracketRunMessage = "Source file '{0}' repeats one bracket character more than {1} times in a row and is skipped.";
    public const string SourceTooComplexCode = "csharp.source-too-complex";
    public const string TooManyDirectivesMessage = "Source file '{0}' has more than {1} conditional directives (#if, #elif, #else, #endif) and is skipped.";
    public const string RawStringTooLongMessage = "Source file '{0}' has a raw string literal of more than {1} lines and is skipped.";
    public const string TooManyBaseTypesMessage = "Source file '{0}' has a base list of more than {1} types and is skipped.";
    public const string TooManyInvocationsMessage = "Source file '{0}' has more than {1} calls in one statement or member and is skipped.";
    public const string ParseTimeoutCode = "csharp.parse-timeout";
    public const string ParseTimeoutMessage = "Parsing source file '{0}' took longer than {1} seconds and the file is skipped.";
    public const string ParseSkippedCode = "csharp.parse-skipped";
    public const string ParseSkippedMessage = "Source file '{0}' is skipped without a parse because {1} earlier parses ran past their time budget and are still running.";
    public const string BindTimeoutCode = "csharp.bind-timeout";
    public const string BindTimeoutMessage = "Binding project '{0}' took longer than {1} seconds. Its results are incomplete.";
    public const string StackDepthCode = "csharp.stack-depth";
    public const string StackDepthFileMessage = "Source file '{0}' is nested too deeply for the compiler. Its results are incomplete.";
    public const string StackDepthProjectMessage = "Project '{0}' is nested too deeply for the compiler. Its results are incomplete.";

    public const string NoDirectiveCode = "webforms.no-directive";
    public const string NoDirectiveMessage = "Markup file '{0}' has no <%@ ... %> directive.";
    public const string NoInheritsCode = "webforms.no-inherits";
    public const string NoInheritsMessage = "Directive in '{0}' has no Inherits attribute.";
    public const string MissingCodeBehindCode = "webforms.missing-code-behind";
    public const string MissingCodeBehindMessage = "Code-behind file '{0}' of '{1}' does not exist.";
    public const string NoProjectCode = "webforms.no-project";
    public const string NoProjectMessage = "No project owns markup file '{0}'.";
    public const string CodeBehindNotCompiledCode = "webforms.code-behind-not-compiled";
    public const string CodeBehindNotCompiledMessage = "Code-behind file '{0}' is not in the source files of project '{1}'.";
    public const string TypeNotFoundCode = "webforms.type-not-found";
    public const string TypeNotFoundMessage = "Type '{0}' (Inherits of '{1}') is not declared in '{2}'.";
    public const string HandlerNotFoundCode = "webforms.handler-not-found";
    public const string HandlerNotFoundMessage = "Handler '{0}' for event '{1}' of control '{2}' is not a method of '{3}'.";
    public const string ReadFailedCode = "webforms.read-failed";
    public const string ReadFailedMessage = "File '{0}' could not be read.";
    public const string RegexTimeoutCode = "webforms.regex-timeout";
    public const string RegexTimeoutMessage = "Reading markup file '{0}' took too long and was stopped.";
    public const string FileTooLargeCode = "webforms.file-too-large";
    public const string FileTooLargeMessage = "Markup file '{0}' is larger than {1} bytes and is skipped.";
    public const string PathOutsideRootCode = "webforms.path-outside-root";
    public const string PathOutsideRootMessage = "Markup file path '{0}' is outside the repository root and is skipped.";
    public const string CodeBehindOutsideRootCode = "webforms.code-behind-outside-root";
    public const string CodeBehindOutsideRootMessage = "Code-behind path '{0}' of '{1}' leaves the repository root and is not read.";
    public const string HandlerAmbiguousCode = "webforms.handler-ambiguous";
    public const string HandlerAmbiguousMessage = "Handler '{0}' for event '{1}' of control '{2}' matches {4} overloads in '{3}'. No single target is chosen.";
    public const string HandlerIdUnverifiedCode = "webforms.handler-id-unverified";
    public const string HandlerIdUnverifiedMessage = "Handler '{0}' for event '{1}' of control '{2}' has a parameter type that does not bind, so its symbol ID cannot be confirmed.";
}

/// <summary>Facet keys written by the analyzers of this project (schema ucg/1: namespace-prefixed).</summary>
internal static class Facet
{
    public const string Language = "core.language";
    public const string ProjectKind = "dotnet.projectKind";
    public const string Legacy = "dotnet.legacy";
    public const string TypeKind = "dotnet.typeKind";
    public const string Accessibility = "dotnet.accessibility";
    public const string MethodKind = "dotnet.methodKind";
    public const string Synthesized = "dotnet.synthesized";
    public const string Dispatch = "dotnet.dispatch";
    public const string Control = "webforms.control";
    public const string Event = "webforms.event";
    public const string HttpMethod = "http.method";
    public const string HttpPath = "http.path";
    public const string HttpTemplate = "http.template";
    public const string HttpHandler = "http.handler";
    public const string HttpHandlerMethod = "dotnet.httpHandler";
    public const string WebFormsPage = "webforms.page";
    public const string WebFormsEntry = "webforms.entry";
}
