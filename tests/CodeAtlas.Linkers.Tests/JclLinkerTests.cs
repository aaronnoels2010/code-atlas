using CodeAtlas.Core;
using CodeAtlas.Linkers;

namespace CodeAtlas.Linkers.Tests;

public class JclLinkerTests
{
    private const string Ex = "link:jcl-program";

    private static Dictionary<string, string> F(params (string K, string V)[] kv) => kv.ToDictionary(x => x.K, x => x.V);

    private static Node CobolProgram(string path, string name) =>
        new($"cobol::{path}#{name.ToUpperInvariant()}", NodeKinds.Callable, name, null, "cobol", "0.1.0",
            F(("cobol.kind", "program")));

    private static Node JclProc(string path, string name) =>
        new($"jcl::{path}#{name}", NodeKinds.Callable, name, null, "jcl", "0.1.0",
            F(("jcl.kind", "proc")));

    private static Node Step(string id) =>
        new(id, NodeKinds.Callable, id.Split('/')[^1], new SourceSpan("jobs/BASIC.jcl", 2, 1, 2, 20), "jcl", "0.1.0",
            F(("jcl.kind", "step")));

    private static Edge Calls(string from, string to) =>
        new(from, to, EdgeKinds.Calls, new SourceSpan("jobs/BASIC.jcl", 2, 1, 2, 20), "jcl", Confidence.Exact,
            new Dictionary<string, string>());

    private static GraphFragment Run(Graph g) => new JclLinker().Link(g);

    [Fact]
    public void Identity()
    {
        var l = new JclLinker();
        Assert.Equal("jcl-program", l.Id);
        Assert.Equal("0.1.0", l.Version);
    }

    [Fact]
    public void Empty_graph_gives_empty_fragment()
    {
        var f = Run(new Graph([], [], []));
        Assert.Empty(f.Nodes); Assert.Empty(f.Edges); Assert.Empty(f.Diagnostics);
    }

    [Fact]
    public void One_cobol_candidate_gives_one_exact_references_edge()
    {
        var prog = CobolProgram("src/COBPROG.cbl", "COBPROG");
        var step = Step("jcl::jobs/BASIC.jcl#JOB1/S4");
        var f = Run(new Graph([prog, step], [Calls(step.Id, "ext::jcl:program:COBPROG")], []));
        var e = Assert.Single(f.Edges);
        Assert.Equal(step.Id, e.From);
        Assert.Equal(prog.Id, e.To);
        Assert.Equal(EdgeKinds.References, e.Kind);
        Assert.Equal(Confidence.Exact, e.Confidence);
        Assert.Equal(Ex, e.Extractor);
        Assert.Equal(new SourceSpan("jobs/BASIC.jcl", 2, 1, 2, 20), e.Span);
        Assert.Equal(F(("jcl.program", "COBPROG")), e.Facets);
        Assert.Empty(f.Nodes); Assert.Empty(f.Diagnostics);
    }

    [Fact]
    public void Several_cobol_candidates_give_heuristic_edges_to_all()
    {
        var a = CobolProgram("src/a/COBPROG.cbl", "COBPROG");
        var b = CobolProgram("src/b/COBPROG.cbl", "COBPROG");
        var step = Step("jcl::jobs/BASIC.jcl#JOB1/S4");
        var f = Run(new Graph([b, a, step], [Calls(step.Id, "ext::jcl:program:COBPROG")], []));
        Assert.Equal(2, f.Edges.Count);
        Assert.All(f.Edges, e =>
        {
            Assert.Equal(EdgeKinds.References, e.Kind);
            Assert.Equal(Confidence.Heuristic, e.Confidence);
            Assert.Equal("COBPROG", e.Facets["jcl.program"]);
            Assert.Equal("2", e.Facets["jcl.candidates"]);
        });
        Assert.Equal([a.Id, b.Id], f.Edges.Select(e => e.To).ToList());
        Assert.Empty(f.Diagnostics);
    }

    [Fact]
    public void Zero_candidates_give_no_edge_and_no_diagnostic()
    {
        var step = Step("jcl::jobs/BASIC.jcl#JOB1/S4");
        var f = Run(new Graph([step, CobolProgram("src/OTHER.cbl", "OTHER")],
            [Calls(step.Id, "ext::jcl:program:COBPROG")], []));
        Assert.Empty(f.Edges); Assert.Empty(f.Nodes); Assert.Empty(f.Diagnostics);
    }

    [Fact]
    public void External_proc_links_to_jcl_proc_node_in_other_file()
    {
        var proc = JclProc("procs/MYPROC.jcl", "MYPROC");
        var step = Step("jcl::jobs/BASIC.jcl#JOB1/S2");
        var f = Run(new Graph([proc, step], [Calls(step.Id, "ext::jcl:proc:MYPROC")], []));
        var e = Assert.Single(f.Edges);
        Assert.Equal(proc.Id, e.To);
        Assert.Equal(EdgeKinds.References, e.Kind);
        Assert.Equal(Confidence.Exact, e.Confidence);
        Assert.Equal(F(("jcl.proc", "MYPROC")), e.Facets);
    }

    [Fact]
    public void External_proc_with_several_candidates_is_heuristic()
    {
        var a = JclProc("procs/a/MYPROC.jcl", "MYPROC");
        var b = JclProc("procs/b/MYPROC.jcl", "MYPROC");
        var step = Step("jcl::jobs/BASIC.jcl#JOB1/S2");
        var f = Run(new Graph([b, a, step], [Calls(step.Id, "ext::jcl:proc:MYPROC")], []));
        Assert.Equal(2, f.Edges.Count);
        Assert.All(f.Edges, e =>
        {
            Assert.Equal(Confidence.Heuristic, e.Confidence);
            Assert.Equal("MYPROC", e.Facets["jcl.proc"]);
            Assert.Equal("2", e.Facets["jcl.candidates"]);
        });
    }

    [Fact]
    public void Program_name_match_is_case_insensitive_on_the_program_side()
    {
        var prog = CobolProgram("src/COBPROG.cbl", "CobProg");
        var step = Step("jcl::jobs/BASIC.jcl#JOB1/S4");
        var f = Run(new Graph([prog, step], [Calls(step.Id, "ext::jcl:program:COBPROG")], []));
        Assert.Single(f.Edges);
    }

    [Fact]
    public void Non_jcl_calls_edges_are_ignored()
    {
        var prog = CobolProgram("src/COBPROG.cbl", "COBPROG");
        var step = Step("jcl::jobs/BASIC.jcl#JOB1/S4");
        var other = new Edge(step.Id, "ext::other:X", EdgeKinds.Calls, null, "jcl", Confidence.Exact, new Dictionary<string, string>());
        var direct = Calls(step.Id, prog.Id);
        var f = Run(new Graph([prog, step], [other, direct], []));
        Assert.Empty(f.Edges); Assert.Empty(f.Diagnostics);
    }

    [Fact]
    public void Cobol_paragraphs_and_jcl_steps_are_not_candidates()
    {
        var para = new Node("cobol::src/COBPROG.cbl#COBPROG/P1", NodeKinds.Callable, "COBPROG", null, "cobol", "0.1.0",
            F(("cobol.kind", "paragraph")));
        var stepAsProgram = Step("jcl::jobs/BASIC.jcl#JOB1/COBPROG");
        var step = Step("jcl::jobs/BASIC.jcl#JOB1/S4");
        var f = Run(new Graph([para, stepAsProgram, step], [Calls(step.Id, "ext::jcl:program:COBPROG")], []));
        Assert.Empty(f.Edges); Assert.Empty(f.Diagnostics);
    }

    [Fact]
    public void Non_step_source_gets_no_linker_edge()
    {
        var prog = CobolProgram("src/COBPROG.cbl", "COBPROG");
        var job = new Node("jcl::jobs/BASIC.jcl#JOB1", NodeKinds.Callable, "JOB1", null, "jcl", "0.1.0",
            F(("jcl.kind", "job")));
        var bare = new Node("jcl::jobs/BASIC.jcl#MYJOB/S9", NodeKinds.Callable, "S9", null, "jcl", "0.1.0",
            new Dictionary<string, string>());
        var f = Run(new Graph([prog, job, bare],
            [Calls(job.Id, "ext::jcl:program:COBPROG"), Calls(bare.Id, "ext::jcl:program:COBPROG")], []));
        Assert.Empty(f.Edges); Assert.Empty(f.Diagnostics);
    }

    [Fact]
    public void Cancelled_token_throws()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var step = Step("jcl::jobs/BASIC.jcl#JOB1/S4");
        var g = new Graph([step], [Calls(step.Id, "ext::jcl:program:COBPROG")], []);
        Assert.Throws<OperationCanceledException>(() => new JclLinker().Link(g, cts.Token));
    }
}
