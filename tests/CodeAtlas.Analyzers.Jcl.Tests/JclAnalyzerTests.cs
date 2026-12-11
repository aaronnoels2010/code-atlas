using CodeAtlas.Core;
using static CodeAtlas.Analyzers.Jcl.Tests.Harness;

namespace CodeAtlas.Analyzers.Jcl.Tests;

public class JclAnalyzerTests
{
    private const string Job = "//MYJOB JOB ACCT,CLASS=A\n";

    [Fact]
    public void Identity()
    {
        var a = new JclAnalyzer();
        Assert.Equal("jcl", a.Id);
        Assert.Equal("0.1.0", a.Version);
    }

    [Fact]
    public void CanAnalyze_needs_a_jcl_file()
    {
        var a = new JclAnalyzer();
        var jcl = new ScannedFile("a.jcl", "jcl", "h", 1);
        var cob = new ScannedFile("a.cob", "cobol", "h", 1);
        Assert.True(a.CanAnalyze(new WorkOrder("/r", [jcl], [])));
        Assert.False(a.CanAnalyze(new WorkOrder("/r", [cob], [])));
        Assert.False(a.CanAnalyze(new WorkOrder("/r", [], [])));
    }

    [Fact]
    public void Job_step_proc_nesting_and_contains_edges()
    {
        var f = Run(Job
            + "//S1 EXEC PGM=IEFBR14\n"
            + "//MYPROC PROC\n"
            + "//PS1 EXEC PGM=COBPROG\n"
            + "// PEND\n"
            + "//S2 EXEC MYPROC\n");
        Assert.Empty(f.Diagnostics);
        var job = Node(f, "jcl::jobs/BASIC.jcl#MYJOB");
        Assert.Equal(NodeKinds.Callable, job.Kind);
        Assert.Equal("MYJOB", job.Name);
        Assert.Equal("job", job.Facets["jcl.kind"]);
        Assert.Equal("jcl", job.Extractor);
        Assert.Equal("0.1.0", job.ExtractorVersion);
        var s1 = Node(f, "jcl::jobs/BASIC.jcl#MYJOB/S1");
        Assert.Equal("step", s1.Facets["jcl.kind"]);
        var proc = Node(f, "jcl::jobs/BASIC.jcl#MYPROC");
        Assert.Equal("proc", proc.Facets["jcl.kind"]);
        Assert.Equal("MYPROC", proc.Name);
        var ps1 = Node(f, "jcl::jobs/BASIC.jcl#MYPROC/PS1");
        Assert.Equal("step", ps1.Facets["jcl.kind"]);
        Node(f, "jcl::jobs/BASIC.jcl#MYJOB/S2");
        Assert.Contains(f.Edges, e => e.From == "file::jobs/BASIC.jcl" && e.To == job.Id && e.Kind == EdgeKinds.Contains);
        Assert.Contains(f.Edges, e => e.From == job.Id && e.To == s1.Id && e.Kind == EdgeKinds.Contains);
        Assert.Contains(f.Edges, e => e.From == "file::jobs/BASIC.jcl" && e.To == proc.Id && e.Kind == EdgeKinds.Contains);
        Assert.Contains(f.Edges, e => e.From == proc.Id && e.To == ps1.Id && e.Kind == EdgeKinds.Contains);
        Assert.Contains(f.Edges, e => e.From == job.Id && e.To == "jcl::jobs/BASIC.jcl#MYJOB/S2" && e.Kind == EdgeKinds.Contains);
    }

    [Fact]
    public void File_node_has_jcl_language()
    {
        var f = Run(Job + "//S1 EXEC PGM=IEFBR14\n", "jobs/sub/BASIC.jcl");
        var file = Node(f, "file::jobs/sub/BASIC.jcl");
        Assert.Equal(NodeKinds.File, file.Kind);
        Assert.Equal("BASIC.jcl", file.Name);
        Assert.Null(file.Span);
        Assert.Equal("jcl", file.Facets["core.language"]);
    }

    [Fact]
    public void Exec_pgm_calls_external_program()
    {
        var f = Run(Job + "//S1 EXEC PGM=COBPROG\n");
        var step = Node(f, "jcl::jobs/BASIC.jcl#MYJOB/S1");
        Assert.Equal("COBPROG", step.Facets["jcl.pgm"]);
        var edge = Assert.Single(f.Edges, e => e.Kind == EdgeKinds.Calls);
        Assert.Equal(step.Id, edge.From);
        Assert.Equal("ext::jcl:program:COBPROG", edge.To);
        Assert.Equal(Confidence.Exact, edge.Confidence);
        var ext = Node(f, "ext::jcl:program:COBPROG");
        Assert.Equal(NodeKinds.External, ext.Kind);
        Assert.Equal("COBPROG", ext.Name);
        Assert.Null(ext.Span);
    }

    [Fact]
    public void Exec_bare_and_proc_keyword_call_the_in_file_proc()
    {
        var f = Run(Job
            + "//MYPROC PROC\n"
            + "//PS1 EXEC PGM=IEFBR14\n"
            + "// PEND\n"
            + "//S2 EXEC MYPROC\n"
            + "//S3 EXEC PROC=MYPROC\n");
        Assert.DoesNotContain(f.Nodes, n => n.Id.StartsWith("ext::jcl:proc:", StringComparison.Ordinal));
        foreach (var stepName in new[] { "S2", "S3" })
        {
            var step = Node(f, $"jcl::jobs/BASIC.jcl#MYJOB/{stepName}");
            Assert.Equal("MYPROC", step.Facets["jcl.proc"]);
            var edge = Assert.Single(f.Edges, e => e.From == step.Id && e.Kind == EdgeKinds.Calls);
            Assert.Equal("jcl::jobs/BASIC.jcl#MYPROC", edge.To);
        }
    }

    [Fact]
    public void Exec_proc_without_in_file_definition_calls_external()
    {
        var f = Run(Job + "//S1 EXEC PROC=EXTPROC\n");
        var step = Step(f, "S1");
        Assert.Equal("EXTPROC", step.Facets["jcl.proc"]);
        var edge = Assert.Single(f.Edges, e => e.Kind == EdgeKinds.Calls);
        Assert.Equal("ext::jcl:proc:EXTPROC", edge.To);
        Assert.Equal("EXTPROC", Node(f, "ext::jcl:proc:EXTPROC").Name);
    }

    [Fact]
    public void Exec_without_target_makes_step_only()
    {
        var f = Run(Job + "//S1 EXEC COND=EVEN\n");
        var step = Step(f, "S1");
        Assert.False(step.Facets.ContainsKey("jcl.pgm"));
        Assert.False(step.Facets.ContainsKey("jcl.proc"));
        Assert.DoesNotContain(f.Edges, e => e.Kind == EdgeKinds.Calls);
    }

    [Fact]
    public void Unlabeled_proc_uses_bare_param_name()
    {
        var f = Run(Job + "// PROC MYPROC\n//PS1 EXEC PGM=P1\n// PEND\n");
        var proc = Assert.Single(f.Nodes, n => n.Facets.TryGetValue("jcl.kind", out var v) && v == "proc");
        Assert.Equal("MYPROC", proc.Name);
        Assert.Equal("jcl::jobs/BASIC.jcl#MYPROC", proc.Id);
        Assert.Contains(f.Edges, e => e.From == proc.Id && e.To == "jcl::jobs/BASIC.jcl#MYPROC/PS1" && e.Kind == EdgeKinds.Contains);
    }

    [Fact]
    public void Dd_dsname_and_dsn_reference_dataset_with_dd_facet()
    {
        var f = Run(Job
            + "//S1 EXEC PGM=COBPROG\n"
            + "//SYSUT1 DD DSNAME=CARDDEMO.BASIC.DATA,DISP=SHR\n"
            + "//SYSUT2 DD DSN=CARDDEMO.OTHER.DATA\n");
        var step = Node(f, "jcl::jobs/BASIC.jcl#MYJOB/S1");
        var e1 = Assert.Single(f.Edges, e => e.To == "ext::jcl:dataset:CARDDEMO.BASIC.DATA");
        Assert.Equal((step.Id, EdgeKinds.References), (e1.From, e1.Kind));
        Assert.Equal("SYSUT1", e1.Facets["jcl.dd"]);
        var e2 = Assert.Single(f.Edges, e => e.To == "ext::jcl:dataset:CARDDEMO.OTHER.DATA");
        Assert.Equal("SYSUT2", e2.Facets["jcl.dd"]);
        Assert.Equal("CARDDEMO.BASIC.DATA", Node(f, "ext::jcl:dataset:CARDDEMO.BASIC.DATA").Name);
    }

    [Fact]
    public void Dd_dummy_and_sysout_give_no_edge()
    {
        var f = Run(Job
            + "//S1 EXEC PGM=COBPROG\n"
            + "//D1 DD DUMMY\n"
            + "//D2 DD SYSOUT=*\n"
            + "//S2 EXEC PGM=IEFBR14\n");
        Assert.DoesNotContain(f.Edges, e => e.Kind == EdgeKinds.References);
        Assert.NotNull(Node(f, "jcl::jobs/BASIC.jcl#MYJOB/S2"));
    }

    [Fact]
    public void Instream_data_is_ignored_until_next_slashes_line()
    {
        var f = Run(Job
            + "//S1 EXEC PGM=IEFBR14\n"
            + "//SYSUT1 DD *\n"
            + "S9 EXEC PGM=FAKE\n"
            + "some data //S8 EXEC PGM=FAKE2\n"
            + "//S2 EXEC PGM=COBPROG\n");
        Assert.Empty(f.Diagnostics);
        Assert.DoesNotContain(f.Nodes, n => n.Name.Contains("FAKE", StringComparison.Ordinal));
        Assert.DoesNotContain(f.Edges, e => e.To.Contains("FAKE", StringComparison.Ordinal));
        Assert.NotNull(Node(f, "jcl::jobs/BASIC.jcl#MYJOB/S2"));
    }

    [Fact]
    public void Continuation_lines_are_joined()
    {
        var f = Run(Job
            + "//S1 EXEC COND=EVEN,\n"
            + "//             PGM=COBPROG\n"
            + "//S2 EXEC PGM=IEFBR14\n"
            + "//SYSUT1 DD DISP=SHR,\n"
            + "//             DSNAME=CARDDEMO.BASIC.DATA\n");
        var e1 = Assert.Single(f.Edges, e => e.Kind == EdgeKinds.Calls && e.To == "ext::jcl:program:COBPROG");
        Assert.Equal("jcl::jobs/BASIC.jcl#MYJOB/S1", e1.From);
        var e2 = Assert.Single(f.Edges, e => e.Kind == EdgeKinds.References);
        Assert.Equal("ext::jcl:dataset:CARDDEMO.BASIC.DATA", e2.To);
    }

    [Fact]
    public void Duplicate_step_names_get_numeric_id_suffix_only()
    {
        var f = Run(Job + "//S1 EXEC PGM=P1\n//S1 EXEC PGM=P2\n");
        var first = Node(f, "jcl::jobs/BASIC.jcl#MYJOB/S1");
        var second = Node(f, "jcl::jobs/BASIC.jcl#MYJOB/S1#2");
        Assert.Equal("S1", first.Name);
        Assert.Equal("S1", second.Name);
    }

    [Fact]
    public void Unlabeled_steps_get_generated_names_in_order()
    {
        var f = Run(Job + "// EXEC PGM=P1\n// EXEC PGM=P2\n");
        Assert.Equal("jcl::jobs/BASIC.jcl#MYJOB/STEP1", Step(f, "STEP1").Id);
        Assert.Equal("jcl::jobs/BASIC.jcl#MYJOB/STEP2", Step(f, "STEP2").Id);
    }

    [Fact]
    public void Exec_before_any_job_uses_file_stem_as_parent()
    {
        var f = Run("//S1 EXEC PGM=P1\n", "jobs/NOJOB.jcl");
        var step = Node(f, "jcl::jobs/NOJOB.jcl#NOJOB/S1");
        Assert.Contains(f.Edges, e => e.From == "file::jobs/NOJOB.jcl" && e.To == step.Id && e.Kind == EdgeKinds.Contains);
    }

    [Fact]
    public void Job_without_label_uses_file_stem()
    {
        var f = Run("// JOB ACCT\n//S1 EXEC PGM=P1\n", "jobs/STEMJOB.jcl");
        var job = Assert.Single(f.Nodes, n => n.Facets.TryGetValue("jcl.kind", out var v) && v == "job");
        Assert.Equal("STEMJOB", job.Name);
        Assert.Equal("jcl::jobs/STEMJOB.jcl#STEMJOB", job.Id);
    }

    [Fact]
    public void Second_job_in_one_file_gets_a_new_job_node()
    {
        var f = Run(Job + "//S1 EXEC PGM=P1\n//OTHER JOB ACCT\n//S2 EXEC PGM=P2\n");
        Assert.Equal(2, f.Nodes.Count(n => n.Facets.TryGetValue("jcl.kind", out var v) && v == "job"));
        Assert.NotNull(Node(f, "jcl::jobs/BASIC.jcl#OTHER/S2"));
    }

    [Fact]
    public void Include_member_references_external_from_file()
    {
        var f = Run(Job + "//S1 EXEC PGM=P1\n// INCLUDE MEMBER=COMMONPARM\n");
        var edge = Assert.Single(f.Edges, e => e.Kind == EdgeKinds.References && e.From == "file::jobs/BASIC.jcl");
        Assert.Equal("ext::jcl:member:COMMONPARM", edge.To);
        Assert.Equal("COMMONPARM", Node(f, "ext::jcl:member:COMMONPARM").Name);
    }

    [Fact]
    public void Jcllib_order_references_datasets_from_file()
    {
        var f = Run("//MYJOB JOB ACCT\n//S1 EXEC PROC=YOURPROC\n// JCLLIB ORDER=(MY.JCLLIB.A,MY.JCLLIB.B)\n");
        var edges = f.Edges.Where(e => e.Kind == EdgeKinds.References && e.From == "file::jobs/BASIC.jcl").ToList();
        Assert.Equal(2, edges.Count);
        Assert.Contains(edges, e => e.To == "ext::jcl:dataset:MY.JCLLIB.A" && e.Facets["jcl.jcllib"] == "true");
        Assert.Contains(edges, e => e.To == "ext::jcl:dataset:MY.JCLLIB.B" && e.Facets["jcl.jcllib"] == "true");
    }

    [Fact]
    public void Comments_blank_and_unknown_statements_are_skipped()
    {
        var f = Run(Job
            + "//* S9 EXEC PGM=FAKE\n"
            + "//\n"
            + "// SET X=1\n"
            + "// IF (X = 1) THEN\n"
            + "//S1 EXEC PGM=REAL\n"
            + "// ENDIF\n");
        Assert.Empty(f.Diagnostics);
        Assert.Single(f.Nodes, n => n.Facets.TryGetValue("jcl.kind", out var v) && v == "step");
        Assert.DoesNotContain(f.Nodes, n => n.Id.Contains("FAKE", StringComparison.Ordinal));
    }

    [Fact]
    public void Columns_beyond_72_are_ignored()
    {
        var dd = "//SYSUT1 DD DISP=SHR";
        dd = dd.PadRight(72) + ",DSNAME=FAKE.DATA";
        var f = Run(Job + "//S1 EXEC PGM=COBPROG\n" + dd + "\n");
        Assert.DoesNotContain(f.Edges, e => e.To.Contains("FAKE", StringComparison.Ordinal));
        Assert.DoesNotContain(f.Edges, e => e.Kind == EdgeKinds.References);
    }

    [Fact]
    public void Hostile_lines_do_not_throw()
    {
        var source = Job
            + "//S1 EXEC PGM='UNFINISHED,COND=((A,B)\n"
            + "//S2 EXEC PGM=\"X\n"
            + "not a jcl line at all\x01\x02\n"
            + new string('X', 5000) + "\n"
            + "//S3 EXEC PGM=REAL\n";
        var f = Run(source);
        Assert.Empty(f.Diagnostics);
        Assert.Contains(f.Edges, e => e.To == "ext::jcl:program:REAL");
    }

    [Fact]
    public void File_over_one_mebibyte_is_skipped_with_diagnostic()
    {
        var big = Job + "//S1 EXEC PGM=P1\n" + new string(' ', 1024 * 1024);
        var f = Run(big);
        Assert.Empty(f.Nodes);
        Assert.Empty(f.Edges);
        var d = Assert.Single(f.Diagnostics);
        Assert.Equal("jcl.file-too-large", d.Code);
        Assert.Contains("jobs/BASIC.jcl", d.Message);
        Assert.Contains("1048576", d.Message);
        Assert.DoesNotContain(Path.GetTempPath(), d.Message);
    }

    [Fact]
    public void Missing_file_gives_a_read_diagnostic_not_an_exception()
    {
        var order = new WorkOrder(Path.GetTempPath(), [new ScannedFile("nope-" + Guid.NewGuid().ToString("N") + ".jcl", "jcl", "h", 1)], []);
        var f = new JclAnalyzer().Analyze(order);
        Assert.Equal("jcl.read-failed", Assert.Single(f.Diagnostics).Code);
    }

    [Fact]
    public void Spans_cover_the_statement_lines()
    {
        var f = Run(Job + "//S1 EXEC PGM=P1,\n//             COND=EVEN\n");
        var job = Node(f, "jcl::jobs/BASIC.jcl#MYJOB");
        Assert.Equal((1, 1), (job.Span!.StartLine, job.Span.StartColumn));
        var step = Node(f, "jcl::jobs/BASIC.jcl#MYJOB/S1");
        Assert.Equal(2, step.Span!.StartLine);
        Assert.Equal(3, step.Span.EndLine);
    }

    [Fact]
    public void Same_external_program_is_created_once_per_file()
    {
        var f = Run(Job + "//S1 EXEC PGM=SAME\n//S2 EXEC PGM=SAME\n");
        Assert.Single(f.Nodes, n => n.Id == "ext::jcl:program:SAME");
        Assert.Equal(2, f.Edges.Count(e => e.To == "ext::jcl:program:SAME" && e.Kind == EdgeKinds.Calls));
    }

    [Fact]
    public void Lowercase_names_are_uppercased()
    {
        var f = Run("//myjob job acct\n//s1 exec pgm=cobprog\n");
        Assert.Equal("COBPROG", Step(f, "S1").Facets["jcl.pgm"]);
        Assert.NotNull(Node(f, "jcl::jobs/BASIC.jcl#MYJOB"));
    }

    [Fact]
    public void Exec_pgm_with_trailing_comment_gives_clean_external_id()
    {
        var f = Run(Job + "//S1 EXEC PGM=COBPROG  RUN THE PROGRAM\n");
        Assert.Equal("COBPROG", Step(f, "S1").Facets["jcl.pgm"]);
        Assert.NotNull(Node(f, "ext::jcl:program:COBPROG"));
        Assert.DoesNotContain(f.Nodes, n => n.Id.Contains("RUN", StringComparison.Ordinal));
    }

    [Fact]
    public void Dd_dsname_with_trailing_comment_gives_clean_dataset_id()
    {
        var f = Run(Job
            + "//S1 EXEC PGM=COBPROG\n"
            + "//SYSUT1 DD DSNAME=CARDDEMO.BASIC.DATA  INPUT DATA FILE\n");
        var edge = Assert.Single(f.Edges, e => e.Kind == EdgeKinds.References);
        Assert.Equal("ext::jcl:dataset:CARDDEMO.BASIC.DATA", edge.To);
        Assert.DoesNotContain(f.Nodes, n => n.Id.Contains("INPUT", StringComparison.Ordinal));
    }

    [Fact]
    public void Exec_cond_with_spaces_inside_parens_still_parses_pgm_and_drops_comment()
    {
        var f = Run(Job + "//S1 EXEC PGM=COBPROG,COND=(0, GT, RV)  STOP AFTER RUN\n");
        Assert.Equal("COBPROG", Step(f, "S1").Facets["jcl.pgm"]);
        Assert.NotNull(Node(f, "ext::jcl:program:COBPROG"));
        Assert.DoesNotContain(f.Nodes, n => n.Id.Contains("STOP", StringComparison.Ordinal));
    }

    [Fact]
    public void Bare_proc_with_trailing_comment_still_gives_proc_name()
    {
        var f = Run(Job + "//S2 EXEC MYPROC   comment words here\n");
        var step = Step(f, "S2");
        Assert.Equal("MYPROC", step.Facets["jcl.proc"]);
        var edge = Assert.Single(f.Edges, e => e.Kind == EdgeKinds.Calls);
        Assert.Equal("ext::jcl:proc:MYPROC", edge.To);
    }

    [Fact]
    public void Quoted_dataset_with_space_keeps_current_behavior()
    {
        var f = Run(Job
            + "//S1 EXEC PGM=COBPROG\n"
            + "//SYSUT1 DD DSN='MY DATA'\n");
        var edge = Assert.Single(f.Edges, e => e.Kind == EdgeKinds.References);
        Assert.Equal("ext::jcl:dataset:MY_DATA", edge.To);
    }

    private static void MustFinishWithin(TimeSpan limit, Action work)
    {
        var task = Task.Run(work);
        Assert.True(task.Wait(limit), $"did not finish within {limit.TotalSeconds} s (quadratic Unique?)");
        task.GetAwaiter().GetResult();
    }

    [Fact]
    public void Many_duplicate_step_names_stay_linear_and_distinct()
    {
        const int count = 4000;
        var source = Job + string.Concat(Enumerable.Repeat("//S1 EXEC PGM=IEFBR14\n", count));
        GraphFragment? result = null;
        MustFinishWithin(TimeSpan.FromSeconds(10), () => result = Run(source));
        var steps = result!.Nodes
            .Where(n => n.Facets.TryGetValue("jcl.kind", out var v) && v == "step").ToList();
        Assert.Equal(count, steps.Count);
        Assert.Equal(count, steps.Select(n => n.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.Contains(steps, n => n.Id == "jcl::jobs/BASIC.jcl#MYJOB/S1#2");
        Assert.Contains(steps, n => n.Id == $"jcl::jobs/BASIC.jcl#MYJOB/S1#{count}");
    }
}
