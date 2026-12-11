using CodeAtlas.Analyzers.Cobol.Dialect;
using CodeAtlas.Analyzers.Cobol.Model;
using CodeAtlas.Analyzers.Cobol.Support;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Cobol.Source;

/// <summary>
/// Phase preprocess: COPY expansion with an explicit stack (no recursion), lookup only in the files of the work order, bounded by the
/// depth, copies and logical line budgets, REPLACING of simple pseudo-text. Every expanded line keeps its origin.
/// </summary>
internal static class SourcePreprocessor
{
    private const int GrowthFloor = 4096, GrowthFactor = 4, CheckEveryChars = 1 << 18;

    /// <summary>Most matches of the whole REPLACING chain on one logical line: the larger of this floor and one match per <see cref="CharsPerMatch"/> characters of the line before any replacement.</summary>
    internal const int MatchFloor = 4096, CharsPerMatch = 2;

    /// <summary>Most characters one root file may expand to (16 Mi chars). Next to the logical line budget, so a few huge lines cannot fill the heap.</summary>
    internal const long MaxExpandedChars = 16L * 1024 * 1024;

    /// <summary>The pairs of one COPY ... REPLACING that apply to the lines of a copybook and everything it copies.</summary>
    private sealed class Level(string name, SourceSpan span, IReadOnlyList<ReplacingPair> pairs)
    {
        public string Name { get; } = name;
        public SourceSpan Span { get; } = span;
        public IReadOnlyList<ReplacingPair> Pairs { get; } = pairs;
    }

    private sealed class Frame(string path, IReadOnlyList<LogicalLine> lines, DialectProfile profile, IReadOnlyList<Level> levels)
    {
        public string Path { get; } = path;
        public IReadOnlyList<LogicalLine> Lines { get; } = lines;
        public DialectProfile Profile { get; } = profile;
        public IReadOnlyList<Level> Levels { get; } = levels;
        public int Index { get; set; }
        /// <summary>The rest of a line after a COPY statement: the line itself and the offset where the rest starts (no re-slicing).</summary>
        public LogicalLine? Pending { get; set; }
        public int PendingOffset { get; set; }
    }

    public static ExpandedSource Preprocess(PhaseContext ctx, FormattedSource source, DialectProfile profile)
    {
        var run = new Run(ctx, source.Path);
        run.Execute(new Frame(source.Path, source.Lines, profile, []));
        return new ExpandedSource(source.Path, run.Output, run.Copies);
    }

    private sealed class Run(PhaseContext ctx, string root)
    {
        private readonly SourceState _state = SourceState.Of(ctx);
        private readonly Stack<Frame> _stack = new();
        private readonly HashSet<string> _onStack = new(StringComparer.Ordinal);
        private bool _stopped, _growthNoted, _depthNoted;
        private int _emitted;
        private long _chars, _work, _nextCheck = CheckEveryChars;

        public List<LogicalLine> Output { get; } = [];
        public List<CopyReference> Copies { get; } = [];

        public void Execute(Frame rootFrame)
        {
            Push(rootFrame);
            while (_stack.Count > 0 && !_stopped)
            {
                var frame = _stack.Peek();
                var line = frame.Pending;
                var from = 0;
                if (line is not null) { from = frame.PendingOffset; frame.Pending = null; }
                else if (frame.Index < frame.Lines.Count) line = frame.Lines[frame.Index++];
                if (line is null) { Pop(); continue; }
                var at = CopyStatements.FindCopy(line.Text, from);
                if (at >= 0) HandleCopy(frame, line, from, at);
                else Emit(frame, from == 0 ? line : LogicalLineSlicer.Slice(line, from, line.Text.Length));
            }
        }

        private void Push(Frame f) { _stack.Push(f); _onStack.Add(f.Path); }

        private void Pop() => _onStack.Remove(_stack.Pop().Path);

        private void Emit(Frame frame, LogicalLine line)
        {
            if ((++_emitted & 0x3FF) == 0)
            {
                ctx.Cancellation.ThrowIfCancellationRequested();
                if (!ctx.Budgets.CheckResources()) { _stopped = true; return; }
            }
            if (frame.Levels.Count > 0)
            {
                // One cap for the whole chain of levels, measured against the line as it was before any replacement.
                var cap = Math.Max(GrowthFloor, GrowthFactor * (long)line.Text.Length);
                var matchCap = Math.Max(MatchFloor, line.Text.Length / CharsPerMatch);
                long matches = 0;
                foreach (var level in frame.Levels)
                {
                    if (!Work(line.Text.Length)) { _stopped = true; return; }
                    line = Replace(line, level, cap, matchCap, ref matches);
                    if (_stopped) return;
                }
            }
            if (_chars + line.Text.Length > MaxExpandedChars)
            {
                ctx.Diagnostics.Add(CobolTexts.CodeExpansionTooLarge, string.Format(SourceTexts.ExpansionTooLargeChars, root, MaxExpandedChars));
                _stopped = true;
                return;
            }
            if (!ctx.Budgets.TryAdd(BudgetKind.LogicalLines, 1, root)) { _stopped = true; return; }
            _chars += line.Text.Length;
            Output.Add(line);
        }

        /// <summary>Counts characters of work; every <see cref="CheckEveryChars"/> it checks cancellation, the wall clock and the heap. False when a resource budget is used up.</summary>
        private bool Work(int chars)
        {
            _work += chars;
            if (_work < _nextCheck) return !ctx.Budgets.Stopped;
            _nextCheck = _work + CheckEveryChars;
            ctx.Cancellation.ThrowIfCancellationRequested();
            return ctx.Budgets.CheckResources();
        }

        private void HandleCopy(Frame frame, LogicalLine line, int from, int at)
        {
            if (at > from && !line.Text.AsSpan(from, at - from).IsWhiteSpace()) Emit(frame, LogicalLineSlicer.Slice(line, from, at));
            var baseIndex = frame.Index;
            var st = CopyStatements.Parse(k => k == 0 ? line : baseIndex + k - 1 < frame.Lines.Count ? frame.Lines[baseIndex + k - 1] : null, at);
            frame.Index = baseIndex + st.EndLine;
            var endLine = st.EndLine == 0 ? line : frame.Lines[baseIndex + st.EndLine - 1];
            var restStart = st.EndOffset;
            while (restStart < endLine.Text.Length && char.IsWhiteSpace(endLine.Text[restStart])) restStart++;
            if (restStart < endLine.Text.Length) { frame.Pending = endLine; frame.PendingOffset = restStart; }
            if (st.Name is null)
            {
                ctx.Diagnostics.Add(CobolTexts.CodeSyntax, SourceTexts.CopyMalformed, st.Span);
                return;
            }
            if (!ctx.Budgets.TryAdd(BudgetKind.CopiesPerFile, 1, root)) { _stopped = true; return; }
            Expand(frame, st);
        }

        private void Expand(Frame frame, CopyStatement st)
        {
            var name = Ord.Upper(st.Name!);
            var apply = frame.Profile.CopyReplacing && st.ReplacingProblem is null;
            if (st.ReplacingProblem is not null)
                ctx.Diagnostics.Add(CobolTexts.CodeReplacingSkipped, string.Format(SourceTexts.ReplacingSkipped, name, st.ReplacingProblem), st.Span);
            var recorded = st.ReplacingProblem is null ? st.Pairs : [];

            var found = _state.Lookup(frame.Path, frame.Profile, name);
            if (found.Count == 0)
            {
                Copies.Add(new CopyReference(name, frame.Path, st.Span, null, false, recorded));
                // A system copybook (DFH*/CMQ* in CICS-parsing profiles) is supplied by the vendor: no diagnostic, no edge. Present members were found above.
                if (!frame.Profile.IsSystemInclude(name))
                    ctx.Diagnostics.Add(CobolTexts.CodeCopyMissing, string.Format(SourceTexts.CopyMissing, name), st.Span);
                return;
            }
            var path = found[0];
            Copies.Add(new CopyReference(name, frame.Path, st.Span, path, false, recorded));
            if (found.Count > 1)
                ctx.Diagnostics.Add(CobolTexts.CodeCopyAmbiguous, string.Format(SourceTexts.CopyAmbiguous, name, found.Count), st.Span);
            if (_onStack.Contains(path))
            {
                ctx.Diagnostics.Add(CobolTexts.CodeCopyCycle, string.Format(SourceTexts.CopyCycle, name), st.Span);
                return;
            }
            var depth = _stack.Count;
            if (depth > Budgets.CopyDepth)
            {
                if (_depthNoted) return;
                _depthNoted = true;
                ctx.Diagnostics.Add(CobolTexts.CodeCopyTooDeep, string.Format(SourceTexts.CopyTooDeep, root, path, depth, Budgets.CopyDepth), st.Span);
                return;
            }
            var copybook = Load(path);
            if (copybook is null) return;

            IReadOnlyList<Level> levels = frame.Levels;
            if (apply && st.Pairs.Count > 0) levels = [new Level(name, st.Span, st.Pairs), .. frame.Levels];
            Push(new Frame(path, copybook.Lines, ctx.Settings.Resolve(path), levels));
        }

        private FormattedSource? Load(string path)
        {
            if (_state.Formatted.TryGetValue(path, out var cached)) return cached;
            var profile = ctx.Settings.Resolve(path);
            var file = SourcePhases.Read(ctx, path, profile);
            if (file is null) return null;
            var formatted = SourcePhases.Format(ctx, file, profile);
            _state.Formatted[path] = formatted;
            return formatted;
        }

        private LogicalLine Replace(LogicalLine line, Level level, long cap, long matchCap, ref long total)
        {
            var text = line.Text;
            var pairs = level.Pairs;
            var next = new int[pairs.Count];
            Array.Fill(next, -1);
            var matches = new List<(int Start, int Length, int Pair)>();
            long length = text.Length;
            var p = 0;
            while (p < text.Length)
            {
                var best = -1;
                var bestAt = int.MaxValue;
                for (var i = 0; i < pairs.Count; i++)
                {
                    if (next[i] == int.MaxValue) continue;
                    if (next[i] < p)
                    {
                        var idx = text.AsSpan(p).IndexOf(pairs[i].From, StringComparison.OrdinalIgnoreCase);
                        next[i] = idx < 0 ? int.MaxValue : p + idx;
                    }
                    if (next[i] < bestAt) { bestAt = next[i]; best = i; }
                }
                if (best < 0) break;
                var from = pairs[best].From;
                matches.Add((bestAt, from.Length, best));
                length += pairs[best].To.Length - from.Length;
                var advanced = bestAt + from.Length - p;
                p = bestAt + from.Length;
                if (length > cap || matches.Count > text.Length || ++total > matchCap)
                {
                    NoteGrowth(level);
                    return line;
                }
                if (!Work(advanced)) { _stopped = true; return line; }
            }
            if (matches.Count == 0) return line;
            var b = new LogicalLine.Builder();
            var cursor = 0;
            foreach (var (start, len, pair) in matches)
            {
                LogicalLineSlicer.Append(b, line, cursor, start);
                b.AppendSynthetic(pairs[pair].To, line.Locate(start));
                cursor = start + len;
            }
            LogicalLineSlicer.Append(b, line, cursor, text.Length);
            return b.Build();
        }

        private void NoteGrowth(Level level)
        {
            if (_growthNoted) return;
            _growthNoted = true;
            ctx.Diagnostics.Add(CobolTexts.CodeReplacingSkipped, string.Format(SourceTexts.ReplacingSkipped, level.Name, SourceTexts.ReasonGrowth), level.Span);
        }

    }
}
