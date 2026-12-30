using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LedgerFlow.Application.FinancialCommands;
using LedgerFlow.Application.FinancialStatements;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.FinancialStatements;
using LedgerFlow.Domain.Ifrs;
using LedgerFlow.Infrastructure.FinancialCommands;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.FinancialStatements;

public sealed partial class EfFinancialStatementStore
{
    public async Task<PublishedFinancialStatementPackageDetailDto> PublishPackageAsync(
        long companyId,
        PublishFinancialStatementPackageCommand command,
        long? resolvedWorkflowRequestId,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken,
        string? expectedContentSha256 = null)
    {
        ArgumentNullException.ThrowIfNull(command);

        var normalizedCode = command.PackageCode?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(normalizedCode) || normalizedCode.Length > 64)
        {
            throw new FinancialStatementDomainException(
                FinancialStatementRules.InvalidInputErrorCode,
                "PackageCode is required and must not exceed 64 characters.");
        }

        if (command.DimensionKind != FinancialStatementDimensionKind.None || command.DimensionId.HasValue)
        {
            throw new FinancialStatementDomainException(
                DimensionalPublishRejectedErrorCode,
                "Published statutory financial statement packages must be full-company balanced statements; dimensional subsets cannot be published.");
        }

        var requestHash = ComputeRequestHash(
            $"{CommandTypePublishPackage}|{companyId}|{normalizedCode}|{command.FiscalYearId?.ToString(CultureInfo.InvariantCulture) ?? "null"}|{command.FromDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "null"}|{command.ToDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "null"}|{command.ComparativeFiscalYearId?.ToString(CultureInfo.InvariantCulture) ?? "null"}|{command.ComparativeFromDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "null"}|{command.ComparativeToDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "null"}|{command.ReportMappingVersionId?.ToString(CultureInfo.InvariantCulture) ?? "null"}|{command.WorkflowApprovalRequestId?.ToString(CultureInfo.InvariantCulture) ?? "null"}");

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
            context,
            companyId,
            command.CommandId,
            cancellationToken);
        if (existingCommand is not null)
        {
            EnsureIdempotentCommandMatch(existingCommand, CommandTypePublishPackage, requestHash);
            return await LoadPublishedPackageOrThrowAsync(
                context,
                companyId,
                existingCommand.TargetEntityId!.Value,
                cancellationToken);
        }

        var generateQuery = new GenerateFinancialStatementQuery(
            FiscalYearId: command.FiscalYearId,
            FromDate: command.FromDate,
            ToDate: command.ToDate,
            ComparativeFiscalYearId: command.ComparativeFiscalYearId,
            ComparativeFromDate: command.ComparativeFromDate,
            ComparativeToDate: command.ComparativeToDate,
            ReportMappingVersionId: command.ReportMappingVersionId,
            DimensionKind: FinancialStatementDimensionKind.None,
            DimensionId: null,
            IncludeNotes: true);

        var packageDto = await GeneratePackageInternalAsync(context, companyId, generateQuery, cancellationToken);
        if (packageDto.IsDimensionalSubset)
        {
            throw new FinancialStatementDomainException(
                DimensionalPublishRejectedErrorCode,
                "Published statutory financial statement packages must be full-company balanced statements; dimensional subsets cannot be published.");
        }

        if (!string.IsNullOrWhiteSpace(expectedContentSha256) &&
            !string.Equals(packageDto.ContentSha256, expectedContentSha256.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            throw new FinancialStatementDomainException(
                PublishContentDriftErrorCode,
                $"Financial statement package content drifted between preview/approval ({expectedContentSha256.Trim()}) and publication ({packageDto.ContentSha256}). Regenerate and re-approve before publishing.");
        }

        var existingSeries = await LockPackageSeriesAsync(context, companyId, normalizedCode, cancellationToken);
        var nextVersionNumber = existingSeries.Length == 0
            ? 1
            : existingSeries.Max(p => p.VersionNumber) + 1;

        var supersededPackageIds = new List<long>();
        foreach (var prior in existingSeries.Where(p => p.Status == (byte)FinancialStatementPackageStatus.Published))
        {
            prior.Status = (byte)FinancialStatementPackageStatus.Superseded;
            prior.SupersededAtUtc = occurredAtUtc;
            supersededPackageIds.Add(prior.Id);
        }

        var payloadJson = JsonSerializer.Serialize(packageDto, PayloadJsonOptions);
        var packageRecord = new FinancialStatementPackageRecord
        {
            CompanyId = companyId,
            PackageCode = normalizedCode,
            VersionNumber = nextVersionNumber,
            FiscalYearId = packageDto.FiscalYearId,
            ComparativeFiscalYearId = packageDto.ComparativeFiscalYearId,
            FromDate = packageDto.FromDate,
            ToDate = packageDto.ToDate,
            ComparativeFromDate = packageDto.ComparativeFromDate,
            ComparativeToDate = packageDto.ComparativeToDate,
            ReportMappingVersionId = packageDto.ReportMappingVersionId,
            MappingCompletenessSha256 = packageDto.MappingCompletenessSha256,
            EntityProfile = (byte)packageDto.EntityProfile,
            DimensionKind = (byte)FinancialStatementDimensionKind.None,
            DimensionId = null,
            Status = (byte)FinancialStatementPackageStatus.Draft,
            IsYearClosed = packageDto.IsYearClosed,
            TotalAssets = packageDto.Sofp.TotalAssets,
            TotalLiabilities = packageDto.Sofp.TotalLiabilities,
            TotalEquity = packageDto.Sofp.TotalEquity,
            NetIncome = packageDto.Sopl.NetIncome,
            ClosingCash = packageDto.CashFlows.ClosingCash,
            ContentSha256 = packageDto.ContentSha256,
            PayloadJson = payloadJson,
            LegalClaimDisclaimer = packageDto.LegalClaimDisclaimer,
            WorkflowApprovalRequestId = resolvedWorkflowRequestId,
            CommandId = command.CommandId,
            PublishedByUserId = userId,
            PublishedAtUtc = occurredAtUtc,
            SupersededAtUtc = null
        };

        context.FinancialStatementPackages.Add(packageRecord);
        await SaveWithConcurrencyGuardAsync(context, TargetTypePackage, cancellationToken);

        var lineRecords = BuildPackageLineRecords(companyId, packageRecord.Id, packageDto);
        context.FinancialStatementPackageLines.AddRange(lineRecords);
        await SaveWithConcurrencyGuardAsync(context, TargetTypePackage, cancellationToken);

        packageRecord.Status = (byte)FinancialStatementPackageStatus.Published;

        var afterJson = JsonSerializer.Serialize(new
        {
            packageRecord.Id,
            packageRecord.PackageCode,
            packageRecord.VersionNumber,
            packageRecord.FiscalYearId,
            packageRecord.ComparativeFiscalYearId,
            packageRecord.FromDate,
            packageRecord.ToDate,
            packageRecord.ReportMappingVersionId,
            packageRecord.TotalAssets,
            packageRecord.TotalLiabilities,
            packageRecord.TotalEquity,
            packageRecord.NetIncome,
            packageRecord.ClosingCash,
            packageRecord.ContentSha256,
            packageRecord.WorkflowApprovalRequestId,
            supersededPackageIds,
            status = FinancialStatementPackageStatus.Published.ToString()
        }, PayloadJsonOptions);

        AddCommandExecution(
            context,
            companyId,
            command.CommandId,
            CommandTypePublishPackage,
            TargetTypePackage,
            packageRecord.Id,
            requestHash,
            userId,
            occurredAtUtc);

        AddAuditEvent(
            context,
            companyId,
            userId,
            AuditEventPublished,
            TargetTypePackage,
            packageRecord.Id,
            occurredAtUtc,
            clientMachine,
            command.CommandId,
            null,
            null,
            afterJson,
            requestHash);

        await SaveWithConcurrencyGuardAsync(context, TargetTypePackage, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return await LoadPublishedPackageOrThrowAsync(context, companyId, packageRecord.Id, cancellationToken);
    }

    public async Task<IReadOnlyList<PublishedFinancialStatementPackageSummaryDto>> ListPublishedPackagesAsync(
        long companyId,
        string? packageCode,
        long? fiscalYearId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();

        var query = context.FinancialStatementPackages
            .AsNoTracking()
            .Where(p => p.CompanyId == companyId);

        if (!string.IsNullOrWhiteSpace(packageCode))
        {
            var normalizedCode = packageCode.Trim();
            query = query.Where(p => p.PackageCode == normalizedCode);
        }

        if (fiscalYearId.HasValue)
        {
            query = query.Where(p => p.FiscalYearId == fiscalYearId.Value);
        }

        var records = await query
            .OrderByDescending(p => p.PublishedAtUtc)
            .ThenByDescending(p => p.VersionNumber)
            .ToArrayAsync(cancellationToken);

        if (records.Length == 0)
        {
            return [];
        }

        var fyIds = records
            .Select(r => r.FiscalYearId)
            .Concat(records.Where(r => r.ComparativeFiscalYearId.HasValue).Select(r => r.ComparativeFiscalYearId!.Value))
            .Distinct()
            .ToArray();

        var fyCodesById = await context.FiscalYears
            .AsNoTracking()
            .Where(fy => fy.CompanyId == companyId && fyIds.Contains(fy.Id))
            .ToDictionaryAsync(fy => fy.Id, fy => fy.Code, cancellationToken);

        return records
            .Select(r => MapPackageSummary(r, fyCodesById))
            .ToArray();
    }

    public async Task<PublishedFinancialStatementPackageDetailDto?> GetPublishedPackageAsync(
        long companyId,
        long packageId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();

        var record = await context.FinancialStatementPackages
            .AsNoTracking()
            .SingleOrDefaultAsync(
                p => p.CompanyId == companyId && p.Id == packageId,
                cancellationToken);

        if (record is null)
        {
            return null;
        }

        return await BuildPublishedPackageDetailAsync(context, companyId, record, cancellationToken);
    }
    private static List<FinancialStatementPackageLineRecord> BuildPackageLineRecords(
        long companyId,
        long packageId,
        FinancialStatementPackageDto packageDto)
    {
        var records = new List<FinancialStatementPackageLineRecord>();

        var sofpOrder = 1;
        foreach (var line in packageDto.Sofp.Lines)
        {
            records.Add(new FinancialStatementPackageLineRecord
            {
                CompanyId = companyId,
                FinancialStatementPackageId = packageId,
                StatementKind = (byte)ReportStatementKind.StatementOfFinancialPosition,
                SectionCode = line.SectionCode,
                LineCode = line.LineCode,
                DisplayOrder = Math.Max(1, line.DisplayOrder > 0 ? line.DisplayOrder : sofpOrder),
                NameEn = line.NameEn,
                NameAr = string.IsNullOrWhiteSpace(line.NameAr) ? line.NameEn : line.NameAr,
                LinkedPolicyCode = string.IsNullOrWhiteSpace(line.LinkedPolicyCode) ? null : line.LinkedPolicyCode,
                CurrentAmount = line.CurrentAmount,
                ComparativeAmount = line.ComparativeAmount,
                VarianceAmount = line.VarianceAmount,
                VariancePercent = line.VariancePercent,
                IsComputedTotal = line.IsComputedTotal
            });
            sofpOrder++;
        }

        var soplOrder = 1;
        foreach (var line in packageDto.Sopl.Lines)
        {
            records.Add(new FinancialStatementPackageLineRecord
            {
                CompanyId = companyId,
                FinancialStatementPackageId = packageId,
                StatementKind = (byte)ReportStatementKind.StatementOfProfitOrLossAndOci,
                SectionCode = line.SectionCode,
                LineCode = line.LineCode,
                DisplayOrder = Math.Max(1, line.DisplayOrder > 0 ? line.DisplayOrder : soplOrder),
                NameEn = line.NameEn,
                NameAr = string.IsNullOrWhiteSpace(line.NameAr) ? line.NameEn : line.NameAr,
                LinkedPolicyCode = string.IsNullOrWhiteSpace(line.LinkedPolicyCode) ? null : line.LinkedPolicyCode,
                CurrentAmount = line.CurrentAmount,
                ComparativeAmount = line.ComparativeAmount,
                VarianceAmount = line.VarianceAmount,
                VariancePercent = line.VariancePercent,
                IsComputedTotal = line.IsComputedTotal
            });
            soplOrder++;
        }

        // SOCE canonical summary lines
        var scale = packageDto.BaseCurrencyScale;
        AddSoceLine(
            records,
            companyId,
            packageId,
            displayOrder: 1,
            lineCode: "SOCE-OPENING-EQUITY",
            nameEn: "Opening Equity",
            nameAr: "حقوق الملكية الافتتاحية",
            currentAmount: packageDto.Soce.OpeningEquity,
            comparativeAmount: packageDto.Soce.ComparativeOpeningEquity,
            isComputedTotal: false,
            scale: scale);
        AddSoceLine(
            records,
            companyId,
            packageId,
            displayOrder: 2,
            lineCode: "SOCE-NET-INCOME",
            nameEn: "Net Income for the Period",
            nameAr: "صافي الربح للفترة",
            currentAmount: packageDto.Soce.NetIncome,
            comparativeAmount: packageDto.Soce.ComparativeNetIncome,
            isComputedTotal: false,
            scale: scale);
        AddSoceLine(
            records,
            companyId,
            packageId,
            displayOrder: 3,
            lineCode: "SOCE-OCI",
            nameEn: "Other Comprehensive Income",
            nameAr: "الدخل الشامل الآخر",
            currentAmount: packageDto.Soce.OtherComprehensiveIncome,
            comparativeAmount: packageDto.HasComparative ? 0m : null,
            isComputedTotal: false,
            scale: scale);
        AddSoceLine(
            records,
            companyId,
            packageId,
            displayOrder: 4,
            lineCode: "SOCE-OTHER-MOVEMENTS",
            nameEn: "Other Equity Movements",
            nameAr: "حركات حقوق الملكية الأخرى",
            currentAmount: packageDto.Soce.OtherEquityMovements,
            comparativeAmount: packageDto.Soce.ComparativeOtherEquityMovements,
            isComputedTotal: false,
            scale: scale);
        AddSoceLine(
            records,
            companyId,
            packageId,
            displayOrder: 5,
            lineCode: "SOCE-CLOSING-EQUITY",
            nameEn: "Closing Equity",
            nameAr: "حقوق الملكية الختامية",
            currentAmount: packageDto.Soce.ClosingEquity,
            comparativeAmount: packageDto.Soce.ComparativeClosingEquity,
            isComputedTotal: true,
            scale: scale);

        var cfOrder = 1;
        foreach (var cfLine in packageDto.CashFlows.Lines)
        {
            records.Add(new FinancialStatementPackageLineRecord
            {
                CompanyId = companyId,
                FinancialStatementPackageId = packageId,
                StatementKind = (byte)ReportStatementKind.StatementOfCashFlows,
                SectionCode = cfLine.Section.ToString().ToUpperInvariant(),
                LineCode = cfLine.LineCode,
                DisplayOrder = cfOrder++,
                NameEn = cfLine.NameEn,
                NameAr = string.IsNullOrWhiteSpace(cfLine.NameAr) ? cfLine.NameEn : cfLine.NameAr,
                LinkedPolicyCode = null,
                CurrentAmount = cfLine.CurrentAmount,
                ComparativeAmount = cfLine.ComparativeAmount,
                VarianceAmount = cfLine.VarianceAmount,
                VariancePercent = cfLine.VariancePercent,
                IsComputedTotal = false
            });
        }

        return records;
    }

    private static void AddSoceLine(
        List<FinancialStatementPackageLineRecord> records,
        long companyId,
        long packageId,
        int displayOrder,
        string lineCode,
        string nameEn,
        string nameAr,
        decimal currentAmount,
        decimal? comparativeAmount,
        bool isComputedTotal,
        byte scale)
    {
        decimal? varianceAmount = null;
        decimal? variancePercent = null;
        if (comparativeAmount.HasValue)
        {
            var variance = FinancialStatementRules.ComputeVariance(currentAmount, comparativeAmount.Value, scale);
            varianceAmount = variance.VarianceAmount;
            variancePercent = variance.VariancePercent;
        }

        records.Add(new FinancialStatementPackageLineRecord
        {
            CompanyId = companyId,
            FinancialStatementPackageId = packageId,
            StatementKind = (byte)ReportStatementKind.StatementOfChangesInEquity,
            SectionCode = "EQUITY_MOVEMENT",
            LineCode = lineCode,
            DisplayOrder = displayOrder,
            NameEn = nameEn,
            NameAr = nameAr,
            LinkedPolicyCode = null,
            CurrentAmount = currentAmount,
            ComparativeAmount = comparativeAmount,
            VarianceAmount = varianceAmount,
            VariancePercent = variancePercent,
            IsComputedTotal = isComputedTotal
        });
    }

    private static async Task<FinancialStatementPackageRecord[]> LockPackageSeriesAsync(
        LedgerFlowDbContext context,
        long companyId,
        string packageCode,
        CancellationToken cancellationToken) =>
        await context.FinancialStatementPackages
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[FinancialStatementPackage] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [PackageCode] = {packageCode}
                 """)
            .ToArrayAsync(cancellationToken);

    private static async Task<PublishedFinancialStatementPackageDetailDto> LoadPublishedPackageOrThrowAsync(
        LedgerFlowDbContext context,
        long companyId,
        long packageId,
        CancellationToken cancellationToken)
    {
        var record = await context.FinancialStatementPackages
            .AsNoTracking()
            .SingleOrDefaultAsync(
                p => p.CompanyId == companyId && p.Id == packageId,
                cancellationToken)
            ?? throw new FinancialStatementDomainException(
                ResourceNotFoundErrorCode,
                $"Financial statement package {packageId} was not found.");

        return await BuildPublishedPackageDetailAsync(context, companyId, record, cancellationToken);
    }

    private static async Task<PublishedFinancialStatementPackageDetailDto> BuildPublishedPackageDetailAsync(
        LedgerFlowDbContext context,
        long companyId,
        FinancialStatementPackageRecord record,
        CancellationToken cancellationToken)
    {
        var fyIds = record.ComparativeFiscalYearId.HasValue
            ? new[] { record.FiscalYearId, record.ComparativeFiscalYearId.Value }
            : new[] { record.FiscalYearId };

        var fyCodesById = await context.FiscalYears
            .AsNoTracking()
            .Where(fy => fy.CompanyId == companyId && fyIds.Contains(fy.Id))
            .ToDictionaryAsync(fy => fy.Id, fy => fy.Code, cancellationToken);

        var lineRecords = await context.FinancialStatementPackageLines
            .AsNoTracking()
            .Where(l => l.CompanyId == companyId && l.FinancialStatementPackageId == record.Id)
            .OrderBy(l => l.StatementKind)
            .ThenBy(l => l.DisplayOrder)
            .ThenBy(l => l.LineCode)
            .ToArrayAsync(cancellationToken);

        var lines = lineRecords
            .Select(l => new PublishedFinancialStatementPackageLineDto(
                Id: l.Id,
                StatementKind: (ReportStatementKind)l.StatementKind,
                SectionCode: l.SectionCode,
                LineCode: l.LineCode,
                DisplayOrder: l.DisplayOrder,
                NameEn: l.NameEn,
                NameAr: l.NameAr,
                LinkedPolicyCode: l.LinkedPolicyCode,
                CurrentAmount: l.CurrentAmount,
                ComparativeAmount: l.ComparativeAmount,
                VarianceAmount: l.VarianceAmount,
                VariancePercent: l.VariancePercent,
                IsComputedTotal: l.IsComputedTotal))
            .ToArray();

        FinancialStatementPackageDto? deserializedPackage = null;
        if (!string.IsNullOrWhiteSpace(record.PayloadJson))
        {
            try
            {
                deserializedPackage = JsonSerializer.Deserialize<FinancialStatementPackageDto>(
                    record.PayloadJson,
                    PayloadJsonOptions);
            }
            catch (JsonException)
            {
                deserializedPackage = null;
            }
        }

        return new PublishedFinancialStatementPackageDetailDto(
            Summary: MapPackageSummary(record, fyCodesById),
            Lines: lines,
            Package: deserializedPackage,
            PayloadJson: record.PayloadJson);
    }

    private static PublishedFinancialStatementPackageSummaryDto MapPackageSummary(
        FinancialStatementPackageRecord record,
        IReadOnlyDictionary<long, string> fyCodesById) =>
        new(
            Id: record.Id,
            CompanyId: record.CompanyId,
            PackageCode: record.PackageCode,
            VersionNumber: record.VersionNumber,
            FiscalYearId: record.FiscalYearId,
            FiscalYearCode: fyCodesById.GetValueOrDefault(record.FiscalYearId, record.FiscalYearId.ToString(CultureInfo.InvariantCulture)),
            ComparativeFiscalYearId: record.ComparativeFiscalYearId,
            ComparativeFiscalYearCode: record.ComparativeFiscalYearId.HasValue
                ? fyCodesById.GetValueOrDefault(
                    record.ComparativeFiscalYearId.Value,
                    record.ComparativeFiscalYearId.Value.ToString(CultureInfo.InvariantCulture))
                : null,
            FromDate: record.FromDate,
            ToDate: record.ToDate,
            ComparativeFromDate: record.ComparativeFromDate,
            ComparativeToDate: record.ComparativeToDate,
            ReportMappingVersionId: record.ReportMappingVersionId,
            MappingCompletenessSha256: record.MappingCompletenessSha256,
            EntityProfile: (IfrsEntityReportingProfile)record.EntityProfile,
            DimensionKind: (FinancialStatementDimensionKind)record.DimensionKind,
            DimensionId: record.DimensionId,
            Status: (FinancialStatementPackageStatus)record.Status,
            IsYearClosed: record.IsYearClosed,
            TotalAssets: record.TotalAssets,
            TotalLiabilities: record.TotalLiabilities,
            TotalEquity: record.TotalEquity,
            NetIncome: record.NetIncome,
            ClosingCash: record.ClosingCash,
            ContentSha256: record.ContentSha256,
            LegalClaimDisclaimer: record.LegalClaimDisclaimer,
            WorkflowApprovalRequestId: record.WorkflowApprovalRequestId,
            CommandId: record.CommandId,
            PublishedByUserId: record.PublishedByUserId,
            PublishedAtUtc: record.PublishedAtUtc,
            SupersededAtUtc: record.SupersededAtUtc,
            RowVersion: EncodeRowVersion(record.RowVersion));

    private static string ComputeFallbackMappingSha256(
        ReportMappingVersionRecord mapping,
        ReportMappingLineSpec[] lines,
        StatementAccountMappingEntry[] entries)
    {
        var sb = new StringBuilder();
        sb.Append(mapping.Id.ToString(CultureInfo.InvariantCulture)).Append('|')
            .Append(mapping.MappingCode.Trim()).Append('|')
            .Append(mapping.VersionNumber.ToString(CultureInfo.InvariantCulture)).Append('\n');

        foreach (var line in lines.OrderBy(l => l.LineCode, StringComparer.Ordinal))
        {
            sb.Append("L|").Append(line.LineCode).Append('|')
                .Append((byte)line.StatementKind).Append('|')
                .Append(line.SectionCode).Append('\n');
        }

        foreach (var entry in entries.OrderBy(e => e.AccountId))
        {
            sb.Append("M|").Append(entry.AccountId.ToString(CultureInfo.InvariantCulture))
                .Append('|').Append(entry.LineCode).Append('\n');
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static void AddCommandExecution(
        LedgerFlowDbContext context,
        long companyId,
        Guid commandId,
        string commandType,
        string targetEntityType,
        long targetEntityId,
        byte[] requestHash,
        long userId,
        DateTimeOffset occurredAtUtc)
    {
        context.CommandExecutions.Add(new CommandExecution
        {
            CompanyId = companyId,
            CommandId = commandId,
            CommandType = commandType,
            TargetEntityType = targetEntityType,
            TargetEntityId = targetEntityId,
            RequestHash = requestHash,
            Status = FinancialCommandStates.Succeeded,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredAtUtc.UtcDateTime,
            CompletedAtUtc = occurredAtUtc.UtcDateTime
        });
    }

    private static void AddAuditEvent(
        LedgerFlowDbContext context,
        long companyId,
        long userId,
        string eventType,
        string entityType,
        long entityId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        Guid correlationId,
        string? reason,
        string? beforeJson,
        string afterJson,
        byte[] payloadHash)
    {
        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = eventType,
            EntityType = entityType,
            EntityId = entityId,
            OccurredAtUtc = occurredAtUtc.UtcDateTime,
            ClientMachine = clientMachine,
            CorrelationId = correlationId,
            Reason = reason,
            BeforeJson = beforeJson,
            AfterJson = afterJson,
            PayloadHash = payloadHash
        });
    }

    private static byte[] ComputeRequestHash(string payload) =>
        SHA256.HashData(Encoding.UTF8.GetBytes(payload));

    private static string EncodeRowVersion(byte[]? rowVersion) =>
        rowVersion is { Length: > 0 } ? Convert.ToBase64String(rowVersion) : string.Empty;

    private static void EnsureIdempotentCommandMatch(
        CommandExecution existing,
        string expectedCommandType,
        byte[] requestHash)
    {
        if (!string.Equals(existing.CommandType, expectedCommandType, StringComparison.Ordinal) ||
            !existing.RequestHash.SequenceEqual(requestHash))
        {
            throw new FinancialStatementDomainException(
                CommandIdReuseMismatchErrorCode,
                $"CommandId '{existing.CommandId}' was already used with different request parameters.");
        }

        if (existing.Status != FinancialCommandStates.Succeeded || !existing.TargetEntityId.HasValue)
        {
            throw new FinancialStatementDomainException(
                CommandInProgressErrorCode,
                $"CommandId '{existing.CommandId}' is currently in progress.");
        }
    }

    private static async Task SaveWithConcurrencyGuardAsync(
        LedgerFlowDbContext context,
        string entityName,
        CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new FinancialStatementDomainException(
                ConcurrencyConflictErrorCode,
                $"{entityName} was modified concurrently by another user or process.",
                ex);
        }
    }
}
