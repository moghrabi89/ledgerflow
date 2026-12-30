using LedgerFlow.Contracts.Privacy;

namespace LedgerFlow.Desktop.Services;

public interface IPrivacyGovernanceApiClient
{
    void SetAccessToken(string? token);

    Task<IReadOnlyList<PrivacyRetentionPolicyResponse>> ListRetentionPoliciesAsync(
        CancellationToken cancellationToken = default);

    Task<PrivacyRetentionPolicyResponse> CreateRetentionPolicyAsync(
        CreatePrivacyRetentionPolicyRequest request,
        CancellationToken cancellationToken = default);

    Task<PrivacyLegalHoldResponse> PlaceLegalHoldAsync(
        PlacePrivacyLegalHoldRequest request,
        CancellationToken cancellationToken = default);

    Task<PrivacyLegalHoldResponse> ReleaseLegalHoldAsync(
        long legalHoldId,
        ReleasePrivacyLegalHoldRequest request,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PrivacyNoticeVersionResponse>> ListNoticeVersionsAsync(
        CancellationToken cancellationToken = default);

    Task<PrivacyNoticeVersionResponse> CreateNoticeVersionAsync(
        CreatePrivacyNoticeVersionRequest request,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PrivacyProcessingActivityResponse>> ListProcessingActivitiesAsync(
        CancellationToken cancellationToken = default);

    Task<PrivacyProcessingActivityResponse> CreateProcessingActivityAsync(
        CreatePrivacyProcessingActivityRequest request,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PrivacyConsentResponse>> ListConsentsAsync(
        string subjectType,
        long subjectId,
        CancellationToken cancellationToken = default);

    Task<PrivacyConsentResponse> GrantConsentAsync(
        GrantPrivacyConsentRequest request,
        CancellationToken cancellationToken = default);

    Task<PrivacyConsentResponse> WithdrawConsentAsync(
        long consentId,
        WithdrawPrivacyConsentRequest request,
        CancellationToken cancellationToken = default);

    Task<PrivacySubjectRequestPageResponse> SearchSubjectRequestsAsync(
        string? status = null,
        int page = 1,
        int pageSize = 100,
        CancellationToken cancellationToken = default);

    Task<PrivacySubjectRequestResponse> GetSubjectRequestAsync(
        long requestId,
        CancellationToken cancellationToken = default);

    Task<PrivacySubjectRequestResponse> CreateSubjectRequestAsync(
        CreatePrivacySubjectRequestRequest request,
        CancellationToken cancellationToken = default);

    Task<PrivacySubjectRequestResponse> StartSubjectRequestReviewAsync(
        long requestId,
        ReviewPrivacySubjectRequestRequest request,
        CancellationToken cancellationToken = default);

    Task<PrivacySubjectRequestResponse> DecideSubjectRequestAsync(
        long requestId,
        DecidePrivacySubjectRequestRequest request,
        CancellationToken cancellationToken = default);

    Task<PrivacySubjectRequestResponse> CompleteSubjectRequestAsync(
        long requestId,
        CompletePrivacySubjectRequestRequest request,
        CancellationToken cancellationToken = default);

    Task<PrivacyIncidentPageResponse> SearchIncidentsAsync(
        string? status = null,
        int page = 1,
        int pageSize = 100,
        CancellationToken cancellationToken = default);

    Task<PrivacyIncidentResponse> GetIncidentAsync(
        long incidentId,
        CancellationToken cancellationToken = default);

    Task<PrivacyIncidentResponse> CreateIncidentAsync(
        CreatePrivacyIncidentRequest request,
        CancellationToken cancellationToken = default);

    Task<PrivacyIncidentResponse> AssessIncidentAsync(
        long incidentId,
        AssessPrivacyIncidentRequest request,
        CancellationToken cancellationToken = default);

    Task<PrivacyIncidentResponse> RecordIncidentNotificationsAsync(
        long incidentId,
        RecordPrivacyIncidentNotificationsRequest request,
        CancellationToken cancellationToken = default);

    Task<PrivacyIncidentResponse> CloseIncidentAsync(
        long incidentId,
        ClosePrivacyIncidentRequest request,
        CancellationToken cancellationToken = default);
}
