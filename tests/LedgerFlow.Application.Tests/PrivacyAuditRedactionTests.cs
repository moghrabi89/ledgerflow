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

    [Fact]
    public void RedactionScrubsPartyIdentifiersSecretsAndPayrollCompensationFields()
    {
        var entry = Event(
            "PARTY_UPDATED",
            "Updated party profile",
            """
            {
              "PartyCode": "CUST-001",
              "NationalOrCompanyNo": "9981023456",
              "TaxRegistrationNo": "178945612",
              "BuyerIdentifierValue": "NIN-9981023456",
              "ApiKey": "live-api-key-value",
              "PrivateKey": "pem-private-key",
              "ConnectionString": "Server=db;Database=lf",
              "Cookie": "sid=abc123",
              "DpapiPayload": "dpapi:xyz",
              "AuthorizationHeader": "Bearer tok-123",
              "BaseSalary": 1500.000,
              "GrossSalary": 1850.000,
              "NetPay": 1625.500
            }
            """);

        var redacted = PrivacyAuditRedaction.Redact(entry);

        Assert.NotNull(redacted.AfterJson);
        Assert.Contains("CUST-001", redacted.AfterJson, StringComparison.Ordinal);
        Assert.DoesNotContain("9981023456", redacted.AfterJson, StringComparison.Ordinal);
        Assert.DoesNotContain("178945612", redacted.AfterJson, StringComparison.Ordinal);
        Assert.DoesNotContain("live-api-key-value", redacted.AfterJson, StringComparison.Ordinal);
        Assert.DoesNotContain("pem-private-key", redacted.AfterJson, StringComparison.Ordinal);
        Assert.DoesNotContain("Server=db", redacted.AfterJson, StringComparison.Ordinal);
        Assert.DoesNotContain("sid=abc123", redacted.AfterJson, StringComparison.Ordinal);
        Assert.DoesNotContain("dpapi:xyz", redacted.AfterJson, StringComparison.Ordinal);
        Assert.DoesNotContain("Bearer tok-123", redacted.AfterJson, StringComparison.Ordinal);
        Assert.DoesNotContain("1500", redacted.AfterJson, StringComparison.Ordinal);
        Assert.DoesNotContain("1850", redacted.AfterJson, StringComparison.Ordinal);
        Assert.DoesNotContain("1625", redacted.AfterJson, StringComparison.Ordinal);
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
