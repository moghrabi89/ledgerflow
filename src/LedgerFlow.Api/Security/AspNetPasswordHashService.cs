using System.Security.Cryptography;
using LedgerFlow.Application.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace LedgerFlow.Api.Security;

public sealed class AspNetPasswordHashService : IPasswordHashService
{
    private static readonly PasswordSubject Subject = new();
    private readonly PasswordHasher<PasswordSubject> _passwordHasher;

    public AspNetPasswordHashService()
    {
        _passwordHasher = new PasswordHasher<PasswordSubject>(Options.Create(new PasswordHasherOptions()));
        DummyHash = _passwordHasher.HashPassword(
            Subject,
            Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));
    }

    public string DummyHash { get; }

    public string HashPassword(string password)
    {
        ArgumentNullException.ThrowIfNull(password);
        return _passwordHasher.HashPassword(Subject, password);
    }

    public PasswordVerificationOutcome VerifyHashedPassword(
        string hashedPassword,
        string providedPassword)
    {
        ArgumentNullException.ThrowIfNull(hashedPassword);
        ArgumentNullException.ThrowIfNull(providedPassword);

        PasswordVerificationResult result;
        try
        {
            result = _passwordHasher.VerifyHashedPassword(Subject, hashedPassword, providedPassword);
        }
        catch (FormatException)
        {
            return PasswordVerificationOutcome.Failed;
        }

        return result switch
        {
            PasswordVerificationResult.Success => PasswordVerificationOutcome.Success,
            PasswordVerificationResult.SuccessRehashNeeded => PasswordVerificationOutcome.SuccessRehashNeeded,
            _ => PasswordVerificationOutcome.Failed
        };
    }

    private sealed class PasswordSubject;
}
