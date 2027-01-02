using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.FinancialStatements;
using LedgerFlow.Domain.Ifrs;

namespace LedgerFlow.Domain.Tests.FinancialStatements;

public sealed class FinancialStatementRulesTests
{
    private const string SampleMappingSha256 =
        "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    private static IReadOnlyList<ReportMappingLineSpec> CreateStandardLines() =>
    [
        new("BS-CASH", ReportStatementKind.StatementOfFinancialPosition, "CURRENT_ASSETS", 10, "Cash and Bank", "النقد والبنوك", AccountClass.Asset, false, "POL-IAS7"),
        new("BS-AR", ReportStatementKind.StatementOfFinancialPosition, "CURRENT_ASSETS", 20, "Trade Receivables", "الذمم المدينة", AccountClass.Asset, false, "POL-IFRS9"),
        new("BS-PPE", ReportStatementKind.StatementOfFinancialPosition, "NON_CURRENT_ASSETS_PPE", 30, "Property, Plant and Equipment", "الممتلكات والمعدات", AccountClass.Asset, false, "POL-IAS16"),
        new("BS-ACCUM-DEPR", ReportStatementKind.StatementOfFinancialPosition, "NON_CURRENT_ASSETS_PPE", 35, "Accumulated Depreciation", "مجمع الاستهلاك", AccountClass.Asset, true, "POL-IAS16"),
        new("BS-AP", ReportStatementKind.StatementOfFinancialPosition, "CURRENT_LIABILITIES", 40, "Trade Payables", "الذمم الدائنة", AccountClass.Liability, false, "POL-IAS1"),
        new("BS-LT-DEBT", ReportStatementKind.StatementOfFinancialPosition, "NON_CURRENT_LIABILITIES", 50, "Long-Term Borrowings", "قروض طويلة الأجل", AccountClass.Liability, false, "POL-IFRS9"),
        new("BS-CAPITAL", ReportStatementKind.StatementOfFinancialPosition, "EQUITY", 60, "Share Capital", "رأس المال", AccountClass.Equity, false, "POL-IAS1"),
        new("BS-RETAINED", ReportStatementKind.StatementOfFinancialPosition, "EQUITY", 70, "Retained Earnings", "الأرباح المدورة", AccountClass.Equity, false, "POL-IAS1"),
        new("PL-REV", ReportStatementKind.StatementOfProfitOrLossAndOci, "REVENUE", 10, "Revenue from Contracts", "الإيرادات", AccountClass.Revenue, false, "POL-IFRS15"),
        new("PL-OPEX", ReportStatementKind.StatementOfProfitOrLossAndOci, "EXPENSES", 20, "Operating Expenses", "المصاريف التشغيلية", AccountClass.Expense, false, "POL-IAS1"),
        new("PL-DEPR", ReportStatementKind.StatementOfProfitOrLossAndOci, "EXPENSES", 30, "Depreciation Expense", "مصروف الاستهلاك", AccountClass.Expense, false, "POL-IAS16")
    ];

    private static IReadOnlyList<StatementAccountMappingEntry> CreateStandardMappings() =>
    [
        new(101, "BS-CASH"),
        new(102, "BS-CASH"),
        new(110, "BS-AR"),
        new(150, "BS-PPE"),
        new(151, "BS-ACCUM-DEPR"),
        new(201, "BS-AP"),
        new(250, "BS-LT-DEBT"),
        new(301, "BS-CAPITAL"),
        new(302, "BS-RETAINED"),
        new(401, "PL-REV"),
        new(501, "PL-OPEX"),
        new(502, "PL-DEPR")
    ];

    private static FinancialStatementBuildRequest CreateRequest(
        StatementPeriodInput currentPeriod,
        StatementPeriodInput? comparativePeriod = null,
        IReadOnlyList<ReportMappingLineSpec>? lines = null,
        IReadOnlyList<StatementAccountMappingEntry>? mappings = null,
        FinancialStatementDimensionKind dimensionKind = FinancialStatementDimensionKind.None,
        long? dimensionId = null,
        string? dimensionLabel = null,
        bool isDimensionalSubset = false,
        bool comparativeMappingDrifted = false) =>
        new(
            MappingVersionId: 1,
            MappingCode: "IFRS-SME-STD",
            MappingVersionNumber: 1,
            MappingCompletenessSha256: SampleMappingSha256,
            EntityProfile: IfrsEntityReportingProfile.GeneralCommercialSme,
            Lines: lines ?? CreateStandardLines(),
            AccountMappings: mappings ?? CreateStandardMappings(),
            CurrentPeriod: currentPeriod,
            ComparativePeriod: comparativePeriod,
            DimensionKind: dimensionKind,
            DimensionId: dimensionId,
            DimensionLabel: dimensionLabel,
            IsDimensionalSubset: isDimensionalSubset,
            ComparativeMappingDrifted: comparativeMappingDrifted,
            BaseCurrencyScale: 3);

    /// <summary>
    /// Builds a balanced open-year trial balance with:
    /// Opening: Cash 1000, Share Capital 1000.
    /// Period entries (ex-YEC == incl-YEC):
    /// 1) Cash sales: Dr Cash 500, Cr Revenue 500.
    /// 2) Credit sales: Dr AR 300, Cr Revenue 300.
    /// 3) Operating expense paid in cash: Dr Opex 200, Cr Cash 200.
    /// 4) Operating expense on credit: Dr Opex 100, Cr AP 100.
    /// 5) Depreciation (non-cash): Dr Depr 50, Cr Accum Depr 50.
    /// 6) PPE purchase in cash: Dr PPE 400, Cr Cash 400.
    /// 7) Long-term loan received: Dr Bank 600, Cr LT Debt 600.
    /// 8) Internal cash-to-bank transfer: Dr Bank 150, Cr Cash 150.
    /// </summary>
    private static StatementPeriodInput CreateBalancedOpenYearPeriod(
        string label = "FY 2026",
        DateOnly? fromDate = null,
        DateOnly? toDate = null) =>
        new(
            Label: label,
            FromDate: fromDate ?? new DateOnly(2026, 1, 1),
            ToDate: toDate ?? new DateOnly(2026, 12, 31),
            IsYearClosed: false,
            Accounts:
            [
                // Cash: Opening Dr 1000; Period Dr 500, Cr 200+400+150=750 -> Closing Dr 1500, Cr 750 (net 750)
                new(101, "1010", "Main Cash", "الصندوق الرئيسي", AccountClass.Asset, true, true, false,
                    ClosingDebit: 1500m, ClosingCredit: 750m,
                    OpeningDebit: 1000m, OpeningCredit: 0m,
                    PeriodDebitExYec: 500m, PeriodCreditExYec: 750m,
                    PeriodDebitInclYec: 500m, PeriodCreditInclYec: 750m),
                // Bank: Opening 0; Period Dr 600+150=750, Cr 0 -> Closing Dr 750
                new(102, "1020", "Operating Bank", "البنك التشغيلي", AccountClass.Asset, true, false, true,
                    ClosingDebit: 750m, ClosingCredit: 0m,
                    OpeningDebit: 0m, OpeningCredit: 0m,
                    PeriodDebitExYec: 750m, PeriodCreditExYec: 0m,
                    PeriodDebitInclYec: 750m, PeriodCreditInclYec: 0m),
                // AR: Period Dr 300
                new(110, "1100", "Trade Receivables", "الذمم المدينة", AccountClass.Asset, true, false, false,
                    ClosingDebit: 300m, ClosingCredit: 0m,
                    OpeningDebit: 0m, OpeningCredit: 0m,
                    PeriodDebitExYec: 300m, PeriodCreditExYec: 0m,
                    PeriodDebitInclYec: 300m, PeriodCreditInclYec: 0m),
                // PPE: Period Dr 400
                new(150, "1500", "Equipment", "معدات", AccountClass.Asset, true, false, false,
                    ClosingDebit: 400m, ClosingCredit: 0m,
                    OpeningDebit: 0m, OpeningCredit: 0m,
                    PeriodDebitExYec: 400m, PeriodCreditExYec: 0m,
                    PeriodDebitInclYec: 400m, PeriodCreditInclYec: 0m),
                // Accum Depr (contra asset): Period Cr 50
                new(151, "1510", "Accumulated Depreciation", "مجمع الاستهلاك", AccountClass.Asset, true, false, false,
                    ClosingDebit: 0m, ClosingCredit: 50m,
                    OpeningDebit: 0m, OpeningCredit: 0m,
                    PeriodDebitExYec: 0m, PeriodCreditExYec: 50m,
                    PeriodDebitInclYec: 0m, PeriodCreditInclYec: 50m),
                // AP: Period Cr 100
                new(201, "2010", "Trade Payables", "الذمم الدائنة", AccountClass.Liability, true, false, false,
                    ClosingDebit: 0m, ClosingCredit: 100m,
                    OpeningDebit: 0m, OpeningCredit: 0m,
                    PeriodDebitExYec: 0m, PeriodCreditExYec: 100m,
                    PeriodDebitInclYec: 0m, PeriodCreditInclYec: 100m),
                // LT Debt: Period Cr 600
                new(250, "2500", "Bank Loan", "قرض بنكي", AccountClass.Liability, true, false, false,
                    ClosingDebit: 0m, ClosingCredit: 600m,
                    OpeningDebit: 0m, OpeningCredit: 0m,
                    PeriodDebitExYec: 0m, PeriodCreditExYec: 600m,
                    PeriodDebitInclYec: 0m, PeriodCreditInclYec: 600m),
                // Share Capital: Opening Cr 1000
                new(301, "3010", "Share Capital", "رأس المال", AccountClass.Equity, true, false, false,
                    ClosingDebit: 0m, ClosingCredit: 1000m,
                    OpeningDebit: 0m, OpeningCredit: 1000m,
                    PeriodDebitExYec: 0m, PeriodCreditExYec: 0m,
                    PeriodDebitInclYec: 0m, PeriodCreditInclYec: 0m),
                // Revenue: Period Cr 800
                new(401, "4010", "Sales Revenue", "إيرادات المبيعات", AccountClass.Revenue, true, false, false,
                    ClosingDebit: 0m, ClosingCredit: 800m,
                    OpeningDebit: 0m, OpeningCredit: 0m,
                    PeriodDebitExYec: 0m, PeriodCreditExYec: 800m,
                    PeriodDebitInclYec: 0m, PeriodCreditInclYec: 800m),
                // Opex: Period Dr 300
                new(501, "5010", "General Expenses", "مصاريف عامة", AccountClass.Expense, true, false, false,
                    ClosingDebit: 300m, ClosingCredit: 0m,
                    OpeningDebit: 0m, OpeningCredit: 0m,
                    PeriodDebitExYec: 300m, PeriodCreditExYec: 0m,
                    PeriodDebitInclYec: 300m, PeriodCreditInclYec: 0m),
                // Depr Expense: Period Dr 50
                new(502, "5020", "Depreciation Expense", "مصروف الاستهلاك", AccountClass.Expense, true, false, false,
                    ClosingDebit: 50m, ClosingCredit: 0m,
                    OpeningDebit: 0m, OpeningCredit: 0m,
                    PeriodDebitExYec: 50m, PeriodCreditExYec: 0m,
                    PeriodDebitInclYec: 50m, PeriodCreditInclYec: 0m)
            ]);

    [Fact]
    public void BuildPackageOpenYearReconcilesAllFourStatementsWithZeroPlug()
    {
        var request = CreateRequest(CreateBalancedOpenYearPeriod());

        var result = FinancialStatementRules.BuildPackage(request);

        Assert.False(result.HasComparative);
        Assert.False(result.IsDimensionalSubset);
        Assert.Empty(result.Warnings);
        Assert.Equal(FinancialStatementRules.LegalClaimDisclaimer, result.LegalClaimDisclaimer);
        Assert.Equal(64, result.ContentSha256.Length);

        // SOPL
        Assert.Equal(800.000m, result.Sopl.TotalRevenue);
        Assert.Equal(350.000m, result.Sopl.TotalExpenses);
        Assert.Equal(450.000m, result.Sopl.NetIncome);
        Assert.Equal(0.000m, result.Sopl.OtherComprehensiveIncome);
        Assert.Equal(450.000m, result.Sopl.TotalComprehensiveIncome);
        Assert.Null(result.Sopl.ComparativeNetIncome);

        // SOFP: Assets = 750 + 750 + 300 + 400 - 50 = 2150; Liab = 700; Equity = 1000 + 0 + 450 = 1450
        Assert.Equal(2150.000m, result.Sofp.TotalAssets);
        Assert.Equal(700.000m, result.Sofp.TotalLiabilities);
        Assert.Equal(1000.000m, result.Sofp.MappedEquity);
        Assert.Equal(0.000m, result.Sofp.PriorUnclosedEarnings);
        Assert.Equal(450.000m, result.Sofp.CurrentPeriodUnclosedEarnings);
        Assert.Equal(1450.000m, result.Sofp.TotalEquity);
        Assert.Equal(0.000m, result.Sofp.AccountingEquationDifference);
        Assert.True(result.Sofp.IsBalanced);

        // SOCE
        Assert.Equal(1000.000m, result.Soce.OpeningEquity);
        Assert.Equal(450.000m, result.Soce.NetIncome);
        Assert.Equal(0.000m, result.Soce.OtherComprehensiveIncome);
        Assert.Equal(0.000m, result.Soce.OtherEquityMovements);
        Assert.Equal(1450.000m, result.Soce.ClosingEquity);
        Assert.Equal(0.000m, result.Soce.ReconciliationDifferenceToSofp);
        Assert.True(result.Soce.IsReconciled);

        // Cash Flows (IAS 7 Indirect Method):
        // Operating = NetIncome (450) - ΔAR (300) + ΔAccumDepr (50) + ΔAP (100) = 300
        // Investing = -ΔPPE (-400) = -400
        // Financing = +ΔLT Debt (+600) = +600
        // NetChange = 300 - 400 + 600 = 500
        // OpeningCash = 1000, ClosingCash = 750 + 750 = 1500 (internal 150 transfer netted to 0)
        Assert.Equal(300.000m, result.CashFlows.OperatingCashFlow);
        Assert.Equal(-400.000m, result.CashFlows.InvestingCashFlow);
        Assert.Equal(600.000m, result.CashFlows.FinancingCashFlow);
        Assert.Equal(500.000m, result.CashFlows.NetChangeInCash);
        Assert.Equal(1000.000m, result.CashFlows.OpeningCash);
        Assert.Equal(1500.000m, result.CashFlows.ClosingCash);
        Assert.Equal(0.000m, result.CashFlows.ReconciliationDifference);
        Assert.Equal(1500.000m, result.CashFlows.SofpCashAndBankTotal);
        Assert.Equal(0.000m, result.CashFlows.CashToSofpDifference);
        Assert.True(result.CashFlows.IsReconciled);
    }

    [Fact]
    public void BuildPackageClosedYearHasZeroCurrentUnclosedEarningsAndReconciles()
    {
        // Same transactions as open year, plus YEC entry:
        // Dr Revenue 800, Cr Opex 300, Cr Depr 50, Cr Retained Earnings 450.
        var closedPeriod = new StatementPeriodInput(
            Label: "FY 2026 (Closed)",
            FromDate: new DateOnly(2026, 1, 1),
            ToDate: new DateOnly(2026, 12, 31),
            IsYearClosed: true,
            Accounts:
            [
                new(101, "1010", "Main Cash", "الصندوق الرئيسي", AccountClass.Asset, true, true, false,
                    1500m, 750m, 1000m, 0m, 500m, 750m, 500m, 750m),
                new(102, "1020", "Operating Bank", "البنك التشغيلي", AccountClass.Asset, true, false, true,
                    750m, 0m, 0m, 0m, 750m, 0m, 750m, 0m),
                new(110, "1100", "Trade Receivables", "الذمم المدينة", AccountClass.Asset, true, false, false,
                    300m, 0m, 0m, 0m, 300m, 0m, 300m, 0m),
                new(150, "1500", "Equipment", "معدات", AccountClass.Asset, true, false, false,
                    400m, 0m, 0m, 0m, 400m, 0m, 400m, 0m),
                new(151, "1510", "Accumulated Depreciation", "مجمع الاستهلاك", AccountClass.Asset, true, false, false,
                    0m, 50m, 0m, 0m, 0m, 50m, 0m, 50m),
                new(201, "2010", "Trade Payables", "الذمم الدائنة", AccountClass.Liability, true, false, false,
                    0m, 100m, 0m, 0m, 0m, 100m, 0m, 100m),
                new(250, "2500", "Bank Loan", "قرض بنكي", AccountClass.Liability, true, false, false,
                    0m, 600m, 0m, 0m, 0m, 600m, 0m, 600m),
                new(301, "3010", "Share Capital", "رأس المال", AccountClass.Equity, true, false, false,
                    0m, 1000m, 0m, 1000m, 0m, 0m, 0m, 0m),
                // Retained Earnings receives 450 via YEC (ex-YEC is 0, incl-YEC is Cr 450)
                new(302, "3020", "Retained Earnings", "الأرباح المدورة", AccountClass.Equity, true, false, false,
                    0m, 450m, 0m, 0m, 0m, 0m, 0m, 450m),
                // Revenue closed by YEC: PeriodExYec Cr 800, PeriodInclYec Dr 800 Cr 800 -> 0
                new(401, "4010", "Sales Revenue", "إيرادات المبيعات", AccountClass.Revenue, true, false, false,
                    800m, 800m, 0m, 0m, 0m, 800m, 800m, 800m),
                new(501, "5010", "General Expenses", "مصاريف عامة", AccountClass.Expense, true, false, false,
                    300m, 300m, 0m, 0m, 300m, 0m, 300m, 300m),
                new(502, "5020", "Depreciation Expense", "مصروف الاستهلاك", AccountClass.Expense, true, false, false,
                    50m, 50m, 0m, 0m, 50m, 0m, 50m, 50m)
            ]);

        var result = FinancialStatementRules.BuildPackage(CreateRequest(closedPeriod));

        Assert.Equal(450.000m, result.Sopl.NetIncome);
        Assert.Equal(1450.000m, result.Sofp.MappedEquity);
        Assert.Equal(0.000m, result.Sofp.PriorUnclosedEarnings);
        Assert.Equal(0.000m, result.Sofp.CurrentPeriodUnclosedEarnings);
        Assert.Equal(1450.000m, result.Sofp.TotalEquity);
        Assert.True(result.Sofp.IsBalanced);
        Assert.True(result.Soce.IsReconciled);
        Assert.Equal(0.000m, result.Soce.OtherEquityMovements);
        Assert.True(result.CashFlows.IsReconciled);
        Assert.Equal(500.000m, result.CashFlows.NetChangeInCash);
    }

    [Fact]
    public void BuildPackageMultiYearUnclosedPriorEarningsReconcilesSofpAndSoce()
    {
        // Year 1 (unclosed): Cash Dr 1200 (1000 capital + 200 profit), Capital Cr 1000, Revenue Cr 500, Opex Dr 300.
        // Year 2 (open): Cash sales Dr Cash 400 / Cr Revenue 400; Cash opex Dr Opex 150 / Cr Cash 150;
        //                Capital injection Dr Cash 100 / Cr Share Capital 100.
        var period = new StatementPeriodInput(
            Label: "FY 2027 (Prior Unclosed)",
            FromDate: new DateOnly(2027, 1, 1),
            ToDate: new DateOnly(2027, 12, 31),
            IsYearClosed: false,
            Accounts:
            [
                new(101, "1010", "Main Cash", "الصندوق", AccountClass.Asset, true, true, false,
                    ClosingDebit: 1700m, ClosingCredit: 150m,
                    OpeningDebit: 1200m, OpeningCredit: 0m,
                    PeriodDebitExYec: 500m, PeriodCreditExYec: 150m,
                    PeriodDebitInclYec: 500m, PeriodCreditInclYec: 150m),
                new(301, "3010", "Share Capital", "رأس المال", AccountClass.Equity, true, false, false,
                    ClosingDebit: 0m, ClosingCredit: 1100m,
                    OpeningDebit: 0m, OpeningCredit: 1000m,
                    PeriodDebitExYec: 0m, PeriodCreditExYec: 100m,
                    PeriodDebitInclYec: 0m, PeriodCreditInclYec: 100m),
                new(401, "4010", "Sales Revenue", "الإيرادات", AccountClass.Revenue, true, false, false,
                    ClosingDebit: 0m, ClosingCredit: 900m,
                    OpeningDebit: 0m, OpeningCredit: 500m,
                    PeriodDebitExYec: 0m, PeriodCreditExYec: 400m,
                    PeriodDebitInclYec: 0m, PeriodCreditInclYec: 400m),
                new(501, "5010", "General Expenses", "المصاريف", AccountClass.Expense, true, false, false,
                    ClosingDebit: 450m, ClosingCredit: 0m,
                    OpeningDebit: 300m, OpeningCredit: 0m,
                    PeriodDebitExYec: 150m, PeriodCreditExYec: 0m,
                    PeriodDebitInclYec: 150m, PeriodCreditInclYec: 0m)
            ]);

        var result = FinancialStatementRules.BuildPackage(CreateRequest(period));

        Assert.Equal(200.000m, result.Sofp.PriorUnclosedEarnings);
        Assert.Equal(250.000m, result.Sofp.CurrentPeriodUnclosedEarnings);
        Assert.Equal(1100.000m, result.Sofp.MappedEquity);
        Assert.Equal(1550.000m, result.Sofp.TotalEquity);
        Assert.Equal(1550.000m, result.Sofp.TotalAssets);
        Assert.True(result.Sofp.IsBalanced);

        Assert.Equal(1200.000m, result.Soce.OpeningEquity);
        Assert.Equal(250.000m, result.Soce.NetIncome);
        Assert.Equal(100.000m, result.Soce.OtherEquityMovements);
        Assert.Equal(1550.000m, result.Soce.ClosingEquity);
        Assert.True(result.Soce.IsReconciled);

        Assert.Equal(250.000m, result.CashFlows.OperatingCashFlow);
        Assert.Equal(0.000m, result.CashFlows.InvestingCashFlow);
        Assert.Equal(100.000m, result.CashFlows.FinancingCashFlow);
        Assert.Equal(350.000m, result.CashFlows.NetChangeInCash);
        Assert.True(result.CashFlows.IsReconciled);
    }

    [Fact]
    public void BuildPackageWithComparativeComputesVariancesAndNullPercentForZeroPrior()
    {
        // Comparative period (FY 2025): Cash 1000, Capital 1000, Revenue 400, Opex 200 (all cash; no AR, no PPE, no Debt).
        // Opening 2025: Cash 800, Capital 800; Period 2025: Dr Cash 200 Cr Capital 200, Dr Cash 400 Cr Rev 400, Dr Opex 200 Cr Cash 200 -> Cash 1200? Let's keep it exact:
        // Opening 2025: Cash 800, Capital 800.
        // Period 2025: Dr Cash 400 Cr Rev 400; Dr Opex 200 Cr Cash 200 -> Cash closing 1000, NetIncome 200, Equity 1000.
        var comparativePeriod = new StatementPeriodInput(
            Label: "FY 2025",
            FromDate: new DateOnly(2025, 1, 1),
            ToDate: new DateOnly(2025, 12, 31),
            IsYearClosed: false,
            Accounts:
            [
                new(101, "1010", "Main Cash", "الصندوق", AccountClass.Asset, true, true, false,
                    ClosingDebit: 1200m, ClosingCredit: 200m,
                    OpeningDebit: 800m, OpeningCredit: 0m,
                    PeriodDebitExYec: 400m, PeriodCreditExYec: 200m,
                    PeriodDebitInclYec: 400m, PeriodCreditInclYec: 200m),
                new(301, "3010", "Share Capital", "رأس المال", AccountClass.Equity, true, false, false,
                    ClosingDebit: 0m, ClosingCredit: 800m,
                    OpeningDebit: 0m, OpeningCredit: 800m,
                    PeriodDebitExYec: 0m, PeriodCreditExYec: 0m,
                    PeriodDebitInclYec: 0m, PeriodCreditInclYec: 0m),
                new(401, "4010", "Sales Revenue", "الإيرادات", AccountClass.Revenue, true, false, false,
                    ClosingDebit: 0m, ClosingCredit: 400m,
                    OpeningDebit: 0m, OpeningCredit: 0m,
                    PeriodDebitExYec: 0m, PeriodCreditExYec: 400m,
                    PeriodDebitInclYec: 0m, PeriodCreditInclYec: 400m),
                new(501, "5010", "General Expenses", "المصاريف", AccountClass.Expense, true, false, false,
                    ClosingDebit: 200m, ClosingCredit: 0m,
                    OpeningDebit: 0m, OpeningCredit: 0m,
                    PeriodDebitExYec: 200m, PeriodCreditExYec: 0m,
                    PeriodDebitInclYec: 200m, PeriodCreditInclYec: 0m)
            ]);

        var request = CreateRequest(
            currentPeriod: CreateBalancedOpenYearPeriod(),
            comparativePeriod: comparativePeriod,
            comparativeMappingDrifted: true);

        var result = FinancialStatementRules.BuildPackage(request);

        Assert.True(result.HasComparative);
        Assert.Contains(result.Warnings, warning => warning.Contains("drifted", StringComparison.OrdinalIgnoreCase));

        Assert.Equal(400.000m, result.Sopl.ComparativeTotalRevenue);
        Assert.Equal(200.000m, result.Sopl.ComparativeTotalExpenses);
        Assert.Equal(200.000m, result.Sopl.ComparativeNetIncome);
        Assert.Equal(1000.000m, result.Sofp.ComparativeTotalAssets);
        Assert.Equal(1000.000m, result.Sofp.ComparativeTotalEquity);
        Assert.Equal(200.000m, result.CashFlows.ComparativeOperatingCashFlow);

        var revLine = result.Sopl.Lines.Single(line => line.LineCode == "PL-REV");
        Assert.Equal(800.000m, revLine.CurrentAmount);
        Assert.Equal(400.000m, revLine.ComparativeAmount);
        Assert.Equal(400.000m, revLine.VarianceAmount);
        Assert.Equal(100.00m, revLine.VariancePercent);

        // AR was 0 in prior year -> VariancePercent MUST be null (zero-prior guard)
        var arLine = result.Sofp.Lines.Single(line => line.LineCode == "BS-AR");
        Assert.Equal(300.000m, arLine.CurrentAmount);
        Assert.Equal(0.000m, arLine.ComparativeAmount);
        Assert.Equal(300.000m, arLine.VarianceAmount);
        Assert.Null(arLine.VariancePercent);
    }

    [Fact]
    public void ComputeVarianceHandlesZeroPositiveAndNegativePriorAmounts()
    {
        var zeroPrior = FinancialStatementRules.ComputeVariance(250.000m, 0.000m);
        Assert.Equal(250.000m, zeroPrior.VarianceAmount);
        Assert.Null(zeroPrior.VariancePercent);

        var positivePrior = FinancialStatementRules.ComputeVariance(150.000m, 100.000m);
        Assert.Equal(50.000m, positivePrior.VarianceAmount);
        Assert.Equal(50.00m, positivePrior.VariancePercent);

        var negativePrior = FinancialStatementRules.ComputeVariance(-50.000m, -200.000m);
        Assert.Equal(150.000m, negativePrior.VarianceAmount);
        Assert.Equal(75.00m, negativePrior.VariancePercent);
    }

    [Fact]
    public void BuildPackageRejectsUnmappedActiveAccountOnFullStatement()
    {
        var mappingsWithoutAr = CreateStandardMappings()
            .Where(mapping => mapping.AccountId != 110)
            .ToArray();

        var request = CreateRequest(
            currentPeriod: CreateBalancedOpenYearPeriod(),
            mappings: mappingsWithoutAr);

        var ex = Assert.Throws<FinancialStatementDomainException>(() =>
            FinancialStatementRules.BuildPackage(request));

        Assert.Equal(FinancialStatementRules.UnmappedActiveAccountErrorCode, ex.ErrorCode);
    }

    [Fact]
    public void BuildPackageRejectsDuplicateAccountMapping()
    {
        var duplicateMappings = CreateStandardMappings()
            .Append(new StatementAccountMappingEntry(101, "BS-AR"))
            .ToArray();

        var request = CreateRequest(
            currentPeriod: CreateBalancedOpenYearPeriod(),
            mappings: duplicateMappings);

        var ex = Assert.Throws<FinancialStatementDomainException>(() =>
            FinancialStatementRules.BuildPackage(request));

        Assert.Equal(FinancialStatementRules.DuplicateAccountMappingErrorCode, ex.ErrorCode);
    }

    [Fact]
    public void BuildPackageRejectsOutOfBalanceSofpOnFullStatement()
    {
        var unbalancedPeriod = new StatementPeriodInput(
            Label: "FY 2026 Broken",
            FromDate: new DateOnly(2026, 1, 1),
            ToDate: new DateOnly(2026, 12, 31),
            IsYearClosed: false,
            Accounts:
            [
                new(101, "1010", "Main Cash", "الصندوق", AccountClass.Asset, true, true, false,
                    1000m, 0m, 1000m, 0m, 0m, 0m, 0m, 0m),
                new(301, "3010", "Share Capital", "رأس المال", AccountClass.Equity, true, false, false,
                    0m, 999m, 0m, 999m, 0m, 0m, 0m, 0m)
            ]);

        var ex = Assert.Throws<FinancialStatementDomainException>(() =>
            FinancialStatementRules.BuildPackage(CreateRequest(unbalancedPeriod)));

        Assert.Equal(FinancialStatementRules.SofpOutOfBalanceErrorCode, ex.ErrorCode);
    }

    [Fact]
    public void BuildPackageRejectsUnreconciledCashFlowOnFullStatement()
    {
        // SOFP and SOCE are balanced (Cash closing = 1000, Capital = 1000),
        // but Cash opening is 900 with 0 period movement -> OpeningCash(900) + NetChange(0) != ClosingCash(1000).
        var brokenCashFlowPeriod = new StatementPeriodInput(
            Label: "FY 2026 Cash Flow Drift",
            FromDate: new DateOnly(2026, 1, 1),
            ToDate: new DateOnly(2026, 12, 31),
            IsYearClosed: false,
            Accounts:
            [
                new(101, "1010", "Main Cash", "الصندوق", AccountClass.Asset, true, true, false,
                    ClosingDebit: 1000m, ClosingCredit: 0m,
                    OpeningDebit: 900m, OpeningCredit: 0m,
                    PeriodDebitExYec: 0m, PeriodCreditExYec: 0m,
                    PeriodDebitInclYec: 0m, PeriodCreditInclYec: 0m),
                new(301, "3010", "Share Capital", "رأس المال", AccountClass.Equity, true, false, false,
                    ClosingDebit: 0m, ClosingCredit: 1000m,
                    OpeningDebit: 0m, OpeningCredit: 1000m,
                    PeriodDebitExYec: 0m, PeriodCreditExYec: 0m,
                    PeriodDebitInclYec: 0m, PeriodCreditInclYec: 0m)
            ]);

        var ex = Assert.Throws<FinancialStatementDomainException>(() =>
            FinancialStatementRules.BuildPackage(CreateRequest(brokenCashFlowPeriod)));

        Assert.Equal(FinancialStatementRules.CashFlowReconciliationFailedErrorCode, ex.ErrorCode);
    }

    [Fact]
    public void BuildPackageDimensionalSubsetEmitsWarningsInsteadOfThrowingOrPlugging()
    {
        var branchPeriod = new StatementPeriodInput(
            Label: "FY 2026 Amman Branch",
            FromDate: new DateOnly(2026, 1, 1),
            ToDate: new DateOnly(2026, 12, 31),
            IsYearClosed: false,
            Accounts:
            [
                new(110, "1100", "Trade Receivables", "الذمم المدينة", AccountClass.Asset, true, false, false,
                    300m, 0m, 0m, 0m, 300m, 0m, 300m, 0m),
                new(401, "4010", "Sales Revenue", "الإيرادات", AccountClass.Revenue, true, false, false,
                    0m, 500m, 0m, 0m, 0m, 500m, 0m, 500m)
            ]);

        var request = CreateRequest(
            currentPeriod: branchPeriod,
            dimensionKind: FinancialStatementDimensionKind.Branch,
            dimensionId: 7,
            dimensionLabel: "Amman HQ",
            isDimensionalSubset: true);

        var result = FinancialStatementRules.BuildPackage(request);

        Assert.True(result.IsDimensionalSubset);
        Assert.False(result.Sofp.IsBalanced);
        Assert.Equal(-200.000m, result.Sofp.AccountingEquationDifference);
        Assert.Contains(result.Warnings, warning => warning.Contains("Amman HQ", StringComparison.Ordinal));
        Assert.Contains(result.Warnings, warning => warning.Contains("accounting equation difference", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void BuildPackageProducesDeterministicContentSha256IndependentOfInputOrder()
    {
        var originalPeriod = CreateBalancedOpenYearPeriod();
        var reversedPeriod = originalPeriod with
        {
            Accounts = originalPeriod.Accounts.Reverse().ToArray()
        };

        var resultA = FinancialStatementRules.BuildPackage(CreateRequest(originalPeriod));
        var resultB = FinancialStatementRules.BuildPackage(CreateRequest(
            currentPeriod: reversedPeriod,
            lines: CreateStandardLines().Reverse().ToArray(),
            mappings: CreateStandardMappings().Reverse().ToArray()));

        Assert.Equal(resultA.ContentSha256, resultB.ContentSha256);

        var differentDatePeriod = originalPeriod with
        {
            ToDate = new DateOnly(2026, 12, 30)
        };
        var resultC = FinancialStatementRules.BuildPackage(CreateRequest(differentDatePeriod));

        Assert.NotEqual(resultA.ContentSha256, resultC.ContentSha256);
    }

    [Fact]
    public void BuildPackageComputesRealOciRevaluationSurplusAndReconcilesAllFourStatementsWithZeroDifference()
    {
        // Add an IAS 16 upward revaluation of PPE by 200.000 JOD:
        // Dr PPE (150) 200, Cr Revaluation Surplus - OCI (305, Equity) 200.
        var basePeriod = CreateBalancedOpenYearPeriod();
        var updatedAccounts = basePeriod.Accounts
            .Select(account => account.AccountId == 150
                ? account with
                {
                    ClosingDebit = account.ClosingDebit + 200m,
                    PeriodDebitExYec = account.PeriodDebitExYec + 200m,
                    PeriodDebitInclYec = account.PeriodDebitInclYec + 200m
                }
                : account)
            .Append(new AccountStatementInput(
                AccountId: 305,
                AccountCode: "3050",
                AccountNameEn: "PPE Revaluation Surplus (OCI)",
                AccountNameAr: "فائض إعادة تقييم الممتلكات (الدخل الشامل الآخر)",
                AccountClass: AccountClass.Equity,
                IsPostingAccount: true,
                IsCashAccount: false,
                IsBankAccount: false,
                ClosingDebit: 0m,
                ClosingCredit: 200m,
                OpeningDebit: 0m,
                OpeningCredit: 0m,
                PeriodDebitExYec: 0m,
                PeriodCreditExYec: 200m,
                PeriodDebitInclYec: 0m,
                PeriodCreditInclYec: 200m))
            .ToArray();

        var lines = CreateStandardLines()
            .Append(new ReportMappingLineSpec(
                LineCode: "SOPL-OCI-REVAL",
                StatementKind: ReportStatementKind.StatementOfProfitOrLossAndOci,
                SectionCode: "OCI_REVALUATION",
                DisplayOrder: 100,
                NameEn: "Revaluation Surplus on PPE (OCI)",
                NameAr: "فائض إعادة تقييم الممتلكات",
                ExpectedAccountClass: AccountClass.Equity,
                IsContraAllowed: true,
                LinkedPolicyCode: "POL-IAS16"))
            .ToArray();

        var mappings = CreateStandardMappings()
            .Append(new StatementAccountMappingEntry(305, "SOPL-OCI-REVAL"))
            .ToArray();

        var request = CreateRequest(
            currentPeriod: basePeriod with { Accounts = updatedAccounts },
            lines: lines,
            mappings: mappings);

        var result = FinancialStatementRules.BuildPackage(request);

        // SOPL & OCI: NetIncome unchanged (450), OCI = 200, TotalComprehensiveIncome = 650
        Assert.Equal(800.000m, result.Sopl.TotalRevenue);
        Assert.Equal(350.000m, result.Sopl.TotalExpenses);
        Assert.Equal(450.000m, result.Sopl.NetIncome);
        Assert.Equal(200.000m, result.Sopl.OtherComprehensiveIncome);
        Assert.Equal(650.000m, result.Sopl.TotalComprehensiveIncome);

        var ociLine = Assert.Single(result.Sopl.Lines, line => line.LineCode == "SOPL-OCI-REVAL");
        Assert.Equal(200.000m, ociLine.CurrentAmount);

        // SOFP: Assets increased by 200 (2150 -> 2350), Equity increased by 200 (1450 -> 1650)
        Assert.Equal(2350.000m, result.Sofp.TotalAssets);
        Assert.Equal(700.000m, result.Sofp.TotalLiabilities);
        Assert.Equal(1650.000m, result.Sofp.TotalEquity);
        Assert.Equal(0.000m, result.Sofp.AccountingEquationDifference);
        Assert.True(result.Sofp.IsBalanced);

        // SOCE: Opening 1000 + NetIncome 450 + OCI 200 + OtherEquityMovements 0 = 1650
        Assert.Equal(1000.000m, result.Soce.OpeningEquity);
        Assert.Equal(450.000m, result.Soce.NetIncome);
        Assert.Equal(200.000m, result.Soce.OtherComprehensiveIncome);
        Assert.Equal(0.000m, result.Soce.OtherEquityMovements);
        Assert.Equal(1650.000m, result.Soce.ClosingEquity);
        Assert.Equal(0.000m, result.Soce.ReconciliationDifferenceToSofp);
        Assert.True(result.Soce.IsReconciled);

        // Cash Flows: Zero unexplained difference
        Assert.Equal(0.000m, result.CashFlows.ReconciliationDifference);
        Assert.Equal(0.000m, result.CashFlows.CashToSofpDifference);
        Assert.True(result.CashFlows.IsReconciled);
    }

    [Fact]
    public void BuildPackageComputesRealOciFromIncomeStatementClassAccountsWithoutAffectingNetIncome()
    {
        // OCI gain recorded on a Revenue-class OCI account (4900) against PPE (150):
        // Dr PPE 125, Cr OCI Revaluation Gain 125.
        var basePeriod = CreateBalancedOpenYearPeriod();
        var updatedAccounts = basePeriod.Accounts
            .Select(account => account.AccountId == 150
                ? account with
                {
                    ClosingDebit = account.ClosingDebit + 125m,
                    PeriodDebitExYec = account.PeriodDebitExYec + 125m,
                    PeriodDebitInclYec = account.PeriodDebitInclYec + 125m
                }
                : account)
            .Append(new AccountStatementInput(
                AccountId: 490,
                AccountCode: "4900",
                AccountNameEn: "OCI Revaluation Gain",
                AccountNameAr: "أرباح إعادة تقييم ضمن الدخل الشامل الآخر",
                AccountClass: AccountClass.Revenue,
                IsPostingAccount: true,
                IsCashAccount: false,
                IsBankAccount: false,
                ClosingDebit: 0m,
                ClosingCredit: 125m,
                OpeningDebit: 0m,
                OpeningCredit: 0m,
                PeriodDebitExYec: 0m,
                PeriodCreditExYec: 125m,
                PeriodDebitInclYec: 0m,
                PeriodCreditInclYec: 125m))
            .ToArray();

        var lines = CreateStandardLines()
            .Append(new ReportMappingLineSpec(
                LineCode: "OCI-REVAL-GAIN",
                StatementKind: ReportStatementKind.StatementOfProfitOrLossAndOci,
                SectionCode: "OCI",
                DisplayOrder: 110,
                NameEn: "Other Comprehensive Income - Revaluation Gain",
                NameAr: "الدخل الشامل الآخر - أرباح إعادة التقييم",
                ExpectedAccountClass: AccountClass.Revenue,
                IsContraAllowed: false,
                LinkedPolicyCode: "POL-IAS16"))
            .ToArray();

        var mappings = CreateStandardMappings()
            .Append(new StatementAccountMappingEntry(490, "OCI-REVAL-GAIN"))
            .ToArray();

        var request = CreateRequest(
            currentPeriod: basePeriod with { Accounts = updatedAccounts },
            lines: lines,
            mappings: mappings);

        var result = FinancialStatementRules.BuildPackage(request);

        Assert.Equal(800.000m, result.Sopl.TotalRevenue);
        Assert.Equal(350.000m, result.Sopl.TotalExpenses);
        Assert.Equal(450.000m, result.Sopl.NetIncome);
        Assert.Equal(125.000m, result.Sopl.OtherComprehensiveIncome);
        Assert.Equal(575.000m, result.Sopl.TotalComprehensiveIncome);
        Assert.Equal(0.000m, result.Sofp.AccountingEquationDifference);
        Assert.True(result.Sofp.IsBalanced);
        Assert.Equal(0.000m, result.Soce.ReconciliationDifferenceToSofp);
        Assert.True(result.Soce.IsReconciled);
        Assert.Equal(0.000m, result.CashFlows.ReconciliationDifference);
        Assert.True(result.CashFlows.IsReconciled);
    }

    [Fact]
    public void BuildPackageExcludesNonCashEquityOciFromFinancingCashFlowWithZeroVariance()
    {
        // Non-cash upward PPE revaluation of 200.000 JOD:
        // Dr PPE (150, Asset/Investing) 200, Cr Revaluation Surplus - OCI (305, Equity/OCI) 200.
        // Baseline FinancingCashFlow = 0; revaluation must NOT create a fake +200 financing inflow
        // and must offset the non-cash PPE movement in Investing with 0.000 cash flow variance.
        var basePeriod = CreateBalancedOpenYearPeriod();
        var baseline = FinancialStatementRules.BuildPackage(CreateRequest(currentPeriod: basePeriod));

        var updatedAccounts = basePeriod.Accounts
            .Select(account => account.AccountId == 150
                ? account with
                {
                    ClosingDebit = account.ClosingDebit + 200m,
                    PeriodDebitExYec = account.PeriodDebitExYec + 200m,
                    PeriodDebitInclYec = account.PeriodDebitInclYec + 200m
                }
                : account)
            .Append(new AccountStatementInput(
                AccountId: 305,
                AccountCode: "3050",
                AccountNameEn: "PPE Revaluation Surplus (OCI)",
                AccountNameAr: "فائض إعادة تقييم الممتلكات (الدخل الشامل الآخر)",
                AccountClass: AccountClass.Equity,
                IsPostingAccount: true,
                IsCashAccount: false,
                IsBankAccount: false,
                ClosingDebit: 0m,
                ClosingCredit: 200m,
                OpeningDebit: 0m,
                OpeningCredit: 0m,
                PeriodDebitExYec: 0m,
                PeriodCreditExYec: 200m,
                PeriodDebitInclYec: 0m,
                PeriodCreditInclYec: 200m))
            .ToArray();

        var lines = CreateStandardLines()
            .Append(new ReportMappingLineSpec(
                LineCode: "SOPL-OCI-REVAL",
                StatementKind: ReportStatementKind.StatementOfProfitOrLossAndOci,
                SectionCode: "OCI_REVALUATION",
                DisplayOrder: 100,
                NameEn: "Revaluation Surplus on PPE (OCI)",
                NameAr: "فائض إعادة تقييم الممتلكات",
                ExpectedAccountClass: AccountClass.Equity,
                IsContraAllowed: true,
                LinkedPolicyCode: "POL-IAS16"))
            .ToArray();

        var mappings = CreateStandardMappings()
            .Append(new StatementAccountMappingEntry(305, "SOPL-OCI-REVAL"))
            .ToArray();

        var result = FinancialStatementRules.BuildPackage(CreateRequest(
            currentPeriod: basePeriod with { Accounts = updatedAccounts },
            lines: lines,
            mappings: mappings));

        // Financing cash flow must remain unchanged from baseline (no fake +200 financing inflow from OCI revaluation).
        Assert.Equal(baseline.CashFlows.FinancingCashFlow, result.CashFlows.FinancingCashFlow);
        Assert.DoesNotContain(
            result.CashFlows.Lines,
            line => line.Section == CashFlowSection.Financing && line.LineCode.Contains("SOPL-OCI-REVAL", StringComparison.OrdinalIgnoreCase));

        // Investing cash flow must remain unchanged from baseline because CF-INV-NONCASH-REVALUATION offsets PPE.
        Assert.Equal(baseline.CashFlows.InvestingCashFlow, result.CashFlows.InvestingCashFlow);
        var nonCashRevalLine = Assert.Single(
            result.CashFlows.Lines,
            line => line.LineCode == FinancialStatementRules.CashFlowNonCashRevaluationLineCode);
        Assert.Equal(CashFlowSection.Investing, nonCashRevalLine.Section);
        Assert.Equal(200.000m, nonCashRevalLine.CurrentAmount);

        // Cash flow reconciliation variance must be exactly 0.000.
        Assert.Equal(0.000m, result.CashFlows.ReconciliationDifference);
        Assert.Equal(0.000m, result.CashFlows.CashToSofpDifference);
        Assert.True(result.CashFlows.IsReconciled);

        // Standalone non-cash revaluation period (zero financing debt/equity issuances): FinancingCashFlow == 0.000.
        var revalOnlyPeriod = basePeriod with
        {
            Label = "FY 2026 Non-Cash Reval",
            Accounts =
            [
                new AccountStatementInput(
                    AccountId: 101, AccountCode: "1000", AccountNameEn: "Cash", AccountNameAr: "النقد",
                    AccountClass: AccountClass.Asset, IsPostingAccount: true, IsCashAccount: true, IsBankAccount: false,
                    ClosingDebit: 1000m, ClosingCredit: 0m, OpeningDebit: 1000m, OpeningCredit: 0m,
                    PeriodDebitExYec: 0m, PeriodCreditExYec: 0m, PeriodDebitInclYec: 0m, PeriodCreditInclYec: 0m),
                new AccountStatementInput(
                    AccountId: 150, AccountCode: "1500", AccountNameEn: "Equipment", AccountNameAr: "المعدات",
                    AccountClass: AccountClass.Asset, IsPostingAccount: true, IsCashAccount: false, IsBankAccount: false,
                    ClosingDebit: 200m, ClosingCredit: 0m, OpeningDebit: 0m, OpeningCredit: 0m,
                    PeriodDebitExYec: 200m, PeriodCreditExYec: 0m, PeriodDebitInclYec: 200m, PeriodCreditInclYec: 0m),
                new AccountStatementInput(
                    AccountId: 301, AccountCode: "3000", AccountNameEn: "Share Capital", AccountNameAr: "رأس المال",
                    AccountClass: AccountClass.Equity, IsPostingAccount: true, IsCashAccount: false, IsBankAccount: false,
                    ClosingDebit: 0m, ClosingCredit: 1000m, OpeningDebit: 0m, OpeningCredit: 1000m,
                    PeriodDebitExYec: 0m, PeriodCreditExYec: 0m, PeriodDebitInclYec: 0m, PeriodCreditInclYec: 0m),
                new AccountStatementInput(
                    AccountId: 305, AccountCode: "3050", AccountNameEn: "PPE Revaluation Surplus (OCI)", AccountNameAr: "فائض إعادة تقييم الممتلكات",
                    AccountClass: AccountClass.Equity, IsPostingAccount: true, IsCashAccount: false, IsBankAccount: false,
                    ClosingDebit: 0m, ClosingCredit: 200m, OpeningDebit: 0m, OpeningCredit: 0m,
                    PeriodDebitExYec: 0m, PeriodCreditExYec: 200m, PeriodDebitInclYec: 0m, PeriodCreditInclYec: 200m)
            ]
        };

        var revalOnlyResult = FinancialStatementRules.BuildPackage(CreateRequest(
            currentPeriod: revalOnlyPeriod,
            lines: lines,
            mappings: mappings));

        Assert.Equal(0.000m, revalOnlyResult.CashFlows.OperatingCashFlow);
        Assert.Equal(0.000m, revalOnlyResult.CashFlows.InvestingCashFlow);
        Assert.Equal(0.000m, revalOnlyResult.CashFlows.FinancingCashFlow);
        Assert.Equal(0.000m, revalOnlyResult.CashFlows.NetChangeInCash);
        Assert.Equal(0.000m, revalOnlyResult.CashFlows.ReconciliationDifference);
        Assert.True(revalOnlyResult.CashFlows.IsReconciled);
    }
}
