using System.Diagnostics;
using System.Globalization;
using System.Security.Claims;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.Printing;
using LedgerFlow.Contracts;

namespace LedgerFlow.Api.Printing;

internal static class AccountingDocumentPrintHttp
{
    public static bool TryActor(
        ClaimsPrincipal principal,
        out AccountingDocumentPrintActor actor)
    {
        actor = default!;

        var companyValue = principal.FindFirst(LedgerFlowClaimTypes.CompanyId)?.Value;
        var userValue = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!long.TryParse(
                companyValue,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var companyId) ||
            !long.TryParse(
                userValue,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var userId))
        {
            return false;
        }

        actor = new AccountingDocumentPrintActor(
            companyId,
            userId,
            principal.FindAll(LedgerFlowClaimTypes.Permission)
                .Select(claim => claim.Value)
                .ToHashSet(StringComparer.Ordinal));
        return true;
    }

    public static VoucherDocumentPrintModelResponse ToResponse(
        VoucherDocumentPrintSnapshot snapshot) =>
        new(
            ToResponse(snapshot.Context),
            snapshot.VoucherId,
            snapshot.VoucherType.ToString(),
            snapshot.VoucherNo,
            snapshot.DocumentDate,
            snapshot.PostingDate,
            snapshot.Status.ToString(),
            ToResponse(snapshot.CashBankAccount),
            snapshot.PrimaryParty is null ? null : ToResponse(snapshot.PrimaryParty),
            snapshot.CounterpartyName,
            snapshot.ReferenceNo,
            snapshot.PaymentMethod,
            snapshot.Description,
            snapshot.Amount,
            snapshot.JournalEntryId,
            snapshot.JournalNo,
            ToResponse(snapshot.PreparedBy),
            snapshot.PreparedAtUtc,
            ToResponse(snapshot.PostedBy),
            snapshot.PostedAtUtc,
            snapshot.Allocations.Select(ToResponse).ToArray(),
            snapshot.AccountingLines.Select(ToResponse).ToArray(),
            snapshot.TotalDebit,
            snapshot.TotalCredit);

    public static JournalDocumentPrintModelResponse ToResponse(
        JournalDocumentPrintSnapshot snapshot) =>
        new(
            ToResponse(snapshot.Context),
            snapshot.JournalEntryId,
            snapshot.JournalNo,
            snapshot.JournalType.ToString(),
            snapshot.DocumentDate,
            snapshot.PostingDate,
            snapshot.ReferenceNo,
            snapshot.Description,
            snapshot.Status.ToString(),
            snapshot.ReversalOfJournalEntryId,
            snapshot.ReversalReason,
            ToResponse(snapshot.PreparedBy),
            snapshot.PreparedAtUtc,
            ToResponse(snapshot.PostedBy),
            snapshot.PostedAtUtc,
            snapshot.AccountingLines.Select(ToResponse).ToArray(),
            snapshot.TotalDebit,
            snapshot.TotalCredit);

    public static IResult WriteFailure<T>(
        HttpContext context,
        AccountingDocumentPrintResult<T> result)
    {
        var issue = result.Issues.Count > 0 ? result.Issues[0] : null;

        return result.Status switch
        {
            AccountingDocumentPrintOperationStatus.Forbidden => PermissionDenied(context),
            AccountingDocumentPrintOperationStatus.NotFound => Problem(
                context,
                StatusCodes.Status404NotFound,
                issue?.Code ?? "PRINT_RESOURCE_NOT_FOUND",
                "Print resource not found",
                issue?.Message ?? "The requested accounting document was not found."),
            AccountingDocumentPrintOperationStatus.Conflict => Problem(
                context,
                StatusCodes.Status409Conflict,
                issue?.Code ?? AccountingDocumentPrintIssueCodes.OfficialDocumentRequired,
                "Official output is not available",
                issue?.Message ?? "The requested accounting document is not eligible for official output."),
            AccountingDocumentPrintOperationStatus.IntegrityFault => Problem(
                context,
                StatusCodes.Status500InternalServerError,
                issue?.Code ?? AccountingDocumentPrintIssueCodes.SourceIntegrityFault,
                "Accounting output integrity fault",
                issue?.Message ?? "The accounting document failed an output integrity check."),
            _ => throw new InvalidOperationException("Unknown accounting document print result.")
        };
    }

    public static IResult AuthenticationRequired(HttpContext context) =>
        Problem(
            context,
            StatusCodes.Status401Unauthorized,
            "AUTHENTICATION_REQUIRED",
            "Authentication required",
            "A valid bearer credential is required.");

    private static IResult PermissionDenied(HttpContext context) =>
        Problem(
            context,
            StatusCodes.Status403Forbidden,
            "PERMISSION_DENIED",
            "Permission denied",
            "The authenticated user is not permitted to print this accounting document.");

    private static AccountingDocumentPrintContextResponse ToResponse(
        AccountingDocumentPrintContext context) =>
        new(
            ToResponse(context.Company),
            context.DocumentType,
            context.GeneratedAtUtc,
            ToResponse(context.GeneratedBy),
            context.IsReprint);

    private static DocumentPrintCompanyResponse ToResponse(
        DocumentPrintCompanySnapshot company) =>
        new(
            company.CompanyId,
            company.CompanyCode,
            company.CompanyNameEn,
            company.CompanyNameAr,
            company.TaxRegistrationNo,
            company.NationalOrCompanyNo,
            company.BaseCurrencyCode,
            company.CurrencyScale,
            company.ReportHeaderEn,
            company.ReportHeaderAr,
            company.ReportLogoAssetName);

    private static DocumentPrintUserResponse ToResponse(
        DocumentPrintUserSnapshot user) =>
        new(user.UserId, user.DisplayName);

    private static DocumentPrintAccountResponse ToResponse(
        DocumentPrintAccountSnapshot account) =>
        new(
            account.AccountId,
            account.AccountCode,
            account.AccountNameEn,
            account.AccountNameAr);

    private static DocumentPrintPartyResponse ToResponse(
        DocumentPrintPartySnapshot party) =>
        new(
            party.PartyId,
            party.PartyCode,
            party.PartyType,
            party.PartyNameEn,
            party.PartyNameAr);

    private static VoucherAllocationPrintLineResponse ToResponse(
        VoucherAllocationPrintLineSnapshot line) =>
        new(
            line.LineNo,
            ToResponse(line.Account),
            line.Party is null ? null : ToResponse(line.Party),
            line.Description,
            line.ReferenceNo,
            line.Amount);

    private static AccountingDocumentPrintLineResponse ToResponse(
        AccountingDocumentPrintLineSnapshot line) =>
        new(
            line.LineNo,
            ToResponse(line.Account),
            line.Party is null ? null : ToResponse(line.Party),
            line.Description,
            line.ReferenceNo,
            line.Debit,
            line.Credit);

    private static IResult Problem(
        HttpContext context,
        int statusCode,
        string code,
        string title,
        string detail)
    {
        var extensions = new Dictionary<string, object?>
        {
            ["code"] = code,
            ["correlationId"] = context.TraceIdentifier,
            ["traceId"] = Activity.Current?.TraceId.ToString() ?? context.TraceIdentifier
        };

        return Results.Problem(
            statusCode: statusCode,
            title: title,
            detail: detail,
            extensions: extensions);
    }
}
