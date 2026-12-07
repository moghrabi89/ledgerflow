# System Capacity Baseline

LedgerFlow hardening measures representative capacity under declared data and concurrency conditions. This is an evidence baseline, not an invented SLA.

## Scope

The baseline complements the existing report-specific performance evidence. Together they cover the performance scenarios required by the implementation plan:

- Account lookup;
- Party lookup;
- Manual Journal posting;
- Receipt Voucher posting;
- Payment Voucher posting;
- General Ledger query path;
- Trial Balance and statements through the existing report baseline;
- representative concurrent user activity.

## Declared workload

The SQL integration baseline uses SQL Server 2025 Express and creates:

- 5,000 Posted Journals;
- 10,000 Posted Journal lines;
- 100 report Parties;
- 2,000 additional lookup Accounts;
- 2,000 additional lookup Parties;
- three measured executions after warm-up for each sequential capacity operation;
- eight concurrent read clients sharing the same singleton-style store instances;
- six concurrent financial writes: two Manual Journals, two Receipts and two Payments.

The concurrent clients perform Account lookup, Party lookup, General Ledger reads and Customer statement reads while the financial writes execute.

## Measurements

The test records:

- min / median / max application-observed operation time;
- tagged SQL execution count;
- tagged SQL total elapsed time;
- tagged SQL logical reads;
- process CPU time for the concurrent workload;
- process working-set snapshots;
- managed-memory snapshots;
- database file size;
- configured read-client and financial-write concurrency;
- deadlock-victim and timeout-failure counts for the successful workload.

No arbitrary maximum latency or memory number is treated as a requirement. A future performance regression must be evaluated against an equivalent declared workload and the exact GitHub Actions artifact.

## DbContext lifetime verification

The API registers the EF-backed stores as singleton services, but the stores hold configuration/connection material rather than a live EF DbContext and create/dispose a context per operation.

The capacity test therefore uses the same store instances across concurrent operations and also inspects those instances to reject a captured DbContext field. This specifically guards against EF's cross-thread "second operation on this context" class of lifetime defect without weakening the singleton API composition model.

## SQL evidence

Account and Party search queries carry stable query tags:

- `LedgerFlow.Accounting.SearchAccounts`
- `LedgerFlow.Parties.SearchParties`

Report queries already use `LedgerFlow.Reporting.*` tags.

The SQL integration test reads `sys.dm_exec_query_stats` for the isolated capacity database and records tagged execution counts, elapsed time and logical reads in the evidence artifact.

## Artifact

The test writes:

`artifacts/system-capacity/system-capacity-baseline.json`

The existing SQL persistence evidence upload captures this artifact on GitHub Actions, binding the measurement to the exact candidate commit.

## Optimization policy

The optimization order remains:

`correct query -> correct index -> inspect plan -> optimize projection -> measure again`.

The earlier report baseline recorded missing-index suggestions around JournalEntry company/date/status access. This hardening batch does not add a speculative migration solely from a suggestion. An index change is justified only when the representative capacity evidence demonstrates a material bottleneck and the same workload verifies the improvement.

## Closure interpretation

A passing capacity test proves that the declared workload completes with accounting correctness intact, no observed timeout/deadlock victim, and no shared-DbContext lifetime failure. It does not claim infinite scale, a production SLA, or proof against every possible memory leak. CPU, memory, SQL and database-size values are retained as regression evidence for later acceptance and production tuning.
