# Financial Posting Reliability Validation

This document records the implementation and verification contract for the financial reliability work that hardens Manual Journal posting and reversal. Exact candidate SHA, GitHub Actions workflow runs, test counts, owner sign-off and residual-risk statement are retained in the final pull-request closure evidence so the evidence refers to the exact commit that passed the closure gate.

## Command idempotency hardening

Concurrent retries can cross the application preparation boundary. A retry may observe no durable command outcome, then another identical retry can commit before the first retry finishes lifecycle/master-data preparation. Manual Journal posting therefore re-resolves the same CommandId and canonical request material before returning a preparation failure. If the identical command completed during that window, the durable successful outcome wins; different material remains a stable conflict. This closes the pre-transaction race without weakening lifecycle, rowversion, validation, or accounting rules.

**Objective:** prevent duplicate financial effects when a financial command is retried.

**Inputs / prerequisite baseline:** Manual Journal posting, SQL Server `rowversion`, `core.CommandExecution`, server-side Journal numbering and the accepted idempotent-financial-command ADR.

**Requirements covered:** REL-001, REL-002, AUD-001.

**Implementation tasks:** versioned canonical request hash; company-scoped CommandId locking; durable successful outcome persisted in the same transaction as the financial effect; same-material retry recovery; different-material rejection.

**Database impact:** no schema change. Existing `core.CommandExecution` stores request hash, command state and durable result payload.

**API impact:** command outcome lookup is exposed through `GET /api/v1/commands/{commandId}` and is scoped to the creating user.

**Desktop impact:** ambiguous posting failures query the durable command outcome and only retry the exact same request when no committed result exists.

**Security impact:** command-result lookup does not disclose another user's result; server-side posting permissions remain mandatory.

**Audit impact:** `JOURNAL_POSTED` is part of the same financial transaction.

**Documentation impact:** ADR-013 and requirements traceability are maintained.

**Tests required:** application, API and SQL same-command recovery; different-material conflict; creator-scoped outcome lookup.

**Artifacts produced:** financial-command service/store, API contract and endpoint, desktop recovery path, automated tests.

**Known risks:** a process/network failure can still make the caller uncertain temporarily, but cannot create a second committed effect when the same command material is retried.

**Closure evidence:** retained on the stage pull request against the exact closure candidate.

**Posting effect:** one Draft Manual Journal becomes one Posted Journal.

**Debit/Credit transformation:** posting preserves validated Journal lines; no second posting is generated on retry.

**Period rule:** posting is revalidated against the persisted eligible period.

**Party/control-account rule:** posting revalidates Account and Party/control-account eligibility at persistence time.

**Numbering rule:** one server-side JV number is consumed only by a committed posting.

**Idempotency rule:** same CommandId + same material returns the original durable result; different material is rejected.

**Reversal behavior:** reversal is a separate financial command with its own canonical material hash and durable outcome.

**Report effect:** only committed Posted Journal lines enter the ledger projection.

**Reconciliation effect:** one command maps to one committed financial effect and one attributable audit event.

**Failure/rollback behavior:** an uncommitted transaction cannot leave a successful durable command result.

## Ambiguous transport recovery

**Objective:** recover a committed posting after the caller loses the response or an HTTP timeout occurs after dispatch while preserving explicit caller cancellation.

**Inputs / prerequisite baseline:** durable command outcome and command-result API.

**Requirements covered:** REL-001.

**Implementation tasks:** recover committed result after ambiguous transport failure; classify network failures and non-caller timeout/cancellation as recoverable ambiguity; preserve explicit caller cancellation without automatic recovery; safe exact-request retry only when no durable result exists; explicit unknown-outcome exception when neither result nor safe retry can be confirmed.

**Database impact:** no schema change.

**API impact:** read-only command outcome endpoint.

**Desktop impact:** ambiguous transport recovery is implemented consistently in the Journal, Receipt and Payment API clients for posting and Voucher reversal flows.

**Security impact:** authenticated creator-only command result.

**Audit impact:** no additional audit event is created by outcome lookup or retry recovery.

**Documentation impact:** ADR-013.

**Tests required:** lost-response and timeout client integration, committed-result recovery, exact same-command retry behavior, and caller-cancellation non-recovery.

**Artifacts produced:** desktop recovery logic and API tests.

**Known risks:** prolonged database/API unavailability can delay recovery; a caller may still receive an explicit unknown-outcome result when the durable lookup cannot be reached; neither condition authorizes a new command identity.

**Closure evidence:** retained on the stage pull request against the exact closure candidate.

**Posting effect:** no duplicate posting.

**Debit/Credit transformation:** unchanged original committed effect.

**Period rule:** recovery reads the committed result and does not repost into a new period.

**Party/control-account rule:** no new validation state can alter the already committed result.

**Numbering rule:** the original JV number is returned.

**Idempotency rule:** the original CommandId is authoritative.

**Reversal behavior:** independent reversal commands follow the same durable-outcome principle.

**Report effect:** unchanged.

**Reconciliation effect:** one committed command remains one posting.

**Failure/rollback behavior:** committed result is recoverable after network loss or non-caller timeout; caller-requested cancellation remains cancellation; unknown state is surfaced explicitly rather than guessed.

## Sequence concurrency

**Objective:** prove that simultaneous posting cannot duplicate official Journal numbers or financial effects.

**Inputs / prerequisite baseline:** Serializable posting transaction, `UPDLOCK, HOLDLOCK`, unique DocumentSequence and Journal-number indexes.

**Requirements covered:** ACC-006, REL-001.

**Implementation tasks:** simultaneous distinct postings against one JV sequence and simultaneous retries of one command.

**Database impact:** no schema change.

**API impact:** none.

**Desktop impact:** none.

**Security impact:** none beyond existing posting permission.

**Audit impact:** one posting audit per committed Journal.

**Documentation impact:** server-side number-allocation ADR.

**Tests required:** SQL Server concurrency stress for unique contiguous numbering and single-effect same-command convergence.

**Artifacts produced:** concurrency integration tests.

**Known risks:** database-level contention can serialize callers under load; correctness takes precedence over throughput for official number allocation.

**Closure evidence:** retained on the stage pull request against the exact closure candidate.

**Posting effect:** each distinct valid command commits once.

**Debit/Credit transformation:** each Journal remains balanced.

**Period rule:** unchanged.

**Party/control-account rule:** unchanged.

**Numbering rule:** no duplicate official number; sequence state equals committed allocations.

**Idempotency rule:** concurrent same-command requests converge on one effect.

**Reversal behavior:** reversal uses a separate RX sequence under the same transactional discipline.

**Report effect:** only committed effects appear.

**Reconciliation effect:** aggregate posted debits equal aggregate posted credits.

**Failure/rollback behavior:** uncommitted allocations do not survive transaction rollback.

## Reversal engine

**Objective:** correct a Posted Journal without mutating the original financial evidence.

**Inputs / prerequisite baseline:** immutable Posted Journal, fiscal-period eligibility, reversal linkage and unique reversal index.

**Requirements covered:** ACC-002, ACC-005, ACC-008, REL-002, AUD-001.

**Implementation tasks:** `POST /api/v1/journals/{id}/reverse`; required reason; eligible reversal date; exact opposite lines; one reversal per original in V1; RX allocation; durable command outcome.

**Database impact:** no schema change; existing reversal linkage, reason and DocumentSequence structures are used.

**API impact:** reversal endpoint and response contract.

**Desktop impact:** no dedicated reversal UI is introduced by this reliability stage.

**Security impact:** reversal requires server-side Journal posting permission.

**Audit impact:** attributable `JOURNAL_REVERSED` event commits atomically with the reversal.

**Documentation impact:** ADR-007 and requirements traceability.

**Tests required:** application/API/SQL reversal tests, original immutability, exact line opposition, second-reversal rejection and locked-period rejection.

**Artifacts produced:** reversal application/store/API contracts and tests.

**Known risks:** V1 intentionally rejects reversal of a reversal; further correction requires a governed future accounting workflow.

**Closure evidence:** retained on the stage pull request against the exact closure candidate.

**Posting effect:** a new Posted Reversal Journal is created; the original stays unchanged.

**Debit/Credit transformation:** each original Debit becomes reversal Credit and each original Credit becomes reversal Debit.

**Period rule:** reversal posts only to an eligible unlocked period and is revalidated inside the transaction.

**Party/control-account rule:** historical Account/Party identity is reproduced from the committed original rather than blocked by later deactivation.

**Numbering rule:** dedicated server-side `RX-YYYY-NNNNNN` sequence.

**Idempotency rule:** reversal has its own canonical command material and durable outcome.

**Reversal behavior:** one committed reversal per original in V1; reversal Journals are not themselves valid reversal sources in V1.

**Report effect:** original and reversal both remain Posted evidence, producing a net correcting effect.

**Reconciliation effect:** reversal totals exactly oppose the original totals.

**Failure/rollback behavior:** Journal, RX sequence, audit and command outcome are one transaction.

## Transaction fault injection

**Objective:** prove transaction atomicity and recovery at controlled failure checkpoints instead of inferring it from code structure.

**Inputs / prerequisite baseline:** idempotent posting/reversal transactions and real SQL Server integration environment.

**Requirements covered:** REL-001, REL-002, AUD-001, ACC-006, ACC-008.

**Implementation tasks:** optional no-op production fault-injection seam; checkpoints before sequence allocation, after sequence allocation before Journal write, after Journal write before AuditEvent, before commit, and after commit before response.

**Database impact:** no schema or migration change. Some checkpoints deliberately occur after `SaveChanges` inside an open transaction so rollback evidence covers database writes that were actually issued.

**API impact:** no public fault endpoint or configuration surface is exposed.

**Desktop impact:** none.

**Security impact:** the injector is constructor-injected infrastructure and defaults to no-op; no remote caller can activate it through the API.

**Audit impact:** pre-commit failures leave no posting/reversal audit; post-commit response loss retains exactly one attributable audit event.

**Documentation impact:** ADR-013, requirements traceability and this validation record.

**Tests required:** all four pre-commit posting checkpoints; post-commit/pre-response recovery; reversal pre-commit rollback.

**Artifacts produced:** `JournalTransactionFaultInjection` contract and SQL integration tests.

**Known risks:** injected exceptions model controlled process-layer faults, not every possible SQL Server host or storage failure mode; transaction atomicity for the covered write boundaries is verified against the real CI SQL Server engine.

**Closure evidence:** final exact-SHA GitHub Actions evidence is recorded on the stage pull request.

**Posting effect:** no partial posting before commit; exactly one posting after committed response loss.

**Debit/Credit transformation:** no partial financial effect survives pre-commit fault.

**Period rule:** unchanged and still revalidated.

**Party/control-account rule:** unchanged and still revalidated.

**Numbering rule:** no sequence consumption survives pre-commit rollback; committed response loss retains one allocation.

**Idempotency rule:** committed result is recoverable using the original CommandId and material.

**Reversal behavior:** injected pre-commit reversal failure rolls back reversal Journal, RX allocation, audit and command state.

**Report effect:** no uncommitted lines become reportable.

**Reconciliation effect:** no partial posting/reversal can disturb ledger balance.

**Failure/rollback behavior:** all pre-commit checkpoints roll back; post-commit checkpoint recovers the original outcome without duplicate posting.
