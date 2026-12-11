# Brief: architecture-plan

Goal:        The CodeAtlas team gets an architecture plan that shows how one engine maps a code base across languages, deterministically first and semantically second, and exposes it through MCP servers, before any code is written.
Type:        docs
Deliverable: runs/20261207-architecture-plan/ARCHITECTURE-PLAN.md (design note, candidate status)
Exit test:   Claims pass: every external fact cites a source or is marked unverified; every phase 1-9 maps to a component; every open decision has an owner.
Level:       L1
Delegation:  none
Constraints: No application code. No push. Decisions stay `candidate` until the product owner approves. Reply language to the user: Simplified Technical English.

## Source

- User brief (2026-12-07): product CodeAtlas, B2B and B2C, maps a code base, then extends the knowledge with applications.
- Phase table from the user: 1 Core engine & repository scanner; 2 Universal Code Graph; 3 .NET; 4 Java; 5 Frontend; 6 COBOL; 7 Audit rule engine; 8 Dashboard; 9 AI integration (total about 14-23 weeks).
