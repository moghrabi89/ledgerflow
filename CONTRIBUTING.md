# Contributing

The repository was initialized through a one-time direct-main bootstrap explicitly authorized by the owner. Normal implementation changes after bootstrap should use focused branches and pull requests with required CI green before merge.

Rules:

- preserve controlled accounting invariants and accepted architecture decisions;
- architecture-impacting changes require ADR governance;
- material behavior changes update requirements, tests and documentation together;
- never bypass warnings, analyzers, security checks or accounting-integrity tests without a governed exception;
- never commit real financial data or secrets;
- permanent implementation artifacts use responsibility-based names, not planning-stage/work-item numbers;
- a change is complete only when applicable GitHub CI passes on the exact candidate commit.
