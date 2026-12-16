using LedgerFlow.Domain.Parties;

namespace LedgerFlow.Domain.Tests;

public sealed class PartyMasterRulesTests
{
    [Fact]
    public void CustomerCannotCarryPayableDefault()
    {
        var errors = PartyMasterRules.Validate(new PartyDefinition(
            "C001",
            PartyType.Customer,
            "Customer",
            "عميل",
            null,
            null,
            null,
            null,
            null,
            10,
            20,
            null));

        Assert.Contains(
            errors,
            error => error.Contains("Customer cannot declare a default payable account", StringComparison.Ordinal));
    }

    [Fact]
    public void SupplierCannotCarryReceivableDefault()
    {
        var errors = PartyMasterRules.Validate(new PartyDefinition(
            "S001",
            PartyType.Supplier,
            "Supplier",
            "مورد",
            null,
            null,
            null,
            null,
            null,
            10,
            20,
            null));

        Assert.Contains(
            errors,
            error => error.Contains("Supplier cannot declare a default receivable account", StringComparison.Ordinal));
    }

    [Fact]
    public void BilingualBothPartyPassesStructuralValidation()
    {
        var errors = PartyMasterRules.Validate(new PartyDefinition(
            "B001",
            PartyType.Both,
            "Trading Partner",
            "شريك تجاري",
            null,
            null,
            "Amman",
            null,
            null,
            10,
            20,
            "Bilingual master"));

        Assert.Empty(errors);
    }
}
