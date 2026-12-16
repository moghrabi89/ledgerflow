using System.Windows.Input;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class KeyboardAccessibilityFoundationTests
{
    [Theory]
    [InlineData(Key.N, ModifierKeys.Control, AccountingShortcutAction.NewDraft)]
    [InlineData(Key.S, ModifierKeys.Control, AccountingShortcutAction.SaveDraft)]
    [InlineData(Key.F, ModifierKeys.Control, AccountingShortcutAction.Search)]
    [InlineData(Key.P, ModifierKeys.Control, AccountingShortcutAction.PrintPreview)]
    [InlineData(Key.F5, ModifierKeys.None, AccountingShortcutAction.Refresh)]
    [InlineData(Key.Escape, ModifierKeys.None, AccountingShortcutAction.Cancel)]
    public void GovernedAccountingShortcutsResolveDeterministically(
        Key key,
        ModifierKeys modifiers,
        AccountingShortcutAction expected)
    {
        Assert.Equal(expected, AccountingKeyboardShortcutRouter.Resolve(key, modifiers));
    }

    [Theory]
    [InlineData(Key.Enter, ModifierKeys.None)]
    [InlineData(Key.Down, ModifierKeys.Alt)]
    [InlineData(Key.N, ModifierKeys.Control | ModifierKeys.Shift)]
    public void NonGovernedKeysRemainAvailableToNativeControlBehavior(
        Key key,
        ModifierKeys modifiers)
    {
        Assert.Equal(
            AccountingShortcutAction.None,
            AccountingKeyboardShortcutRouter.Resolve(key, modifiers));
    }

    [Fact]
    public void ValidationSummaryStateIsExplicitAndPrintShortcutIsInformational()
    {
        var viewModel = new AccessibilityProbeViewModel();

        Assert.False(viewModel.HasValidationSummary);

        viewModel.SetValidationSummary("Validation problem.");
        Assert.True(viewModel.HasValidationSummary);

        viewModel.AnnouncePrintPreviewShortcut();
        Assert.False(viewModel.HasValidationSummary);
        Assert.Contains("Print/Preview", viewModel.StatusMessage, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(HomePersona.Administrator, PermissionKeys.UsersManage)]
    [InlineData(HomePersona.Accountant, PermissionKeys.JournalCreate)]
    [InlineData(HomePersona.ReviewerAuditor, PermissionKeys.AuditView)]
    [InlineData(HomePersona.Support, PermissionKeys.DocumentsView)]
    public void HomePersonaIsDerivedFromEffectiveServerPermissions(
        HomePersona expected,
        string permission)
    {
        var resolver = new HomeRoleProfileResolver();
        var user = new AuthenticatedUserResponse(
            7,
            "user",
            "Test User",
            [permission]);

        var profile = resolver.Resolve(user);

        Assert.Equal(expected, profile.Persona);
    }

    [Fact]
    public void MissingAuthenticatedContextUsesNeutralGeneralHome()
    {
        var resolver = new HomeRoleProfileResolver();

        Assert.Equal(HomePersona.General, resolver.Resolve(null).Persona);
    }

    private sealed class AccessibilityProbeViewModel()
        : LocalizedViewModelBase(new LocalizationService("en-US"))
    {
        public void SetValidationSummary(string message) =>
            SetStatus("CommonMessage", message);
    }
}
