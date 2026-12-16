using LedgerFlow.Application.Audit;
using LedgerFlow.Application.Privacy;

namespace LedgerFlow.Application.Tests;

public sealed class PrivacyAuditRedactionTests
{
    [Fact]
    public void RedactionRemovesNestedSensitiveAuditPayloadValues()
    {
        var entry = Event(
            "PRIVACY_SUBJECT_REQUEST_BLOCKED",
            "Sensitive reason",
            """{"SubjectId":42,"Nested":{"Email":"person@example.test","Safe":"visible"}}""");

        var redacted = PrivacyAuditRedaction.Redact(entry);

        Assert.Equal("[REDACTED]", redacted.Reason);
        Assert.DoesNotContain("42", redacted.AfterJson, StringComparison.Ordinal);
        Assert.DoesNotContain("person@example.test", redacted.AfterJson, StringComparison.Ordinal);
        Assert.Contains("visible", redacted.AfterJson, StringComparison.Ordinal);
    }

    [Fact]
    public void InvalidJsonFailsClosedInsteadOfReturningRawPayload()
    {
        var redacted = PrivacyAuditRedaction.RedactJson("{sensitive-unparseable");

        Assert.Equal("[REDACTED_UNPARSEABLE_PAYLOAD]", redacted);
    }


    [Fact]
    public void PageRedactionPreservesNonPrivacyReasonAndRedactsSensitiveArrays()
    {
        IReadOnlyList<AuditEventSnapshot> entries =
        [
            Event(
                "USER_UPDATED",
                "Administrative update",
                """{"Items":[{"Phone":"+962700000000"},{"Safe":"ok"}]}""")
        ];
        var page = new AuditQueryPage(entries, null);

        var redacted = PrivacyAuditRedaction.Redact(page);
        var item = Assert.Single(redacted.Items);

        Assert.Equal("Administrative update", item.Reason);
        Assert.DoesNotContain("+962700000000", item.AfterJson, StringComparison.Ordinal);
        Assert.Contains("ok", item.AfterJson, StringComparison.Ordinal);
    }

    [Fact]
    public void EmptyAuditJsonIsPreservedWithoutFabricatingPayload()
    {
        Assert.Null(PrivacyAuditRedaction.RedactJson(null));
        Assert.Equal("", PrivacyAuditRedaction.RedactJson(""));
    }

    private static AuditEventSnapshot Event(
        string eventType,
        string reason,
        string afterJson) =>
        new(
            1,
            1,
            18,
            eventType,
            "PrivacySubjectRequest",
            9,
            null,
            new DateTime(2026, 12, 9, 18, 0, 0, DateTimeKind.Utc),
            null,
            Guid.Parse("f5da3b91-5c18-441b-b5ac-1e68e113b0ac"),
            reason,
            null,
            afterJson);
}
