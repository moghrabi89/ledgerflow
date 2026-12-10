using LedgerFlow.Domain.Privacy;

namespace LedgerFlow.Application.Documents;

public sealed record DocumentEvidenceGovernanceOptions(
    string RetentionPolicyKey,
    DataClassification BaselineClassification,
    DataClassification PartyLinkedClassification);

public enum DocumentEvidenceGovernanceProvisionStatus
{
    Success = 0,
    UnsupportedRecordType = 1,
    SourceNotFound = 2,
    SourceNotEligible = 3,
    PolicyUnavailable = 4,
    Conflict = 5
}

public sealed record DocumentEvidenceGovernanceProvisionResult(
    DocumentEvidenceGovernanceProvisionStatus Status,
    LinkedRecordEvidencePolicy? Policy,
    IReadOnlyList<string> Errors);

public interface IDocumentEvidenceGovernanceProvisioner
{
    Task<DocumentEvidenceGovernanceProvisionResult> EnsureAsync(
        DocumentEvidenceActor actor,
        string recordType,
        long recordId,
        CancellationToken cancellationToken);
}
