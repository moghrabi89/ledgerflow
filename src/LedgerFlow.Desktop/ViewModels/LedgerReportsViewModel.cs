using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Reflection;
using CommunityToolkit.Mvvm.Input;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Printing;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Desktop.ViewModels;

public sealed record CashBankSummaryRow(
    long AccountId,
    string AccountCode,
    string AccountNameEn,
    string? AccountNameAr,
    string Category,
    decimal OpeningNet,
    decimal PeriodDebit,
    decimal PeriodCredit,
    decimal ClosingNet);

public sealed class LedgerReportsViewModel : LocalizedViewModelBase
{
    private readonly ILedgerReportsApiClient _client;
    private readonly OutputDeliveryWorkflow? _outputDeliveryWorkflow;

    private string _fromDate;
    private string _toDate;
    private int _selectedTabIndex;
    private AccountResponse? _selectedAccount;
    private PartyResponse? _selectedParty;
    private string _selectedPartyStatementType = "Customer";
    private bool _isBusy;
    private PrintLayoutDocument? _lastTrialBalancePrintDocument;
    private string _trialBalancePdfExportPath = string.Empty;

    private TrialBalanceReportResponse? _trialBalanceReport;
    private decimal _trialBalanceTotalOpeningDebit;
    private decimal _trialBalanceTotalOpeningCredit;
    private decimal _trialBalanceTotalPeriodDebit;
    private decimal _trialBalanceTotalPeriodCredit;
    private decimal _trialBalanceTotalClosingDebit;
    private decimal _trialBalanceTotalClosingCredit;
    private decimal _trialBalanceDifference;
    private bool _isTrialBalanceBalanced;

    private GeneralLedgerReportResponse? _generalLedgerReport;
    private string _generalLedgerAccountDisplay = "-";
    private string _generalLedgerOpeningBalanceDisplay = "-";
    private decimal _generalLedgerPeriodDebit;
    private decimal _generalLedgerPeriodCredit;
    private string _generalLedgerClosingBalanceDisplay = "-";

    private AccountStatementReportResponse? _accountStatementReport;
    private string _accountStatementAccountDisplay = "-";
    private string _accountStatementOpeningBalanceDisplay = "-";
    private decimal _accountStatementPeriodDebit;
    private decimal _accountStatementPeriodCredit;
    private string _accountStatementClosingBalanceDisplay = "-";

    private PartyStatementReportResponse? _partyStatementReport;
    private string _partyStatementPartyDisplay = "-";
    private string _partyStatementOpeningBalanceDisplay = "-";
    private decimal _partyStatementPeriodDebit;
    private decimal _partyStatementPeriodCredit;
    private string _partyStatementClosingBalanceDisplay = "-";

    private GeneralJournalReportResponse? _journalRegisterReport;
    private decimal _journalRegisterTotalDebit;
    private decimal _journalRegisterTotalCredit;
    private decimal _journalRegisterDifference;
    private bool _isJournalRegisterBalanced;

    private decimal _cashBankTotalCash;
    private decimal _cashBankTotalBank;
    private decimal _cashBankGrandTotal;

    public LedgerReportsViewModel(
        ILedgerReportsApiClient client,
        LocalizationService? localizationService = null,
        OutputDeliveryWorkflow? outputDeliveryWorkflow = null)
        : base(localizationService)
    {
        _client = client;
        _outputDeliveryWorkflow = outputDeliveryWorkflow;

        var today = DateOnly.FromDateTime(DateTime.Today);
        _fromDate = new DateOnly(today.Year, 1, 1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        _toDate = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        LoadWorkspaceCommand = new AsyncRelayCommand(LoadWorkspaceAsync, () => !IsBusy);
        LoadTrialBalanceCommand = new AsyncRelayCommand(LoadTrialBalanceAsync, () => !IsBusy);
        PrintTrialBalanceCommand = new AsyncRelayCommand(PrintTrialBalanceAsync, () => !IsBusy);
        ExportTrialBalancePdfCommand = new AsyncRelayCommand(ExportTrialBalancePdfAsync, () => !IsBusy);
        LoadGeneralLedgerCommand = new AsyncRelayCommand(LoadGeneralLedgerAsync, () => !IsBusy);
        LoadAccountStatementCommand = new AsyncRelayCommand(LoadAccountStatementAsync, () => !IsBusy);
        LoadPartyStatementCommand = new AsyncRelayCommand(LoadPartyStatementAsync, () => !IsBusy);
        LoadJournalRegisterCommand = new AsyncRelayCommand(LoadJournalRegisterAsync, () => !IsBusy);
        LoadCashBankSummaryCommand = new AsyncRelayCommand(LoadCashBankSummaryAsync, () => !IsBusy);
    }

    public IReadOnlyList<string> PartyStatementTypeOptions { get; } =
    [
        "Customer",
        "Supplier"
    ];

    public ObservableCollection<AccountResponse> Accounts { get; } = [];

    public ObservableCollection<PartyResponse> Parties { get; } = [];

    public ObservableCollection<TrialBalanceRowResponse> TrialBalanceRows { get; } = [];

    public ObservableCollection<GeneralLedgerLineResponse> GeneralLedgerLines { get; } = [];

    public ObservableCollection<GeneralLedgerLineResponse> AccountStatementLines { get; } = [];

    public ObservableCollection<PartyStatementLineResponse> PartyStatementLines { get; } = [];

    public ObservableCollection<GeneralJournalLineResponse> JournalRegisterLines { get; } = [];

    public ObservableCollection<CashBankSummaryRow> CashBankSummaryRows { get; } = [];

    public string FromDate
    {
        get => _fromDate;
        set => SetProperty(ref _fromDate, value);
    }

    public string ToDate
    {
        get => _toDate;
        set => SetProperty(ref _toDate, value);
    }

    public int SelectedTabIndex
    {
        get => _selectedTabIndex;
        set => SetProperty(ref _selectedTabIndex, value);
    }

    public AccountResponse? SelectedAccount
    {
        get => _selectedAccount;
        set => SetProperty(ref _selectedAccount, value);
    }

    public PartyResponse? SelectedParty
    {
        get => _selectedParty;
        set => SetProperty(ref _selectedParty, value);
    }

    public string SelectedPartyStatementType
    {
        get => _selectedPartyStatementType;
        set => SetProperty(ref _selectedPartyStatementType, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                LoadWorkspaceCommand.NotifyCanExecuteChanged();
                LoadTrialBalanceCommand.NotifyCanExecuteChanged();
                PrintTrialBalanceCommand.NotifyCanExecuteChanged();
                ExportTrialBalancePdfCommand.NotifyCanExecuteChanged();
                LoadGeneralLedgerCommand.NotifyCanExecuteChanged();
                LoadAccountStatementCommand.NotifyCanExecuteChanged();
                LoadPartyStatementCommand.NotifyCanExecuteChanged();
                LoadJournalRegisterCommand.NotifyCanExecuteChanged();
                LoadCashBankSummaryCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public TrialBalanceReportResponse? TrialBalanceReport
    {
        get => _trialBalanceReport;
        private set => SetProperty(ref _trialBalanceReport, value);
    }

    public decimal TrialBalanceTotalOpeningDebit
    {
        get => _trialBalanceTotalOpeningDebit;
        private set => SetProperty(ref _trialBalanceTotalOpeningDebit, value);
    }

    public decimal TrialBalanceTotalOpeningCredit
    {
        get => _trialBalanceTotalOpeningCredit;
        private set => SetProperty(ref _trialBalanceTotalOpeningCredit, value);
    }

    public decimal TrialBalanceTotalPeriodDebit
    {
        get => _trialBalanceTotalPeriodDebit;
        private set => SetProperty(ref _trialBalanceTotalPeriodDebit, value);
    }

    public decimal TrialBalanceTotalPeriodCredit
    {
        get => _trialBalanceTotalPeriodCredit;
        private set => SetProperty(ref _trialBalanceTotalPeriodCredit, value);
    }

    public decimal TrialBalanceTotalClosingDebit
    {
        get => _trialBalanceTotalClosingDebit;
        private set => SetProperty(ref _trialBalanceTotalClosingDebit, value);
    }

    public decimal TrialBalanceTotalClosingCredit
    {
        get => _trialBalanceTotalClosingCredit;
        private set => SetProperty(ref _trialBalanceTotalClosingCredit, value);
    }

    public decimal TrialBalanceDifference
    {
        get => _trialBalanceDifference;
        private set => SetProperty(ref _trialBalanceDifference, value);
    }

    public bool IsTrialBalanceBalanced
    {
        get => _isTrialBalanceBalanced;
        private set => SetProperty(ref _isTrialBalanceBalanced, value);
    }

    public GeneralLedgerReportResponse? GeneralLedgerReport
    {
        get => _generalLedgerReport;
        private set => SetProperty(ref _generalLedgerReport, value);
    }

    public string GeneralLedgerAccountDisplay
    {
        get => _generalLedgerAccountDisplay;
        private set => SetProperty(ref _generalLedgerAccountDisplay, value);
    }

    public string GeneralLedgerOpeningBalanceDisplay
    {
        get => _generalLedgerOpeningBalanceDisplay;
        private set => SetProperty(ref _generalLedgerOpeningBalanceDisplay, value);
    }

    public decimal GeneralLedgerPeriodDebit
    {
        get => _generalLedgerPeriodDebit;
        private set => SetProperty(ref _generalLedgerPeriodDebit, value);
    }

    public decimal GeneralLedgerPeriodCredit
    {
        get => _generalLedgerPeriodCredit;
        private set => SetProperty(ref _generalLedgerPeriodCredit, value);
    }

    public string GeneralLedgerClosingBalanceDisplay
    {
        get => _generalLedgerClosingBalanceDisplay;
        private set => SetProperty(ref _generalLedgerClosingBalanceDisplay, value);
    }

    public AccountStatementReportResponse? AccountStatementReport
    {
        get => _accountStatementReport;
        private set => SetProperty(ref _accountStatementReport, value);
    }

    public string AccountStatementAccountDisplay
    {
        get => _accountStatementAccountDisplay;
        private set => SetProperty(ref _accountStatementAccountDisplay, value);
    }

    public string AccountStatementOpeningBalanceDisplay
    {
        get => _accountStatementOpeningBalanceDisplay;
        private set => SetProperty(ref _accountStatementOpeningBalanceDisplay, value);
    }

    public decimal AccountStatementPeriodDebit
    {
        get => _accountStatementPeriodDebit;
        private set => SetProperty(ref _accountStatementPeriodDebit, value);
    }

    public decimal AccountStatementPeriodCredit
    {
        get => _accountStatementPeriodCredit;
        private set => SetProperty(ref _accountStatementPeriodCredit, value);
    }

    public string AccountStatementClosingBalanceDisplay
    {
        get => _accountStatementClosingBalanceDisplay;
        private set => SetProperty(ref _accountStatementClosingBalanceDisplay, value);
    }

    public PartyStatementReportResponse? PartyStatementReport
    {
        get => _partyStatementReport;
        private set => SetProperty(ref _partyStatementReport, value);
    }

    public string PartyStatementPartyDisplay
    {
        get => _partyStatementPartyDisplay;
        private set => SetProperty(ref _partyStatementPartyDisplay, value);
    }

    public string PartyStatementOpeningBalanceDisplay
    {
        get => _partyStatementOpeningBalanceDisplay;
        private set => SetProperty(ref _partyStatementOpeningBalanceDisplay, value);
    }

    public decimal PartyStatementPeriodDebit
    {
        get => _partyStatementPeriodDebit;
        private set => SetProperty(ref _partyStatementPeriodDebit, value);
    }

    public decimal PartyStatementPeriodCredit
    {
        get => _partyStatementPeriodCredit;
        private set => SetProperty(ref _partyStatementPeriodCredit, value);
    }

    public string PartyStatementClosingBalanceDisplay
    {
        get => _partyStatementClosingBalanceDisplay;
        private set => SetProperty(ref _partyStatementClosingBalanceDisplay, value);
    }

    public GeneralJournalReportResponse? JournalRegisterReport
    {
        get => _journalRegisterReport;
        private set => SetProperty(ref _journalRegisterReport, value);
    }

    public decimal JournalRegisterTotalDebit
    {
        get => _journalRegisterTotalDebit;
        private set => SetProperty(ref _journalRegisterTotalDebit, value);
    }

    public decimal JournalRegisterTotalCredit
    {
        get => _journalRegisterTotalCredit;
        private set => SetProperty(ref _journalRegisterTotalCredit, value);
    }

    public decimal JournalRegisterDifference
    {
        get => _journalRegisterDifference;
        private set => SetProperty(ref _journalRegisterDifference, value);
    }

    public bool IsJournalRegisterBalanced
    {
        get => _isJournalRegisterBalanced;
        private set => SetProperty(ref _isJournalRegisterBalanced, value);
    }

    public decimal CashBankTotalCash
    {
        get => _cashBankTotalCash;
        private set => SetProperty(ref _cashBankTotalCash, value);
    }

    public decimal CashBankTotalBank
    {
        get => _cashBankTotalBank;
        private set => SetProperty(ref _cashBankTotalBank, value);
    }

    public decimal CashBankGrandTotal
    {
        get => _cashBankGrandTotal;
        private set => SetProperty(ref _cashBankGrandTotal, value);
    }

    public PrintLayoutDocument? LastTrialBalancePrintDocument
    {
        get => _lastTrialBalancePrintDocument;
        private set => SetProperty(ref _lastTrialBalancePrintDocument, value);
    }

    public string TrialBalancePdfExportPath
    {
        get => _trialBalancePdfExportPath;
        set => SetProperty(ref _trialBalancePdfExportPath, value ?? string.Empty);
    }

    public IAsyncRelayCommand LoadWorkspaceCommand { get; }

    public IAsyncRelayCommand LoadTrialBalanceCommand { get; }

    public IAsyncRelayCommand PrintTrialBalanceCommand { get; }

    public IAsyncRelayCommand ExportTrialBalancePdfCommand { get; }

    public IAsyncRelayCommand LoadGeneralLedgerCommand { get; }

    public IAsyncRelayCommand LoadAccountStatementCommand { get; }

    public IAsyncRelayCommand LoadPartyStatementCommand { get; }

    public IAsyncRelayCommand LoadJournalRegisterCommand { get; }

    public IAsyncRelayCommand LoadCashBankSummaryCommand { get; }

    public async Task LoadWorkspaceAsync(CancellationToken cancellationToken = default)
    {
        if (!TryParseDateRange(out var fromDate, out var toDate))
        {
            return;
        }

        await ExecuteAsync(async () =>
        {
            var accounts = await _client.ListPostingAccountsAsync(cancellationToken);
            ReplaceCollection(Accounts, accounts);
            if (SelectedAccount is null)
            {
                SelectedAccount = Accounts.FirstOrDefault();
            }

            var parties = await _client.ListPartiesAsync(cancellationToken: cancellationToken);
            ReplaceCollection(Parties, parties);
            if (SelectedParty is null)
            {
                SelectedParty = Parties.FirstOrDefault();
            }

            var trialBalance = await _client.GetTrialBalanceAsync(fromDate, toDate, cancellationToken);
            ApplyTrialBalance(trialBalance);
            RebuildCashBankSummary(trialBalance);

            SetStatus(
                "LedgerRepWorkspaceLoaded",
                TrialBalanceRows.Count,
                Accounts.Count,
                Parties.Count);
        });
    }

    public async Task LoadTrialBalanceAsync(CancellationToken cancellationToken = default)
    {
        if (!TryParseDateRange(out var fromDate, out var toDate))
        {
            return;
        }

        await ExecuteAsync(async () =>
        {
            var report = await _client.GetTrialBalanceAsync(fromDate, toDate, cancellationToken);
            ApplyTrialBalance(report);
            RebuildCashBankSummary(report);

            SetStatus("LedgerRepTrialBalanceLoaded", report.Rows.Count, report.Difference);
        });
    }

    public async Task PrintTrialBalanceAsync(CancellationToken cancellationToken = default)
    {
        if (!TryParseDateRange(out var fromDate, out var toDate))
        {
            return;
        }

        await ExecuteAsync(async () =>
        {
            var printModel = await _client.GetTrialBalancePrintModelAsync(
                fromDate,
                toDate,
                purpose: "Print",
                cancellationToken: cancellationToken);

            ApplyTrialBalance(printModel.Report);
            RebuildCashBankSummary(printModel.Report);

            var layout = ReportPrintTemplates.TrialBalance(
                printModel,
                ApplicationVersion(),
                Localization.CurrentCultureName);
            LastTrialBalancePrintDocument = layout;

            if (_outputDeliveryWorkflow is null)
            {
                SetStatus(
                    "LedgerRepPrintReady",
                    fromDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    toDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                return;
            }

            var rendered = await StaThreadRunner.RunAsync(
                () => FixedDocumentRenderer.Render(layout),
                cancellationToken);

            var result = await _outputDeliveryWorkflow.PrintAsync(
                rendered,
                layout,
                cancellationToken);

            SetStatus(
                result.Printer.Status == PrinterSubmissionStatus.Submitted
                    ? "LedgerRepPrintSubmitted"
                    : "LedgerRepPrintCancelled",
                fromDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                toDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        });
    }

    public async Task ExportTrialBalancePdfAsync(CancellationToken cancellationToken = default)
    {
        if (!TryParseDateRange(out var fromDate, out var toDate))
        {
            return;
        }

        await ExecuteAsync(async () =>
        {
            var printModel = await _client.GetTrialBalancePrintModelAsync(
                fromDate,
                toDate,
                purpose: "Export",
                cancellationToken: cancellationToken);

            ApplyTrialBalance(printModel.Report);
            RebuildCashBankSummary(printModel.Report);

            var layout = ReportPrintTemplates.TrialBalance(
                printModel,
                ApplicationVersion(),
                Localization.CurrentCultureName);
            LastTrialBalancePrintDocument = layout;

            if (_outputDeliveryWorkflow is null)
            {
                SetStatus(
                    "LedgerRepPrintReady",
                    fromDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    toDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                return;
            }

            var outputPath = string.IsNullOrWhiteSpace(TrialBalancePdfExportPath)
                ? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    $"Trial-Balance-{fromDate:yyyyMMdd}-{toDate:yyyyMMdd}.pdf")
                : TrialBalancePdfExportPath.Trim();

            var rendered = await StaThreadRunner.RunAsync(
                () => FixedDocumentRenderer.Render(layout),
                cancellationToken);

            var result = await _outputDeliveryWorkflow.ExportPdfAsync(
                rendered,
                layout,
                outputPath,
                cancellationToken);

            SetStatus("LedgerRepPdfExported", result.Pdf.FullPath);
        });
    }

    public async Task LoadGeneralLedgerAsync(CancellationToken cancellationToken = default)
    {
        if (!TryParseDateRange(out var fromDate, out var toDate))
        {
            return;
        }

        if (SelectedAccount is null)
        {
            SetStatus("LedgerRepSelectAccountRequired");
            return;
        }

        var accountId = SelectedAccount.Id;
        await ExecuteAsync(async () =>
        {
            var report = await _client.GetGeneralLedgerAsync(accountId, fromDate, toDate, cancellationToken);
            ApplyGeneralLedger(report);

            SetStatus("LedgerRepGeneralLedgerLoaded", report.AccountCode, report.Lines.Count);
        });
    }

    public async Task LoadAccountStatementAsync(CancellationToken cancellationToken = default)
    {
        if (!TryParseDateRange(out var fromDate, out var toDate))
        {
            return;
        }

        if (SelectedAccount is null)
        {
            SetStatus("LedgerRepSelectAccountRequired");
            return;
        }

        var accountId = SelectedAccount.Id;
        await ExecuteAsync(async () =>
        {
            var report = await _client.GetAccountStatementAsync(accountId, fromDate, toDate, cancellationToken);
            ApplyAccountStatement(report);

            SetStatus("LedgerRepAccountStatementLoaded", report.AccountCode, report.Lines.Count);
        });
    }

    public async Task LoadPartyStatementAsync(CancellationToken cancellationToken = default)
    {
        if (!TryParseDateRange(out var fromDate, out var toDate))
        {
            return;
        }

        if (SelectedParty is null)
        {
            SetStatus("LedgerRepSelectPartyRequired");
            return;
        }

        var partyId = SelectedParty.Id;
        var isSupplier = string.Equals(SelectedPartyStatementType, "Supplier", StringComparison.OrdinalIgnoreCase);

        await ExecuteAsync(async () =>
        {
            var report = isSupplier
                ? await _client.GetSupplierStatementAsync(partyId, fromDate, toDate, cancellationToken)
                : await _client.GetCustomerStatementAsync(partyId, fromDate, toDate, cancellationToken);
            ApplyPartyStatement(report);

            SetStatus("LedgerRepPartyStatementLoaded", report.PartyCode, report.Lines.Count);
        });
    }

    public async Task LoadJournalRegisterAsync(CancellationToken cancellationToken = default)
    {
        if (!TryParseDateRange(out var fromDate, out var toDate))
        {
            return;
        }

        await ExecuteAsync(async () =>
        {
            var report = await _client.GetGeneralJournalAsync(fromDate, toDate, cancellationToken);
            ApplyJournalRegister(report);

            SetStatus("LedgerRepJournalRegisterLoaded", report.Lines.Count);
        });
    }

    public async Task LoadCashBankSummaryAsync(CancellationToken cancellationToken = default)
    {
        if (!TryParseDateRange(out var fromDate, out var toDate))
        {
            return;
        }

        await ExecuteAsync(async () =>
        {
            if (Accounts.Count == 0)
            {
                var accounts = await _client.ListPostingAccountsAsync(cancellationToken);
                ReplaceCollection(Accounts, accounts);
                if (SelectedAccount is null)
                {
                    SelectedAccount = Accounts.FirstOrDefault();
                }
            }

            var report = await _client.GetTrialBalanceAsync(fromDate, toDate, cancellationToken);
            ApplyTrialBalance(report);
            RebuildCashBankSummary(report);

            SetStatus("LedgerRepCashBankLoaded", CashBankSummaryRows.Count, CashBankGrandTotal);
        });
    }

    private void ApplyTrialBalance(TrialBalanceReportResponse report)
    {
        TrialBalanceReport = report;
        ReplaceCollection(TrialBalanceRows, report.Rows);
        TrialBalanceTotalOpeningDebit = report.TotalOpeningDebit;
        TrialBalanceTotalOpeningCredit = report.TotalOpeningCredit;
        TrialBalanceTotalPeriodDebit = report.TotalPeriodDebit;
        TrialBalanceTotalPeriodCredit = report.TotalPeriodCredit;
        TrialBalanceTotalClosingDebit = report.TotalClosingDebit;
        TrialBalanceTotalClosingCredit = report.TotalClosingCredit;
        TrialBalanceDifference = report.Difference;
        IsTrialBalanceBalanced = report.Difference == 0m;
    }

    private void ApplyGeneralLedger(GeneralLedgerReportResponse report)
    {
        GeneralLedgerReport = report;
        ReplaceCollection(GeneralLedgerLines, report.Lines);
        GeneralLedgerAccountDisplay = $"{report.AccountCode} - {report.AccountNameEn}";
        GeneralLedgerOpeningBalanceDisplay = FormatBalance(report.OpeningBalance);
        GeneralLedgerPeriodDebit = report.PeriodDebit;
        GeneralLedgerPeriodCredit = report.PeriodCredit;
        GeneralLedgerClosingBalanceDisplay = FormatBalance(report.ClosingBalance);
    }

    private void ApplyAccountStatement(AccountStatementReportResponse report)
    {
        AccountStatementReport = report;
        ReplaceCollection(AccountStatementLines, report.Lines);
        AccountStatementAccountDisplay = $"{report.AccountCode} - {report.AccountNameEn}";
        AccountStatementOpeningBalanceDisplay = FormatBalance(report.OpeningBalance);
        AccountStatementPeriodDebit = report.PeriodDebit;
        AccountStatementPeriodCredit = report.PeriodCredit;
        AccountStatementClosingBalanceDisplay = FormatBalance(report.ClosingBalance);
    }

    private void ApplyPartyStatement(PartyStatementReportResponse report)
    {
        PartyStatementReport = report;
        ReplaceCollection(PartyStatementLines, report.Lines);
        PartyStatementPartyDisplay = $"{report.PartyCode} - {report.PartyNameEn}";
        PartyStatementOpeningBalanceDisplay = FormatBalance(report.OpeningBalance);
        PartyStatementPeriodDebit = report.PeriodDebit;
        PartyStatementPeriodCredit = report.PeriodCredit;
        PartyStatementClosingBalanceDisplay = FormatBalance(report.ClosingBalance);
    }

    private void ApplyJournalRegister(GeneralJournalReportResponse report)
    {
        JournalRegisterReport = report;
        ReplaceCollection(JournalRegisterLines, report.Lines);
        JournalRegisterTotalDebit = report.TotalDebit;
        JournalRegisterTotalCredit = report.TotalCredit;
        JournalRegisterDifference = report.TotalDebit - report.TotalCredit;
        IsJournalRegisterBalanced = JournalRegisterDifference == 0m;
    }

    private void RebuildCashBankSummary(TrialBalanceReportResponse trialBalance)
    {
        var accountsById = Accounts.ToDictionary(account => account.Id);
        var rows = new List<CashBankSummaryRow>();
        decimal totalCash = 0m;
        decimal totalBank = 0m;

        foreach (var row in trialBalance.Rows)
        {
            if (!accountsById.TryGetValue(row.AccountId, out var account) ||
                (!account.IsCashAccount && !account.IsBankAccount))
            {
                continue;
            }

            var openingNet = row.OpeningDebit - row.OpeningCredit;
            var closingNet = row.ClosingDebit - row.ClosingCredit;
            var category = account.IsCashAccount && account.IsBankAccount
                ? "Cash/Bank"
                : account.IsCashAccount
                    ? "Cash"
                    : "Bank";

            if (account.IsCashAccount)
            {
                totalCash += closingNet;
            }
            else if (account.IsBankAccount)
            {
                totalBank += closingNet;
            }

            rows.Add(new CashBankSummaryRow(
                row.AccountId,
                row.AccountCode,
                row.AccountNameEn,
                row.AccountNameAr,
                category,
                openingNet,
                row.PeriodDebit,
                row.PeriodCredit,
                closingNet));
        }

        ReplaceCollection(CashBankSummaryRows, rows);
        CashBankTotalCash = totalCash;
        CashBankTotalBank = totalBank;
        CashBankGrandTotal = totalCash + totalBank;
    }

    private bool TryParseDateRange(out DateOnly fromDate, out DateOnly toDate)
    {
        if (!TryParseDate(FromDate, out fromDate) || !TryParseDate(ToDate, out toDate))
        {
            toDate = default;
            SetStatus("LedgerRepInvalidDateRange");
            return false;
        }

        if (fromDate > toDate)
        {
            SetStatus("LedgerRepFromDateAfterToDate");
            return false;
        }

        return true;
    }

    private static bool TryParseDate(string? text, out DateOnly value)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            value = default;
            return false;
        }

        var trimmed = text.Trim();
        return DateOnly.TryParseExact(trimmed, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out value) ||
               DateOnly.TryParse(trimmed, CultureInfo.CurrentCulture, DateTimeStyles.None, out value);
    }

    private static string FormatBalance(ReportBalanceResponse balance) =>
        $"{balance.Amount.ToString("N3", CultureInfo.CurrentCulture)} {balance.Side}";

    private async Task ExecuteAsync(Func<Task> action)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            await action();
        }
        catch (LedgerReportsApiException ex)
        {
            SetStatus("LedgerRepApiError", (int)ex.StatusCode, ex.ProblemCode ?? ex.Message);
        }
        catch (HttpRequestException ex)
        {
            SetStatus("LedgerRepNetworkError", ex.Message);
        }
        catch (Exception ex)
        {
            SetStatus("LedgerRepUnexpectedError", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static string ApplicationVersion() =>
        Assembly.GetEntryAssembly()?.GetName().Version?.ToString() ??
        Assembly.GetExecutingAssembly().GetName().Version?.ToString() ??
        "0.0.0";

    private static void ReplaceCollection<T>(ObservableCollection<T> target, IEnumerable<T> items)
    {
        target.Clear();
        foreach (var item in items)
        {
            target.Add(item);
        }
    }
}
