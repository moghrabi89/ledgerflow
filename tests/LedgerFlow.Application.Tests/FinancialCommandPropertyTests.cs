using LedgerFlow.Application.FinancialCommands;

namespace LedgerFlow.Application.Tests;

public sealed class FinancialCommandPropertyTests
{
    private const int GeneratedCaseCount = 256;

    [Fact]
    public void GeneratedFinancialCommandHashesAreDeterministicMaterialSensitiveAndTypeSeparated()
    {
        var random = new Random(0x17C0DE);

        for (var caseIndex = 0; caseIndex < GeneratedCaseCount; caseIndex++)
        {
            var entityId = random.NextInt64(1, long.MaxValue);
            var rowVersion = new byte[8];
            random.NextBytes(rowVersion);
            var changedRowVersion = rowVersion.ToArray();
            changedRowVersion[caseIndex % changedRowVersion.Length] ^= 0x5A;

            var manual = FinancialCommandRequestHash.ForManualJournalPost(entityId, rowVersion);
            var manualRepeat = FinancialCommandRequestHash.ForManualJournalPost(entityId, rowVersion.ToArray());
            var manualDifferentEntity = FinancialCommandRequestHash.ForManualJournalPost(entityId + 1, rowVersion);
            var manualDifferentVersion = FinancialCommandRequestHash.ForManualJournalPost(entityId, changedRowVersion);
            var receipt = FinancialCommandRequestHash.ForReceiptVoucherPost(entityId, rowVersion);
            var payment = FinancialCommandRequestHash.ForPaymentVoucherPost(entityId, rowVersion);

            Assert.Equal(32, manual.Length);
            Assert.Equal(manual, manualRepeat);
            Assert.NotEqual(manual, manualDifferentEntity);
            Assert.NotEqual(manual, manualDifferentVersion);
            Assert.NotEqual(manual, receipt);
            Assert.NotEqual(receipt, payment);
        }
    }

    [Fact]
    public void GeneratedReversalHashesNormalizeReasonWhitespaceButPreserveMaterialChanges()
    {
        var random = new Random(0x17BEEF);

        for (var caseIndex = 0; caseIndex < GeneratedCaseCount; caseIndex++)
        {
            var entityId = random.NextInt64(1, long.MaxValue);
            var postingDate = new DateOnly(2026, 1, 1).AddDays(random.Next(0, 365));
            var reason = $"Generated correction {caseIndex}";
            var rowVersion = new byte[8];
            random.NextBytes(rowVersion);

            var receipt = FinancialCommandRequestHash.ForReceiptVoucherReversal(
                entityId,
                rowVersion,
                postingDate,
                reason);
            var receiptWhitespace = FinancialCommandRequestHash.ForReceiptVoucherReversal(
                entityId,
                rowVersion.ToArray(),
                postingDate,
                $"  {reason}  ");
            var receiptDifferentDate = FinancialCommandRequestHash.ForReceiptVoucherReversal(
                entityId,
                rowVersion,
                postingDate.AddDays(1),
                reason);
            var payment = FinancialCommandRequestHash.ForPaymentVoucherReversal(
                entityId,
                rowVersion,
                postingDate,
                reason);
            var journal = FinancialCommandRequestHash.ForJournalReversal(
                entityId,
                postingDate,
                reason);

            Assert.Equal(receipt, receiptWhitespace);
            Assert.NotEqual(receipt, receiptDifferentDate);
            Assert.NotEqual(receipt, payment);
            Assert.NotEqual(receipt, journal);
        }
    }
}
