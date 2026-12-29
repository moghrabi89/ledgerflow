using System.Globalization;
using System.Windows;
using LedgerFlow.Contracts;

namespace LedgerFlow.Desktop.Printing;

public static class PayrollPrintTemplates
{
    public static PrintLayoutDocument Payslip(
        PayrollPayslipPrintModelResponse model,
        string applicationVersion,
        string? cultureName = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(model.Payslip);
        ValidateContext(model.Context, applicationVersion);

        var isArabic = IsArabicCulture(cultureName);
        var payslip = model.Payslip;
        var employeeName = isArabic && !string.IsNullOrWhiteSpace(payslip.EmployeeFullNameAr)
            ? payslip.EmployeeFullNameAr
            : payslip.EmployeeFullNameEn;

        var blocks = new List<PrintLayoutBlock>
        {
            new PrintParagraphBlock(
                L(isArabic, "Employee & Payroll Run Details", "بيانات الموظف ودورة الرواتب"),
                PrintParagraphRole.SectionHeading),
            new PrintKeyValueBlock(
            [
                new PrintKeyValueItem(L(isArabic, "Payroll Run No.", "رقم دورة الرواتب"), payslip.RunNo),
                new PrintKeyValueItem(L(isArabic, "Run Status", "حالة الدورة"), payslip.RunStatus),
                new PrintKeyValueItem(L(isArabic, "Pay Date", "تاريخ الصرف"), Date(payslip.PayDate)),
                new PrintKeyValueItem(L(isArabic, "Employee Code", "رمز الموظف"), payslip.EmployeeCode),
                new PrintKeyValueItem(L(isArabic, "Employee Name", "اسم الموظف"), employeeName),
                new PrintKeyValueItem(L(isArabic, "National ID (Masked)", "الرقم الوطني (مخفي جزئياً)"), payslip.NationalIdMasked),
                new PrintKeyValueItem(L(isArabic, "Bank / IBAN", "البنك / الآيبان"), FormatBank(payslip.BankName, payslip.IbanMasked))
            ]),
            new PrintParagraphBlock(
                L(isArabic, "Earnings & Statutory Deductions", "المستحقات والاقتطاعات النظامية"),
                PrintParagraphRole.SectionHeading),
            new PrintTableBlock(
            [
                new PrintTableColumn(L(isArabic, "Component", "البند"), 2.2d),
                new PrintTableColumn(L(isArabic, "Amount", "المبلغ"), 1.0d, TextAlignment.Right)
            ],
            [
                [L(isArabic, "Base Salary", "الراتب الأساسي"), Money(payslip.BaseSalary, model.Context)],
                [L(isArabic, "Housing Allowance", "بدل السكن"), Money(payslip.HousingAllowance, model.Context)],
                [L(isArabic, "Transport Allowance", "بدل المواصلات"), Money(payslip.TransportAllowance, model.Context)],
                [L(isArabic, "Other Fixed Allowance", "بدلات ثابتة أخرى"), Money(payslip.OtherFixedAllowance, model.Context)],
                [L(isArabic, "Gross Salary", "إجمالي الراتب"), Money(payslip.GrossSalary, model.Context)],
                [L(isArabic, "Insurable Salary (SSC)", "الراتب الخاضع للضمان"), Money(payslip.InsurableSalary, model.Context)],
                [L(isArabic, "Employee Social Security", "اقتطاع الضمان الاجتماعي (الموظف)"), Money(payslip.EmployeeSscAmount, model.Context)],
                [L(isArabic, "Employer Social Security (Info)", "مساهمة الضمان الاجتماعي (صاحب العمل)"), Money(payslip.EmployerSscAmount, model.Context)],
                [L(isArabic, "Income Tax Withholding", "ضريبة الدخل المقتطعة"), Money(payslip.IncomeTaxAmount, model.Context)],
                [L(isArabic, "Other Deductions", "اقتطاعات أخرى"), Money(payslip.OtherDeductionsAmount, model.Context)],
                [L(isArabic, "Net Pay", "صافي الراتب المستحق"), Money(payslip.NetPay, model.Context)]
            ])
        };

        return CreateDocument(
            model.Context,
            applicationVersion,
            cultureName,
            subtitle: $"{payslip.RunNo} | {payslip.EmployeeCode} | {Date(payslip.PayDate)}",
            pageProfile: PrintPageProfiles.A4Portrait,
            blocks: blocks,
            traceIdentity: $"PAYSLIP-{payslip.PayrollRunId.ToString(CultureInfo.InvariantCulture)}-{payslip.EmployeeId.ToString(CultureInfo.InvariantCulture)}",
            auditIdentity: new PrintAuditIdentity("PayrollPayslip", payslip.PayrollRunId, $"{payslip.RunNo}-{payslip.EmployeeCode}"));
    }

    public static PrintLayoutDocument Register(
        PayrollRegisterPrintModelResponse model,
        string applicationVersion,
        string? cultureName = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(model.Register);
        ValidateContext(model.Context, applicationVersion);

        var isArabic = IsArabicCulture(cultureName);
        var summary = model.Register.Summary;
        var lines = model.Register.Lines;

        var blocks = new List<PrintLayoutBlock>
        {
            new PrintParagraphBlock(
                L(isArabic, "Payroll Run Summary", "ملخص دورة الرواتب"),
                PrintParagraphRole.SectionHeading),
            new PrintKeyValueBlock(
            [
                new PrintKeyValueItem(L(isArabic, "Payroll Run No.", "رقم دورة الرواتب"), summary.RunNo),
                new PrintKeyValueItem(L(isArabic, "Run Kind", "نوع الدورة"), summary.RunKind),
                new PrintKeyValueItem(L(isArabic, "Status", "الحالة"), summary.Status),
                new PrintKeyValueItem(L(isArabic, "Pay Date", "تاريخ الصرف"), Date(summary.PayDate)),
                new PrintKeyValueItem(L(isArabic, "Employees", "عدد الموظفين"), summary.EmployeeCount.ToString(CultureInfo.InvariantCulture)),
                new PrintKeyValueItem(L(isArabic, "Total Gross", "إجمالي الرواتب"), Money(summary.TotalGrossSalary, model.Context)),
                new PrintKeyValueItem(L(isArabic, "Total Employee SSC", "إجمالي ضمان الموظفين"), Money(summary.TotalEmployeeSsc, model.Context)),
                new PrintKeyValueItem(L(isArabic, "Total Employer SSC", "إجمالي ضمان صاحب العمل"), Money(summary.TotalEmployerSsc, model.Context)),
                new PrintKeyValueItem(L(isArabic, "Total Income Tax", "إجمالي ضريبة الدخل"), Money(summary.TotalIncomeTax, model.Context)),
                new PrintKeyValueItem(L(isArabic, "Total Net Pay", "إجمالي صافي الرواتب"), Money(summary.TotalNetPay, model.Context))
            ]),
            new PrintParagraphBlock(
                L(isArabic, "Employee Register Lines", "بنود كشف الرواتب"),
                PrintParagraphRole.SectionHeading),
            new PrintTableBlock(
            [
                new PrintTableColumn(L(isArabic, "Code", "الرمز"), 0.8d),
                new PrintTableColumn(L(isArabic, "Employee", "الموظف"), 1.6d),
                new PrintTableColumn(L(isArabic, "Gross", "الإجمالي"), 1.0d, TextAlignment.Right),
                new PrintTableColumn(L(isArabic, "Emp. SSC", "ضمان الموظف"), 0.9d, TextAlignment.Right),
                new PrintTableColumn(L(isArabic, "Er. SSC", "ضمان المنشأة"), 0.9d, TextAlignment.Right),
                new PrintTableColumn(L(isArabic, "Tax", "الضريبة"), 0.9d, TextAlignment.Right),
                new PrintTableColumn(L(isArabic, "Net Pay", "الصافي"), 1.0d, TextAlignment.Right)
            ],
            lines.Select(line => (IReadOnlyList<string>)
            [
                line.EmployeeCode,
                isArabic && !string.IsNullOrWhiteSpace(line.EmployeeFullNameAr)
                    ? line.EmployeeFullNameAr
                    : line.EmployeeFullNameEn,
                Money(line.GrossSalary, model.Context),
                Money(line.EmployeeSscAmount, model.Context),
                Money(line.EmployerSscAmount, model.Context),
                Money(line.IncomeTaxAmount, model.Context),
                Money(line.NetPay, model.Context)
            ]).ToArray())
        };

        return CreateDocument(
            model.Context,
            applicationVersion,
            cultureName,
            subtitle: $"{summary.RunNo} | {summary.RunKind} | {Date(summary.PayDate)}",
            pageProfile: PrintPageProfiles.A4Landscape,
            blocks: blocks,
            traceIdentity: $"PAYROLL-RUN-{summary.Id.ToString(CultureInfo.InvariantCulture)}",
            auditIdentity: new PrintAuditIdentity("PayrollRun", summary.Id, summary.RunNo));
    }

    private static PrintLayoutDocument CreateDocument(
        PayrollPrintContextResponse context,
        string applicationVersion,
        string? cultureName,
        string subtitle,
        PrintPageProfile pageProfile,
        IReadOnlyList<PrintLayoutBlock> blocks,
        string traceIdentity,
        PrintAuditIdentity auditIdentity)
    {
        var isArabic = IsArabicCulture(cultureName);
        var effectiveCulture = isArabic ? "ar-JO" : "en-US";
        var title = isArabic && !string.IsNullOrWhiteSpace(context.TitleAr)
            ? context.TitleAr
            : context.TitleEn;
        var header = isArabic && !string.IsNullOrWhiteSpace(context.ReportHeaderAr)
            ? context.ReportHeaderAr
            : context.ReportHeaderEn;

        var identityParts = new List<string>(2);
        if (!string.IsNullOrWhiteSpace(context.TaxRegistrationNo))
        {
            identityParts.Add($"{L(isArabic, "Tax No.", "الرقم الضريبي")}: {context.TaxRegistrationNo}");
        }

        if (!string.IsNullOrWhiteSpace(context.NationalOrCompanyNo))
        {
            identityParts.Add($"{L(isArabic, "Company No.", "الرقم الوطني للمنشأة")}: {context.NationalOrCompanyNo}");
        }

        return new PrintLayoutDocument(
            CompanyNameEn: context.CompanyNameEn,
            CompanyNameAr: context.CompanyNameAr,
            Title: title,
            Subtitle: subtitle,
            GeneratedAtUtc: context.GeneratedAtUtc,
            GeneratedBy: context.GeneratedByUserId.ToString(CultureInfo.InvariantCulture),
            ApplicationVersion: applicationVersion,
            IsReprint: false,
            PageProfile: pageProfile,
            Blocks: blocks,
            TraceIdentity: traceIdentity,
            AuditIdentity: auditIdentity,
            CultureName: effectiveCulture,
            ContentFlowDirection: isArabic ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
            CompanyHeader: header,
            CompanyLogoAssetName: context.ReportLogoAssetName,
            CompanyIdentityLine: identityParts.Count == 0 ? null : string.Join(" | ", identityParts));
    }

    private static void ValidateContext(
        PayrollPrintContextResponse context,
        string applicationVersion)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationVersion);
    }

    private static bool IsArabicCulture(string? cultureName) =>
        !string.IsNullOrWhiteSpace(cultureName) &&
        cultureName.StartsWith("ar", StringComparison.OrdinalIgnoreCase);

    private static string L(bool isArabic, string english, string arabic) =>
        isArabic ? arabic : english;

    private static string Money(decimal value, PayrollPrintContextResponse context) =>
        string.Format(
            CultureInfo.InvariantCulture,
            $"{{0:N{context.CurrencyScale}}} {context.BaseCurrencyCode}",
            value);

    private static string Date(DateOnly date) =>
        date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string FormatBank(string? bankName, string? ibanMasked)
    {
        if (string.IsNullOrWhiteSpace(bankName) && string.IsNullOrWhiteSpace(ibanMasked))
        {
            return "-";
        }

        if (string.IsNullOrWhiteSpace(bankName))
        {
            return ibanMasked!;
        }

        if (string.IsNullOrWhiteSpace(ibanMasked))
        {
            return bankName;
        }

        return $"{bankName} ({ibanMasked})";
    }
}
