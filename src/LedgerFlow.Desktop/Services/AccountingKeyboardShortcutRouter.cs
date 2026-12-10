using System.Windows.Input;

namespace LedgerFlow.Desktop.Services;

public enum AccountingShortcutAction
{
    None = 0,
    NewDraft = 1,
    SaveDraft = 2,
    Search = 3,
    PrintPreview = 4,
    Refresh = 5,
    Cancel = 6
}

public static class AccountingKeyboardShortcutRouter
{
    public static AccountingShortcutAction Resolve(
        Key key,
        ModifierKeys modifiers)
    {
        if (modifiers == ModifierKeys.Control)
        {
            return key switch
            {
                Key.N => AccountingShortcutAction.NewDraft,
                Key.S => AccountingShortcutAction.SaveDraft,
                Key.F => AccountingShortcutAction.Search,
                Key.P => AccountingShortcutAction.PrintPreview,
                _ => AccountingShortcutAction.None
            };
        }

        if (modifiers == ModifierKeys.None)
        {
            return key switch
            {
                Key.F5 => AccountingShortcutAction.Refresh,
                Key.Escape => AccountingShortcutAction.Cancel,
                _ => AccountingShortcutAction.None
            };
        }

        return AccountingShortcutAction.None;
    }
}
