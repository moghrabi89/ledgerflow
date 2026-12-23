using LedgerFlow.Api.Security;
using LedgerFlow.Application.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class PasswordHashIterationTests
{
    [Fact]
    public void NewHashesVerifyWithoutRehash()
    {
        var service = new AspNetPasswordHashService();
        var hash = service.HashPassword("Correct-Horse-Battery-9");

        Assert.Equal(
            PasswordVerificationOutcome.Success,
            service.VerifyHashedPassword(hash, "Correct-Horse-Battery-9"));
        Assert.Equal(
            PasswordVerificationOutcome.Failed,
            service.VerifyHashedPassword(hash, "wrong-password"));
    }

    [Fact]
    public void LegacyHundredThousandIterationHashRequiresRehash()
    {
        var legacy = new PasswordHasher<object>(
            Options.Create(new PasswordHasherOptions { IterationCount = 100_000 }));
        var legacyHash = legacy.HashPassword(new object(), "Correct-Horse-Battery-9");

        var service = new AspNetPasswordHashService();

        Assert.Equal(
            PasswordVerificationOutcome.SuccessRehashNeeded,
            service.VerifyHashedPassword(legacyHash, "Correct-Horse-Battery-9"));
    }
}
