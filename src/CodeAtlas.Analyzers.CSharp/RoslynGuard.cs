using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CodeAtlas.Analyzers.CSharp;

/// <summary>
/// Defences against hostile source text. Roslyn recurses on nesting, and a stack overflow cannot be caught, so the
/// analyzers (a) skip huge files, (b) skip files with absurd bracket nesting, (c) run on a thread with a large stack
/// and (d) turn <see cref="InsufficientExecutionStackException"/> into a diagnostic.
/// </summary>
internal static class RoslynGuard
{
    public const long MaxSourceBytes = 2 * 1024 * 1024;
    public const int MaxNesting = 1000;
    /// <summary>Longest interpolation hole accepted. Roslyn lexes holes as code with a quadratic scan, so this bounds that cost whatever the nesting check sees.</summary>
    public const int MaxHoleChars = 10_000;
    /// <summary>Deepest syntax tree that is bound. Normal code is far below this; deep member and call chains recurse in Roslyn.</summary>
    public const int MaxSyntaxDepth = 5000;
    public const int StackBytes = 256 * 1024 * 1024;
    /// <summary>
    /// Cap of the context-free bracket backstop: running depth of ( [ { over the raw text, ignoring strings, chars and comments.
    /// Higher than <see cref="MaxNesting"/> on purpose: unbalanced brackets in regex strings, chars and comments add up here.
    /// </summary>
    public const int MaxNaiveDepth = 4000;
    /// <summary>Longest run of one repeated ( [ { or &lt; character accepted by the backstop.</summary>
    public const int MaxBracketRun = 4000;
    /// <summary>Most #if, #elif, #else and #endif directives in one file. Roslyn's lexer is quadratic in them and the excluded-text lexer recurses on them.</summary>
    public const int MaxDirectiveLines = 5_000;
    /// <summary>Most lines in one raw string literal. Roslyn's raw string scan is quadratic in the lines.</summary>
    public const int MaxRawStringLines = 5_000;
    /// <summary>Most base types and interfaces in one base list. Binding them is slow and no real type has this many.</summary>
    public const int MaxBaseTypes = 1_000;
    /// <summary>Most invocations in one statement or member. Binding a flat chain of calls is quadratic in the chain.</summary>
    public const int MaxInvocationsPerStatement = 5_000;

    /// <summary>How long a cancelled run may take to unwind by itself before the caller stops waiting.</summary>
    private static readonly TimeSpan UnwindGrace = TimeSpan.FromSeconds(5);

    /// <summary>Why <see cref="Check"/> rejected a file.</summary>
    public enum Verdict { Ok, TooDeep, GenericTooDeep, HoleTooLong, BracketBackstop, BracketRun, TooManyDirectives, RawStringTooLong, SyntaxTooDeep, TooManyBaseTypes, TooManyInvocations }

    /// <summary>One open interpolation hole. The scan is a loop over this stack, never recursion on input depth.</summary>
    private readonly record struct Hole(bool Verbatim, int RawQuotes, int Dollars, int EntryDepth, int SavedGeneric, int Start, int RawLines);

    /// <summary>True when <see cref="Check"/> rejects the text.</summary>
    public static bool IsTooDeep(string text) => Check(text) != Verdict.Ok;

    public static string Message(Verdict verdict, string path) => verdict switch
    {
        Verdict.GenericTooDeep => string.Format(Resources.GenericTooDeepMessage, path, MaxNesting),
        Verdict.HoleTooLong => string.Format(Resources.HoleTooLongMessage, path, MaxHoleChars),
        Verdict.BracketBackstop => string.Format(Resources.BracketBackstopMessage, path, MaxNaiveDepth),
        Verdict.BracketRun => string.Format(Resources.BracketRunMessage, path, MaxBracketRun),
        Verdict.TooManyDirectives => string.Format(Resources.TooManyDirectivesMessage, path, MaxDirectiveLines),
        Verdict.RawStringTooLong => string.Format(Resources.RawStringTooLongMessage, path, MaxRawStringLines),
        Verdict.SyntaxTooDeep => string.Format(Resources.SyntaxTooDeepMessage, path, MaxSyntaxDepth),
        Verdict.TooManyBaseTypes => string.Format(Resources.TooManyBaseTypesMessage, path, MaxBaseTypes),
        Verdict.TooManyInvocations => string.Format(Resources.TooManyInvocationsMessage, path, MaxInvocationsPerStatement),
        _ => string.Format(Resources.SourceTooDeepMessage, path, MaxNesting),
    };

    /// <summary>Diagnostic code of a rejected verdict: nesting verdicts are "too deep", the line caps are "too complex".</summary>
    public static string Code(Verdict verdict) =>
        verdict is Verdict.TooManyDirectives or Verdict.RawStringTooLong or Verdict.TooManyBaseTypes or Verdict.TooManyInvocations
            ? Resources.SourceTooComplexCode
            : Resources.SourceTooDeepCode;

    /// <summary>
    /// The pre-parse check: two independent detectors. <see cref="Backstop"/> ignores all string, char and comment rules, so it stays
    /// right when <see cref="Precise"/> (which tracks them, for exact counts and messages) loses its place in an exotic literal.
    /// A file is accepted only when both accept it; the precise verdict is reported when both reject, for its better message.
    /// </summary>
    public static Verdict Check(string text) => Check(text, GuardLimits.Default);

    internal static Verdict Check(string text, GuardLimits limits)
    {
        var backstop = Backstop(text, limits);
        var precise = Precise(text, limits);
        return precise != Verdict.Ok ? precise : backstop;
    }

    /// <summary>
    /// Context-free scan, one pass. Rejects a file when (a) the running depth of ( [ { passes <see cref="MaxNaiveDepth"/>
    /// (closers subtract, clamped at 0) or the running count of generic-looking `name&lt;` openers does (closers `&gt;` subtract, reset
    /// at ; , ? : and every bracket), (b) one of ( [ { &lt; repeats more than <see cref="MaxBracketRun"/> times in a row, or
    /// (c) it holds more than <see cref="GuardLimits.MaxDirectiveLines"/> conditional directives (# then optional blanks then
    /// if, elif, else or endif), wherever they sit. Accepted false positives: a file whose strings, chars or comments leave
    /// more than 4000 brackets or `name<` openers net unclosed, a 4001-character run of one of these brackets in a string or comment, and a file
    /// that holds more than 5000 conditional directives or text that looks like them.
    /// </summary>
    internal static Verdict Backstop(string text, GuardLimits limits)
    {
        var depth = 0;
        var angles = 0;
        var run = 0;
        var directives = 0;
        var previous = '\0';
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            run = c == previous ? run + 1 : 1;
            switch (c)
            {
                case '(' or '[' or '{':
                    angles = 0;
                    if (run > MaxBracketRun) return Verdict.BracketRun;
                    if (++depth > MaxNaiveDepth) return Verdict.BracketBackstop;
                    break;
                case ')' or ']' or '}':
                    angles = 0;
                    if (depth > 0) depth--;
                    break;
                case '<':
                    if (run > MaxBracketRun) return Verdict.BracketRun;
                    // Generic-looking opener: a name character right before it. Reset at ; , ? : and every bracket, like a generic argument list.
                    if (i > 0 && (char.IsLetterOrDigit(text[i - 1]) || text[i - 1] == '_') && ++angles > MaxNaiveDepth) return Verdict.BracketBackstop;
                    break;
                case '>':
                    if (angles > 0 && previous is not ('=' or '-')) angles--;
                    break;
                case ';' or ',' or '?' or ':':
                    angles = 0;
                    break;
                case '#':
                    if (IsConditionalDirective(text, i) && ++directives > limits.MaxDirectiveLines) return Verdict.TooManyDirectives;
                    break;
            }
            previous = c;
        }
        return Verdict.Ok;
    }

    /// <summary>True when the # at <paramref name="at"/> is followed by blanks and one of the words if, elif, else, endif.</summary>
    private static bool IsConditionalDirective(string text, int at)
    {
        var i = at + 1;
        while (i < text.Length && text[i] is ' ' or '\t') i++;
        var start = i;
        while (i < text.Length && text[i] is >= 'a' and <= 'z') i++;
        var word = text.AsSpan(start, i - start);
        return word is "if" or "elif" or "else" or "endif";
    }

    /// <summary>Line breaks as C# counts them: \n, \r not followed by \n, and the Unicode separators.</summary>
    private static bool IsLineBreak(string text, int i) =>
        text[i] is '\n' or '\u0085' or '\u2028' or '\u2029' || text[i] == '\r' && !(i + 1 < text.Length && text[i + 1] == '\n');

    /// <summary>Lines of the literal that spans text[from..to): its line breaks plus one.</summary>
    private static int CountLines(string text, int from, int to)
    {
        var lines = 1;
        for (var i = from; i < to; i++)
            if (IsLineBreak(text, i)) lines++;
        return lines;
    }

    /// <summary>
    /// Linear scan that tracks the nesting depth of ( [ and {. Comments, string and character literals are skipped
    /// so text inside them does not count. Interpolation holes of interpolated strings (regular, verbatim and raw, with
    /// any number of $) are code to Roslyn, so they are scanned as code and count toward the same depth; a hole longer than
    /// <see cref="MaxHoleChars"/> is rejected whatever its shape. It also tracks generic-looking nesting (`Name&lt;` opens,
    /// `&gt;` closes, not `=&gt;` or `-&gt;`), reset at every ; , ? : &amp;&amp; || { } ( ) [ ] so ordinary comparisons never add up.
    /// </summary>
    internal static Verdict Precise(string text, GuardLimits limits)
    {
        var depth = 0;
        var generic = 0;
        var i = 0;
        var holes = new Stack<Hole>();
        var rawLines = 0;
        var failure = Verdict.TooDeep;

        // Scans string text from i until the string ends or a hole opens; a hole is pushed and its nesting counted.
        // Returns false when the nesting cap is exceeded.
        bool ScanText(int kindVerbatim, int rawQuotes, int dollars, int linesSoFar)
        {
            rawLines = linesSoFar;
            while (i < text.Length)
            {
                var c = text[i];
                if (rawQuotes > 0)
                {
                    if (c == '"')
                    {
                        var run = Run(text, i, '"', int.MaxValue);
                        i += run;
                        if (run >= rawQuotes) return true;
                    }
                    else if (c == '{')
                    {
                        var run = Run(text, i, '{', int.MaxValue);
                        i += run;
                        if (run >= dollars) return Push();
                    }
                    else
                    {
                        if (IsLineBreak(text, i) && ++rawLines > limits.MaxRawStringLines) { failure = Verdict.RawStringTooLong; return false; }
                        i++;
                    }
                    continue;
                }
                if (c == '"')
                {
                    if (kindVerbatim == 1 && i + 1 < text.Length && text[i + 1] == '"') { i += 2; continue; }
                    i++;
                    return true;
                }
                if (c == '\\' && kindVerbatim == 0) { i += 2; continue; }
                if (c == '\n' && kindVerbatim == 0) { i++; return true; }
                if (c == '{')
                {
                    if (dollars > 1)
                    {
                        // Roslyn lexes $$"..." like a raw string here: a run of at least `dollars` braces opens a hole, a shorter run is text.
                        var run = Run(text, i, '{', int.MaxValue);
                        i += run;
                        if (run >= dollars) return Push();
                        continue;
                    }
                    if (i + 1 < text.Length && text[i + 1] == '{') { i += 2; continue; }
                    i++;
                    return Push();
                }
                i++;
            }
            return true;

            bool Push()
            {
                if (++depth > MaxNesting) return false;
                holes.Push(new Hole(kindVerbatim == 1, rawQuotes, dollars, depth, generic, i, rawLines));
                generic = 0;
                return true;
            }
        }

        while (i < text.Length)
        {
            var floor = 0;
            if (holes.Count > 0)
            {
                var top = holes.Peek();
                floor = top.EntryDepth;
                if (i - top.Start > MaxHoleChars) return Verdict.HoleTooLong;
            }
            var c = text[i];
            switch (c)
            {
                case '(' or '[' or '{':
                    generic = 0;
                    if (++depth > MaxNesting) return Verdict.TooDeep;
                    i++;
                    break;
                case ')' or ']':
                    generic = 0;
                    if (depth > floor) depth--;
                    i++;
                    break;
                case '}':
                    generic = 0;
                    if (depth > floor) { depth--; i++; break; }
                    if (holes.Count == 0) { i++; break; }
                    var hole = holes.Peek();
                    var closing = Run(text, i, '}', hole.Dollars);
                    if (closing < hole.Dollars) { i += closing; break; }
                    if (i - hole.Start > MaxHoleChars) return Verdict.HoleTooLong;
                    i += hole.Dollars;
                    holes.Pop();
                    depth--;
                    generic = hole.SavedGeneric;
                    if (!ScanText(hole.Verbatim ? 1 : 0, hole.RawQuotes, hole.Dollars, hole.RawLines)) return failure;
                    break;
                case ';' or ',' or '?':
                    generic = 0;
                    i++;
                    break;
                case ':':
                    generic = 0;
                    if (holes.Count > 0 && depth == floor)
                    {
                        // `::` is an alias qualifier; a single colon at the top of a hole starts the format specifier (a conditional needs parentheses there).
                        if (i + 1 < text.Length && text[i + 1] == ':') { i += 2; break; }
                        var close = text.IndexOf('}', i + 1);
                        i = close < 0 ? text.Length : close;
                        break;
                    }
                    i++;
                    break;
                case '&' or '|' when i + 1 < text.Length && text[i + 1] == c:
                    generic = 0;
                    i += 2;
                    break;
                case '<' when i > 0 && (char.IsLetterOrDigit(text[i - 1]) || text[i - 1] == '_'):
                    if (++generic > MaxNesting) return Verdict.GenericTooDeep;
                    i++;
                    break;
                case '>' when generic > 0 && i > 0 && text[i - 1] is not ('=' or '-'):
                    generic--;
                    i++;
                    break;
                case '/' when i + 1 < text.Length && text[i + 1] == '/':
                    i = SkipTo(text, i + 2, '\n');
                    break;
                case '/' when i + 1 < text.Length && text[i + 1] == '*':
                    var end = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    i = end < 0 ? text.Length : end + 2;
                    break;
                case '"':
                    var dollars = 0;
                    var at = false;
                    for (var j = i - 1; j >= 0 && text[j] is '$' or '@'; j--)
                    {
                        if (text[j] == '$') dollars++; else at = true;
                    }
                    var quotes = Run(text, i, '"', int.MaxValue);
                    if (dollars > 0 && (quotes == 1 || quotes >= 3))
                    {
                        i += quotes;
                        var raw = quotes >= 3;
                        if (!ScanText(!raw && at ? 1 : 0, raw ? quotes : 0, dollars, 1)) return failure;
                    }
                    else
                    {
                        var start = i;
                        i = SkipString(text, i);
                        if (quotes >= 3 && CountLines(text, start, i) > limits.MaxRawStringLines) return Verdict.RawStringTooLong;
                    }
                    break;
                case '\'':
                    i = SkipChar(text, i);
                    break;
                default:
                    i++;
                    break;
            }
        }
        return Verdict.Ok;
    }

    /// <summary>Length of the run of <paramref name="c"/> at <paramref name="from"/>, counted up to <paramref name="max"/>.</summary>
    private static int Run(string text, int from, char c, int max)
    {
        var n = 0;
        while (n < max && from + n < text.Length && text[from + n] == c) n++;
        return n;
    }

    /// <summary>
    /// Checks the parsed tree (iterative, so it cannot overflow itself): <see cref="Verdict.SyntaxTooDeep"/> when deeper than
    /// <see cref="MaxSyntaxDepth"/>, <see cref="Verdict.TooManyBaseTypes"/> for a base list over <see cref="MaxBaseTypes"/> and
    /// <see cref="Verdict.TooManyInvocations"/> for more than <see cref="MaxInvocationsPerStatement"/> calls in one statement or member.
    /// Binary operators other than ?? as is do not add depth: Roslyn parses and binds them without recursion, and
    /// generated code has long `+` chains. Binding deep member, call and lambda chains recurses (and is quadratic for call chains).
    /// </summary>
    public static Verdict CheckSyntax(SyntaxNode root, CancellationToken cancellationToken)
    {
        var stack = new Stack<(SyntaxNode Node, int Depth, StrongBox<int> Calls)>();
        stack.Push((root, 0, new StrongBox<int>()));
        var visited = 0;
        while (stack.Count > 0)
        {
            var (node, depth, calls) = stack.Pop();
            if ((++visited & 0xFFFF) == 0) cancellationToken.ThrowIfCancellationRequested();
            var childDepth = IsFlat(node) ? depth : depth + 1;
            if (childDepth > MaxSyntaxDepth) return Verdict.SyntaxTooDeep;
            if (node is BaseListSyntax { Types.Count: > MaxBaseTypes }) return Verdict.TooManyBaseTypes;
            if (node is InvocationExpressionSyntax && ++calls.Value > MaxInvocationsPerStatement) return Verdict.TooManyInvocations;
            var childCalls = node is StatementSyntax or MemberDeclarationSyntax ? new StrongBox<int>() : calls;
            foreach (var child in node.ChildNodes()) stack.Push((child, childDepth, childCalls));
        }
        return Verdict.Ok;
    }

    private static bool IsFlat(SyntaxNode node) =>
        node is BinaryExpressionSyntax b
        && !b.IsKind(SyntaxKind.CoalesceExpression)
        && !b.IsKind(SyntaxKind.AsExpression)
        && !b.IsKind(SyntaxKind.IsExpression);

    private static int SkipTo(string text, int from, char stop)
    {
        var at = text.IndexOf(stop, from);
        return at < 0 ? text.Length : at + 1;
    }

    private static int SkipChar(string text, int start)
    {
        // 'x' or '\x'. A lone quote (for example inside odd input) must not swallow the rest of the file.
        var i = start + 1;
        if (i < text.Length && text[i] == '\\') i++;
        i++;
        return i < text.Length && text[i] == '\'' ? i + 1 : start + 1;
    }

    private static int SkipString(string text, int start)
    {
        var quotes = 0;
        while (start + quotes < text.Length && text[start + quotes] == '"') quotes++;
        var verbatim = start > 0 && text[start - 1] == '@' || start > 1 && text[start - 1] == '$' && text[start - 2] == '@';
        var i = start + quotes;
        if (quotes >= 3) // raw string: ends at a run of the same number of quotes
        {
            var close = new string('"', quotes);
            var end = text.IndexOf(close, i, StringComparison.Ordinal);
            return end < 0 ? text.Length : end + quotes;
        }
        if (quotes == 2) return i; // empty string
        while (i < text.Length)
        {
            var c = text[i];
            if (c == '"')
            {
                if (verbatim && i + 1 < text.Length && text[i + 1] == '"') { i += 2; continue; }
                return i + 1;
            }
            if (c == '\\' && !verbatim) i++;
            else if (c == '\n' && !verbatim) return i + 1; // unterminated regular string ends at the line end
            i++;
        }
        return text.Length;
    }

    /// <summary>
    /// Runs <paramref name="work"/> on a new thread with a 256 MiB stack. Cancellation makes the work throw at its next check;
    /// if it does not unwind within a grace period the caller stops waiting (the thread is a background thread).
    /// </summary>
    public static T RunOnLargeStack<T>(Func<T> work, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { done.SetResult(work()); }
            catch (OperationCanceledException ex) { done.SetCanceled(ex.CancellationToken); }
            catch (Exception ex) { done.SetException(ex); }
        }, StackBytes)
        {
            IsBackground = true,
            Name = "codeatlas-analyzer",
        };
        thread.Start();
        try
        {
            done.Task.Wait(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Give the worker a short time to stop by itself, then report cancellation either way.
            try { done.Task.Wait(UnwindGrace); }
            catch (AggregateException) { /* the worker ended with an error or its own cancellation; cancellation wins */ }
            throw new OperationCanceledException(cancellationToken);
        }
        catch (AggregateException)
        {
            // Faulted or cancelled by the worker: rethrown below with the original exception.
        }
        try { return done.Task.GetAwaiter().GetResult(); }
        catch (TaskCanceledException) { throw new OperationCanceledException(cancellationToken); }
    }
}
