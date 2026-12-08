# Quality Engineering Gates

## Purpose

This control defines the repository-level quality baseline used before ERP product surface area expands. It complements accounting acceptance evidence; code coverage never substitutes for financial correctness, reconciliation, recovery, security or professional review.

## Coverage model

The environment-independent test graph is executed once under `dotnet-coverage`, producing Cobertura evidence under `artifacts/coverage/`. The gate measures production source under `src/`.

Critical modules for the initial baseline are:

- `LedgerFlow.Domain`
- `LedgerFlow.Application`

The strategic targets are:

| Metric | Target |
|---|---:|
| Overall line | 80% |
| Overall branch | 70% |
| Critical line | 90% |
| Critical branch | 85% |

The controlled baseline measurement produced:

| Metric | Measured baseline | Enforced non-regression floor | Strategic target |
|---|---:|---:|---:|
| Overall line | 45.6946% | 45.5% | 80% |
| Overall branch | 38.4218% | 38.3% | 70% |
| Critical line | 80.9817% | 80.8% | 90% |
| Critical branch | 65.9735% | 65.8% | 85% |

The enforced floors are deliberately close to the measured baseline so coverage cannot materially regress. They do not replace the strategic targets. Subsequent quality-engineering work is expected to close the target gaps before the overall quality-engineering stage is closed.

## GitHub Actions supply-chain pinning

Third-party actions are pinned to full reviewed commit SHAs. The current `v4` tag resolutions were verified through GitHub on 2026-12-08:

| Action | Reviewed commit SHA |
|---|---|
| `actions/checkout` | `11d5960a326750d5838078e36cf38b85af677262` |
| `actions/setup-dotnet` | `67a3573c9a986a3f9c594539f4ab511d57bb3ce9` |
| `actions/upload-artifact` | `ea165f8d65b6e75b540449e92b4886f43607fa02` |
| `actions/download-artifact` | `d3f86a106a0bac45b974a628896c90dbdf5c8093` |

`tools/validate_action_pins.py` fails governance validation when a third-party workflow action is not pinned to a full 40-character commit SHA.

## Existing controls retained

The quality baseline does not weaken existing controls:

- warnings remain errors;
- NuGet audit remains enabled;
- locked restores remain mandatory;
- format/analyzer verification remains mandatory;
- SQL persistence/recovery rehearsal remains mandatory;
- deployment rehearsal remains an exact-SHA CI job;
- governance and CodeQL remain required closure evidence.

## Batch boundary

This baseline batch establishes coverage collection/enforcement infrastructure and GitHub Actions pinning only. Mutation testing, property-based financial invariants, fault/concurrency suites, fuzzing, migration rollback expansion, performance-regression gates, SBOM generation, and Desktop-specific quality expansion remain subsequent controlled batches.

## Environment boundary

The connected execution environment does not provide a local .NET SDK, so no local .NET build/test claim is made. Static repository validation is performed before commit; executable .NET, SQL persistence and deployment-rehearsal evidence is obtained from GitHub Actions on the exact candidate SHA.

## Closure state

The repository coverage gate and GitHub Actions pinning policy are active in this candidate. This baseline control is complete only when the exact final candidate SHA passes Build/Test, Governance and CodeQL. The broader quality-engineering stage remains open for the advanced testing, performance, SBOM and Desktop-quality work described above.

## Advanced risk gate

The second controlled quality-engineering batch promotes the existing SQL concurrency and deterministic financial fault-injection suites into an explicit required policy and adds deterministic generative property tests plus malformed-input API fuzz tests.

The required risk families are:

- generated balanced/unbalanced Journal monetary invariants;
- generated Receipt/Payment allocation total and JOD precision invariants;
- generated financial CommandId request-hash determinism, material sensitivity and command-type separation;
- concurrent distinct financial posts allocating unique official numbers;
- concurrent same-command execution producing one financial effect;
- every pre-commit financial fault checkpoint rolling back partial state;
- committed response-loss recovery returning the durable outcome without duplicate effect;
- malformed financial API payloads failing closed with client errors rather than server failures.

These controls reuse the production SQL Server integration path for concurrency/fault behavior. No alternate in-memory accounting implementation is introduced.

## Mutation, rollback, performance and SBOM gates

The release-quality gate now includes deterministic mutation testing for the accounting rules that exist in the current product. The mutation policy is deliberately targeted rather than pretending to provide whole-program mutation adequacy. It requires every curated mutant to compile and to be killed by the selected tests. Tax, FX and valuation mutation targets become mandatory when their production modules are introduced.

Migration assurance now produces both the reviewed idempotent forward script and a controlled latest-to-previous rollback script. The existing SQL integration test continues to execute upgrade, rollback and reapply behavior against SQL Server, while CI additionally rejects unexpected table-drop/truncate operations in the controlled rollback script.

Performance regression is enforced against the exact declared representative workload. The baseline values come from the accepted quality-engineering CI evidence captured on 2026-12-08. Because hosted-runner timing is noisy, the policy uses explicit regression multipliers rather than treating calibration timings as an SLA. Deadlocks and timeout failures remain hard zero-tolerance conditions.

Release CI also generates a CycloneDX 1.6 SBOM from the resolved NuGet dependency graph. The SBOM is bound to the exact candidate Git SHA and the controlled LedgerFlow release version and is uploaded with the release-candidate artifacts.

## Frontend and final release-gate closure

The final P17 batch turns the desktop quality expectations into executable repository gates. Every current Desktop ViewModel must have an executable behavior-test class, navigation rejects blank and unknown destinations without mutating navigation state, and the shell's English/Arabic resource dictionaries must have exact key parity with no blank values. The default shell now consumes the English resource dictionary; full runtime language switching and complete feature-view migration remain P22 scope and are not claimed by P17.

The repository also moved the reviewed GitHub Actions to Node 24 generations while retaining full-SHA pinning: checkout v6, setup-dotnet v5, upload-artifact v6 and download-artifact v7. A runtime-policy validator prevents silent regression to an unreviewed action SHA.

Release topology is now checked as code: deployment-rehearsal must depend on both build-test and persistence-sql, and the coverage, advanced-risk, mutation, performance, SBOM and frontend validators must remain registered in CI. High/Critical NuGet advisories remain warnings-as-errors and application warnings remain errors.

P17 closes the engineering-gate foundation. The recommended 80/70/90/85 coverage targets remain strategic targets rather than being misrepresented as achieved; current enforced floors continue to prevent regression while later ERP stages add tests and raise coverage.

Workflow evidence uploads use replacement-safe artifact semantics so a controlled GitHub Actions job rerun cannot feed stale evidence from an earlier failed attempt into deployment-rehearsal.
