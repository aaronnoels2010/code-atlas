# Adoption

Repo:        /Users/aaron.noels/DEV/code-atlas (greenfield since 2026-12-07; first code from run 20261207-phase0-csharp-skeleton)
Stack:       C# on .NET 10 (SDK 10.0.300 pinned in global.json), xunit, Roslyn (Microsoft.CodeAnalysis.CSharp 5.12.0)
Verify:      dotnet test CodeAtlas.slnx -> pass (2,167 tests, 0 failed, at the end of run 20261210-cobol-name-fix on 2026-12-10; the older figure 2,104 was a miscount of the same per-project list; 0 warnings; TreatWarningsAsErrors is on)
Baseline:    none red
Protected:   none
Runner:      none (orchestrating-factory runs from runs/<id>/)
Knowledge:   hand-written (knowledge/)
Tickets:     none; request brief in runs/<id>/BRIEF.md
VCS:         git, initialized, no commits yet
Checker:     none (scripts/check-run.mjs not installed)
Exclude:     .git/info/exclude (runs/)
Verify prerequisite: `npm ci --prefix src/CodeAtlas.Analyzers.Frontend/node` (the frontend E2E tests need the installed toolchain)
