# Report Performance Baseline

LedgerFlow measures official report read models against a declared SQL Server workload rather than inventing an arbitrary latency requirement.

## Representative workload

The automated SQL Server integration baseline uses:

- SQL Server 2025 Express, matching the declared production major-version family.
- one company;
- three posting accounts: Bank, Accounts Receivable Control, Accounts Payable Control;
- 100 Parties: 50 Customers and 50 Suppliers;
- 5,000 Posted Journals distributed across one fiscal year;
- 10,000 Posted Journal lines;
- JOD business movement values with three-decimal meaning;
- one warm-up execution for every measured report family;
- three measured executions after warm-up.

The workload covers:

- General Journal;
- General Ledger / Account Statement query path;
- Trial Balance;
- Customer Statement;
- Supplier Statement;
- Accounts Receivable reconciliation;
- Accounts Payable reconciliation.

Concurrency and write-path capacity are intentionally not claimed by this report-specific baseline. They are covered separately by the system capacity baseline in `docs/testing/system-capacity-baseline.md`, while this document remains the report-query reference baseline.

## Measurement policy

The project execution plan requires timings and query plans under declared representative data volume and explicitly rejects arbitrary benchmark numbers as requirements.

Accordingly, this baseline is an evidence baseline, not an SLA:

1. every workload query must complete successfully;
2. accounting invariants must remain correct under the workload;
3. AR/AP reconciliation must remain exact;
4. Trial Balance debit and credit totals must remain exact;
5. SQL query plans for tagged report queries must be captured;
6. measured min/median/max timings are recorded as GitHub Actions evidence for the exact commit;
7. a future material regression is evaluated against this recorded baseline under equivalent declared conditions.

## Evidence

The SQL Server integration test writes:

`artifacts/report-performance/report-performance-baseline.json`

and captured cached plans as:

`artifacts/report-performance/plan-*.sqlplan`

with corresponding SQL text:

`artifacts/report-performance/query-*.sql`

These are uploaded inside the existing `database-persistence-evidence` GitHub Actions artifact and are tied to the exact workflow commit.

## Measured calibration

A GitHub Actions calibration run on the declared workload recorded the following median durations:

| Report path | Result volume | Median |
|---|---:|---:|
| General Journal | 10,000 lines | 122.969 ms |
| General Ledger | 5,000 lines | 77.068 ms |
| Trial Balance | 3 account rows | 16.970 ms |
| Customer Statement | 50 lines | 7.961 ms |
| Supplier Statement | 50 lines | 9.088 ms |
| AR reconciliation | 1 control-account row | 24.000 ms |
| AP reconciliation | 1 control-account row | 20.040 ms |

The same run captured 14 tagged SQL query plans. SQL Server emitted missing-index suggestions primarily for JournalEntry Company/date/status access paths and one lower-impact JournalEntryLine projection. The measured workload nevertheless completed with low latency and exact accounting results, so this reporting stage does not introduce a speculative schema migration. Those plan signals remain explicit input to the system capacity baseline. No schema/index migration is introduced merely because SQL Server emitted a suggestion; any future index change requires measured evidence showing that the representative workload benefits after accounting correctness and concurrency behavior remain intact.

The final closure authority is the GitHub Actions artifact from the exact accepted commit/main SHA. Its JSON timing record and captured `.sqlplan` files supersede this calibration table if runner variance changes the measured values.
