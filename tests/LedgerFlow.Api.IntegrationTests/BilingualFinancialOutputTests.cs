using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Printing;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class BilingualFinancialOutputTests
{
    [Fact]
    public void ArabicTrialBalanceUsesRtlLocalizedLabelsAndAuthoritativeCompanyIdentity()
    {
        var layout = ReportPrintTemplates.TrialBalance(
            TrialBalanceModel(),
            "0.1.0",
            FinancialOutputLocalizer.ArabicCultureName);

        Assert.Equal(FlowDirection.RightToLeft, layout.ContentFlowDirection);
        Assert.Equal("ar-JO", layout.CultureName);
        Assert.Equal("ميزان المراجعة", layout.Title);
        Assert.Equal("التقارير المالية", layout.CompanyHeader);
        Assert.NotNull(layout.CompanyIdentityLine);
        Assert.Contains("الرقم الضريبي: TAX-1", layout.CompanyIdentityLine!, StringComparison.Ordinal);
        Assert.Contains("الرقم الوطني/رقم الشركة: COMP-1", layout.CompanyIdentityLine!, StringComparison.Ordinal);

        var items = layout.Blocks
            .OfType<PrintKeyValueBlock>()
            .SelectMany(block => block.Items)
            .ToArray();
        Assert.Contains(items, item => item.Label == "حركة مدين");
        Assert.Contains(
            items,
            item => item.Label == "الفرق" &&
                    item.Value.Contains('0') &&
                    item.Value.Contains("د.أ", StringComparison.Ordinal));

        var columns = layout.Blocks
            .OfType<PrintTableBlock>()
            .SelectMany(block => block.Columns)
            .Select(column => column.Header)
            .ToArray();
        Assert.Contains("الحساب", columns);
        Assert.Contains("ختامي دائن", columns);

        var accountValue = layout.Blocks
            .OfType<PrintTableBlock>()
            .SelectMany(block => block.Rows)
            .SelectMany(row => row)
            .First(value => value.StartsWith("1110", StringComparison.Ordinal));
        Assert.Equal("1110 — النقدية / Cash", accountValue);
    }

    [Fact]
    public void EnglishOutputPreservesThreeDecimalJodAndConfiguredHeader()
    {
        var layout = ReportPrintTemplates.TrialBalance(
            TrialBalanceModel(),
            "0.1.0",
            FinancialOutputLocalizer.EnglishCultureName);

        Assert.Equal(FlowDirection.LeftToRight, layout.ContentFlowDirection);
        Assert.Equal("Trial Balance", layout.Title);
        Assert.Equal("Financial Reports", layout.CompanyHeader);
        Assert.Equal("Tax Registration No: TAX-1 | National / Company No: COMP-1", layout.CompanyIdentityLine);

        var items = layout.Blocks
            .OfType<PrintKeyValueBlock>()
            .SelectMany(block => block.Items)
            .ToArray();
        Assert.Contains(
            items,
            item => item.Label == "Period Debit" && item.Value == "200.000 JOD");
        Assert.Contains(
            items,
            item => item.Label == "Difference" && item.Value == "0.000 JOD");
    }

    [Fact]
    public void EnglishAndArabicPdfSamplesRenderFromTheExactFixedDocument()
    {
        RunOnSta(() =>
        {
            foreach (var culture in new[]
                     {
                         FinancialOutputLocalizer.EnglishCultureName,
                         FinancialOutputLocalizer.ArabicCultureName
                     })
            {
                var layout = ReportPrintTemplates.TrialBalance(
                    TrialBalanceModel(),
                    "0.1.0",
                    culture);
                var document = FixedDocumentRenderer.Render(layout);
                var directory = Path.Combine(
                    Path.GetTempPath(),
                    $"ledgerflow-bilingual-output-{Guid.NewGuid():N}");
                Directory.CreateDirectory(directory);
                var path = Path.Combine(directory, $"{culture}.pdf");

                try
                {
                    var result = new FixedDocumentPdfExporter().Export(
                        document,
                        layout,
                        path);

                    Assert.True(result.PageCount > 0);
                    Assert.Equal(64, result.ArtifactSha256.Length);
                    Assert.True(File.Exists(result.FullPath));
                    var page = Assert.IsType<FixedPage>(document.Pages[0].Child);
                    var flowContainers = Descendants<StackPanel>(page).ToArray();
                    Assert.NotEmpty(flowContainers);
                    Assert.Contains(
                        flowContainers,
                        panel => panel.FlowDirection == layout.ContentFlowDirection);
                }
                finally
                {
                    Directory.Delete(directory, recursive: true);
                }
            }
        });
    }

    [Fact]
    public void LogoRenderingIsRestrictedToTheTrustedBrandingDirectory()
    {
        RunOnSta(() =>
        {
            var brandingDirectory = Path.Combine(AppContext.BaseDirectory, "branding");
            Directory.CreateDirectory(brandingDirectory);
            var assetName = $"ledgerflow-test-{Guid.NewGuid():N}.png";
            var assetPath = Path.Combine(brandingDirectory, assetName);
            File.WriteAllBytes(
                assetPath,
                Convert.FromBase64String(
                    "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII="));

            try
            {
                var safe = ReportPrintTemplates.TrialBalance(
                    TrialBalanceModel(),
                    "0.1.0",
                    FinancialOutputLocalizer.EnglishCultureName) with
                {
                    CompanyLogoAssetName = assetName
                };
                var document = FixedDocumentRenderer.Render(safe);
                Assert.Contains(
                    Descendants<Image>(document.Pages[0].Child!),
                    image => image.Source is not null);

                var unsafeLayout = safe with { CompanyLogoAssetName = "../outside.png" };
                Assert.Throws<InvalidOperationException>(
                    () => FixedDocumentRenderer.Render(unsafeLayout));
            }
            finally
            {
                File.Delete(assetPath);
            }
        });
    }

    private static TrialBalancePrintModelResponse TrialBalanceModel() =>
        new(
            new ReportPrintContextResponse(
                1,
                "LFT",
                "LedgerFlow Test Company",
                "شركة ليدجرفلو التجريبية",
                "JOD",
                3,
                "TrialBalance",
                new DateTime(2026, 12, 10, 11, 0, 0, DateTimeKind.Utc),
                7,
                "TAX-1",
                "COMP-1",
                "Financial Reports",
                "التقارير المالية",
                null),
            new TrialBalanceReportResponse(
                new DateOnly(2026, 1, 1),
                new DateOnly(2026, 12, 31),
                10.000m,
                10.000m,
                200.000m,
                200.000m,
                125.000m,
                125.000m,
                0.000m,
                [
                    new TrialBalanceRowResponse(
                        110,
                        "1110",
                        "Cash",
                        "النقدية",
                        "Debit",
                        1.000m,
                        0m,
                        2.000m,
                        0m,
                        3.000m,
                        0m)
                ]));

    private static IEnumerable<T> Descendants<T>(DependencyObject root)
        where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var index = 0; index < count; index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T match)
            {
                yield return match;
            }

            foreach (var descendant in Descendants<T>(child))
            {
                yield return descendant;
            }
        }
    }

    private static void RunOnSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}
