# Adoption

Repo:        /Users/aaron.noels/DEV/code-atlas (greenfield since 2026-12-07; first code from run 20261207-phase0-csharp-skeleton)
Stack:       C# on .NET 10 (SDK 10.0.300 pinned in global.json), xunit, Roslyn (Microsoft.CodeAnalysis.CSharp 5.12.0)
Verify:      dotnet test CodeAtlas.slnx -> pass (2,291 tests, 0 failed, at the end of run 20261211-minimal-api-facets on 2026-12-11; Cobol 704, Jcl 34, Mcp 43, Core 228, Frontend 171, CSharp 294; node tests 181 pass; 0 warnings; TreatWarningsAsErrors is on)
Baseline:    none red
Protected:   none
Runner:      factory (distribution install in ~/.factory; command `factory doctor` passes; agent-session form `node ~/.factory/scripts/factory.mjs doctor`)
Knowledge:   hand-written (knowledge/)
Tickets:     none; request brief in runs/<id>/BRIEF.md
VCS:         git; first commit c67c602 on 2026-12-11 (owner decision); run records go in with the proven change, evidence/ stays local
Checker:     node scripts/check-run.mjs (installed from ~/.factory/scripts/ per adopting-repos step 8; includes job-types.json data file)
Exclude:     .git/info/exclude (runs/)
Verify prerequisite: `npm ci --prefix src/CodeAtlas.Analyzers.Frontend/node` (the frontend E2E tests need the installed toolchain)
