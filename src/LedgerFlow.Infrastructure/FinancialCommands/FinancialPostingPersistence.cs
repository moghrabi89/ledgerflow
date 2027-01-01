using System.Globalization;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.FinancialCommands;

internal static class FinancialPostingPersistence
{
    public static async Task<CommandExecution?> LockCommandExecutionAsync(
        LedgerFlowDbContext context,
        long companyId,
        Guid commandId,
        CancellationToken cancellationToken) =>
        await context.CommandExecutions
            .FromSql(
                $"""
                 SELECT *
                 FROM [core].[CommandExecution] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [CommandId] = {commandId}
                 """)
            .SingleOrDefaultAsync(cancellationToken);

    public static async Task<string> AllocateDocumentNumberAsync(
        LedgerFlowDbContext context,
        long companyId,
        long fiscalYearId,
        FinancialDocumentType documentType,
        string prefixCode,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (string.IsNullOrWhiteSpace(prefixCode) ||
            prefixCode.Length > 3 ||
            prefixCode.Any(character => !char.IsAsciiLetterOrDigit(character)))
        {
            throw new ArgumentException(
                "Document prefix code must contain one to three ASCII letters or digits.",
                nameof(prefixCode));
        }

        var fiscalYear = await context.FiscalYears
            .AsNoTracking()
            .SingleAsync(
                year => year.CompanyId == companyId && year.Id == fiscalYearId,
                cancellationToken);

        var expectedPrefix = string.Concat(
            prefixCode,
            "-",
            fiscalYear.StartDate.Year.ToString(CultureInfo.InvariantCulture),
            "-");

        var typeValue = (byte)documentType;
        var sequence = await context.DocumentSequences
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[DocumentSequence] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [FiscalYearId] = {fiscalYearId}
                   AND [DocumentType] = {typeValue}
                   AND [Prefix] = {expectedPrefix}
                 """)
            .SingleOrDefaultAsync(cancellationToken);

        long allocatedValue;
        if (sequence is null)
        {
            allocatedValue = 1;
            sequence = new DocumentSequence
            {
                CompanyId = companyId,
                FiscalYearId = fiscalYearId,
                DocumentType = typeValue,
                Prefix = expectedPrefix,
                NextValue = 2,
                Padding = 6
            };
            context.DocumentSequences.Add(sequence);
        }
        else
        {
            if (!string.Equals(sequence.Prefix, expectedPrefix, StringComparison.Ordinal) ||
                sequence.Padding is < 1 or > 12)
            {
                throw new InvalidOperationException(
                    "DocumentSequence configuration does not match the authoritative numbering policy.");
            }

            allocatedValue = sequence.NextValue;
            sequence.NextValue = checked(sequence.NextValue + 1);
        }

        await context.SaveChangesAsync(cancellationToken);

        return string.Concat(
            sequence.Prefix,
            allocatedValue.ToString(
                $"D{sequence.Padding.ToString(CultureInfo.InvariantCulture)}",
                CultureInfo.InvariantCulture));
    }
}
