using LedgerFlow.Domain.Purchasing;

namespace LedgerFlow.Domain.Tests;

public sealed class SupplierStatementTests
{
    [Fact]
    public void RunningBalanceAccumulatesCreditsAndDebitsInDateOrder()
    {
        SupplierStatementEntry[] entries =
        [
            new(new DateOnly(2026, 12, 10), "PAY-1", SupplierStatementEntryKind.Payment, 60m, 0m),
            new(new DateOnly(2026, 12, 1), "PI-1", SupplierStatementEntryKind.Invoice, 0m, 116m),
            new(new DateOnly(2026, 12, 5), "DN-1", SupplierStatementEntryKind.DebitNote, 16m, 0m)
        ];

        var statement = SupplierStatementBuilder.Build("JOD", 40m, entries);

        Assert.Equal(40m, statement.OpeningBalance);
        Assert.Equal(3, statement.Lines.Count);
        Assert.Equal("PI-1", statement.Lines[0].Entry.DocumentNumber);
        Assert.Equal(156m, statement.Lines[0].RunningBalance);
        Assert.Equal(140m, statement.Lines[1].RunningBalance);
        Assert.Equal(80m, statement.Lines[2].RunningBalance);
        Assert.Equal(76m, statement.TotalDebit);
        Assert.Equal(116m, statement.TotalCredit);
        Assert.Equal(80m, statement.ClosingBalance);
        Assert.Equal(statement.OpeningBalance + statement.TotalCredit - statement.TotalDebit, statement.ClosingBalance);
    }

    [Fact]
    public void SameDayEntriesKeepTheirSuppliedOrder()
    {
        var day = new DateOnly(2026, 12, 1);
        SupplierStatementEntry[] entries =
        [
            new(day, "A", SupplierStatementEntryKind.Invoice, 0m, 10m),
            new(day, "B", SupplierStatementEntryKind.Payment, 4m, 0m)
        ];

        var statement = SupplierStatementBuilder.Build("JOD", 0m, entries);

        Assert.Equal("A", statement.Lines[0].Entry.DocumentNumber);
        Assert.Equal(10m, statement.Lines[0].RunningBalance);
        Assert.Equal(6m, statement.Lines[1].RunningBalance);
    }

    [Fact]
    public void EmptyStatementClosesAtTheOpeningBalance()
    {
        var statement = SupplierStatementBuilder.Build("JOD", 12.5m, []);

        Assert.Empty(statement.Lines);
        Assert.Equal(12.5m, statement.ClosingBalance);
    }

    [Fact]
    public void EntriesMustCarryExactlyOneNonNegativeSide()
    {
        var day = new DateOnly(2026, 12, 1);

        Assert.Throws<ArgumentException>(() => SupplierStatementBuilder.Build(
            "JOD",
            0m,
            [new SupplierStatementEntry(day, "X", SupplierStatementEntryKind.Invoice, 1m, 1m)]));
        Assert.Throws<ArgumentException>(() => SupplierStatementBuilder.Build(
            "JOD",
            0m,
            [new SupplierStatementEntry(day, "X", SupplierStatementEntryKind.Invoice, -1m, 0m)]));
    }
}
