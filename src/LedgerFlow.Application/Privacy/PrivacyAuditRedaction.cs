using System.Text.Json.Nodes;
using LedgerFlow.Application.Audit;

namespace LedgerFlow.Application.Privacy;

public static class PrivacyAuditRedaction
{
    private const string RedactedValue = "[REDACTED]";
    private const string InvalidPayloadValue = "[REDACTED_UNPARSEABLE_PAYLOAD]";

    public static AuditQueryPage Redact(AuditQueryPage page)
    {
        ArgumentNullException.ThrowIfNull(page);
        return page with
        {
            Items = page.Items.Select(Redact).ToArray()
        };
    }

    public static AuditEventSnapshot Redact(AuditEventSnapshot entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var privacyEvent = entry.EventType.StartsWith("PRIVACY_", StringComparison.Ordinal);
        return entry with
        {
            Reason = privacyEvent && entry.Reason is not null
                ? RedactedValue
                : entry.Reason,
            BeforeJson = RedactJson(entry.BeforeJson),
            AfterJson = RedactJson(entry.AfterJson)
        };
    }

    public static string? RedactJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return json;
        }

        try
        {
            var node = JsonNode.Parse(json);
            if (node is null)
            {
                return InvalidPayloadValue;
            }

            RedactNode(node);
            return node.ToJsonString();
        }
        catch (System.Text.Json.JsonException)
        {
            return InvalidPayloadValue;
        }
    }

    private static void RedactNode(JsonNode node)
    {
        if (node is JsonObject obj)
        {
            foreach (var property in obj.ToArray())
            {
                if (IsSensitiveKey(property.Key))
                {
                    obj[property.Key] = RedactedValue;
                }
                else if (property.Value is not null)
                {
                    RedactNode(property.Value);
                }
            }

            return;
        }

        if (node is JsonArray array)
        {
            foreach (var child in array)
            {
                if (child is not null)
                {
                    RedactNode(child);
                }
            }
        }
    }

    private static bool IsSensitiveKey(string key)
    {
        var normalized = new string(
            key.Where(char.IsLetterOrDigit)
                .Select(char.ToLowerInvariant)
                .ToArray());

        return normalized.Contains("password", StringComparison.Ordinal) ||
            normalized.Contains("secret", StringComparison.Ordinal) ||
            normalized.Contains("token", StringComparison.Ordinal) ||
            normalized.Contains("credential", StringComparison.Ordinal) ||
            normalized.Contains("nationalid", StringComparison.Ordinal) ||
            normalized.Contains("nationalno", StringComparison.Ordinal) ||
            normalized.Contains("nationalorcompanyno", StringComparison.Ordinal) ||
            normalized.Contains("taxregistrationno", StringComparison.Ordinal) ||
            normalized.Contains("buyeridentifiervalue", StringComparison.Ordinal) ||
            normalized.Contains("apikey", StringComparison.Ordinal) ||
            normalized.Contains("privatekey", StringComparison.Ordinal) ||
            normalized.Contains("connectionstring", StringComparison.Ordinal) ||
            normalized.Contains("cookie", StringComparison.Ordinal) ||
            normalized.Contains("dpapi", StringComparison.Ordinal) ||
            normalized.Contains("authorization", StringComparison.Ordinal) ||
            normalized.Contains("basesalary", StringComparison.Ordinal) ||
            normalized.Contains("grosssalary", StringComparison.Ordinal) ||
            normalized.Contains("netpay", StringComparison.Ordinal) ||
            normalized.Contains("iban", StringComparison.Ordinal) ||
            normalized.Contains("bankaccount", StringComparison.Ordinal) ||
            normalized.Contains("email", StringComparison.Ordinal) ||
            normalized.Contains("phone", StringComparison.Ordinal) ||
            normalized.Contains("mobile", StringComparison.Ordinal) ||
            normalized.Contains("address", StringComparison.Ordinal) ||
            normalized.Contains("subjectid", StringComparison.Ordinal) ||
            normalized.Contains("evidencereference", StringComparison.Ordinal) ||
            normalized.Contains("contactreference", StringComparison.Ordinal);
    }
}
