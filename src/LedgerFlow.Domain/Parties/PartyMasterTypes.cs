namespace LedgerFlow.Domain.Parties;

public enum PartyType : byte
{
    Customer = 1,
    Supplier = 2,
    Both = 3
}

public sealed record PartyDefinition(
    string PartyCode,
    PartyType PartyType,
    string NameEn,
    string? NameAr,
    string? TaxRegistrationNo,
    string? NationalOrCompanyNo,
    string? Address,
    string? Phone,
    string? Email,
    long? DefaultReceivableAccountId,
    long? DefaultPayableAccountId,
    string? Notes);

public static class PartyMasterRules
{
    public static IReadOnlyList<string> Validate(PartyDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);

        var errors = new List<string>();

        ValidateRequired(definition.PartyCode, 50, "PartyCode", errors);
        ValidateRequired(definition.NameEn, 200, "NameEn", errors);
        ValidateOptional(definition.NameAr, 200, "NameAr", errors);
        ValidateOptional(definition.TaxRegistrationNo, 50, "TaxRegistrationNo", errors);
        ValidateOptional(definition.NationalOrCompanyNo, 50, "NationalOrCompanyNo", errors);
        ValidateOptional(definition.Address, 500, "Address", errors);
        ValidateOptional(definition.Phone, 50, "Phone", errors);
        ValidateOptional(definition.Email, 254, "Email", errors);
        ValidateOptional(definition.Notes, 1000, "Notes", errors);

        if (!Enum.IsDefined(definition.PartyType))
        {
            errors.Add("PartyType is invalid.");
        }

        if (definition.PartyType == PartyType.Customer &&
            definition.DefaultPayableAccountId is not null)
        {
            errors.Add("A Customer cannot declare a default payable account.");
        }

        if (definition.PartyType == PartyType.Supplier &&
            definition.DefaultReceivableAccountId is not null)
        {
            errors.Add("A Supplier cannot declare a default receivable account.");
        }

        return errors;
    }

    private static void ValidateRequired(
        string? value,
        int maxLength,
        string fieldName,
        List<string> errors)
    {
        var length = value?.Trim().Length ?? 0;
        if (length is < 1 || length > maxLength)
        {
            errors.Add($"{fieldName} is required and must not exceed {maxLength} characters.");
        }
    }

    private static void ValidateOptional(
        string? value,
        int maxLength,
        string fieldName,
        List<string> errors)
    {
        if (value?.Trim().Length > maxLength)
        {
            errors.Add($"{fieldName} must not exceed {maxLength} characters.");
        }
    }
}
