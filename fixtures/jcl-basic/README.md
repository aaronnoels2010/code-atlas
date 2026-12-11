# Fixture jcl-basic

Oracle for the JCL analyzer (`jcl`) and the `jcl-program` linker.
A scan of this folder (isolated or `--in-process`, same snapshot ID
`c6af26b0f895f41b4d101a2f36b4e88e3eb535e29cd0baa01488514a4910ce88`)
gives 16 nodes, 21 edges and 0 diagnostics.

## Files

| Path | Role |
| --- | --- |
| `jobs/BASIC.jcl` | one JOB with steps, an in-file PROC, DD datasets, an INCLUDE and an in-stream data block |
| `src/COBPROG.cob` | minimal fixed-format COBOL program `COBPROG` (one paragraph) |

## Expected JCL facts

File node `file::jobs/BASIC.jcl` (facets `core.language=jcl`) contains:

- job node `jcl::jobs/BASIC.jcl#BASICJOB` (facet `jcl.kind=job`), span line 1;
- proc node `jcl::jobs/BASIC.jcl#MYPROC` (facet `jcl.kind=proc`), span line 4.

The job contains steps `S1`, `S2`, `S3`, `S4`, `S5` (ids `jcl::jobs/BASIC.jcl#BASICJOB/<step>`, facet `jcl.kind=step`).
The proc contains step `PS1` (id `jcl::jobs/BASIC.jcl#MYPROC/PS1`).

Step `calls` edges (extractor `jcl`, Exact):

- `S1`, `S4` and `S5` call `ext::jcl:program:IEFBR14` (facet `jcl.pgm=IEFBR14` on the step);
- `PS1` (inside the proc) and `S3` call `ext::jcl:program:COBPROG`;
- `S2` (`EXEC MYPROC`, bare form) calls the in-file proc node `jcl::jobs/BASIC.jcl#MYPROC` (facet `jcl.proc=MYPROC`).

`DD` references edges (extractor `jcl`, Exact, facet `jcl.dd=SYSUT1`):

- `PS1` references `ext::jcl:dataset:CARDDEMO.BASIC.DATA` (line 6, `DSNAME=`);
- `S3` references `ext::jcl:dataset:CARDDEMO.BASIC.DATA` (line 10, `DSN=`).

The `DD DUMMY` card of `S1` and the in-stream data after the `DD *` card of `S4`
(lines 14-15) give no facts. Step `S5` on line 16 proves that the in-stream
block ends at the next `//` line.

The `INCLUDE` card (line 11) gives a `references` edge from the file node to
`ext::jcl:member:COMMONPARM`.

## Expected linker facts

Both direct steps to `COBPROG` (`PS1` line 5 and `S3` line 9) also get a
`references` edge (extractor `link:jcl-program`, Exact, facet `jcl.program=COBPROG`)
to the COBOL program node `cobol::src/COBPROG.cob#COBPROG`.
No other linker edges exist; `IEFBR14` stays an unresolved external.
