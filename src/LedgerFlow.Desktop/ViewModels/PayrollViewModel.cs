using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Reflection;
using CommunityToolkit.Mvvm.Input;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Printing;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Desktop.ViewModels;

public sealed class PayrollViewModel : LocalizedViewModelBase
{
    private readonly IPayrollApiClient _client;
    private readonly OutputDeliveryWorkflow? _outputDeliveryWorkflow;

    private string _filterEmployeeStatusInput = "All";
    private string _employeeCodeInput = string.Empty;
    private string _employeeNameEnInput = string.Empty;
    private string _employeeNameArInput = string.Empty;
    private string _employeeNationalIdInput = string.Empty;
    private string _employeeIbanInput = string.Empty;
    private string _employeeBankNameInput = string.Empty;
    private string _employeeHireDateInput = DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private string _employeeBaseSalaryInput = "0.000";
    private string _employeeHousingAllowanceInput = "0.000";
    private string _employeeTransportAllowanceInput = "0.000";
    private string _employeeOtherAllowanceInput = "0.000";
    private string _employeeAnnualExemptionInput = "9000.000";
    private string _employeeExpenseAccountIdInput = string.Empty;
    private bool _employeeIsSscEligible = true;
    private bool _employeeIsTaxExempt;

    private string _filterRuleCodeInput = string.Empty;
    private string _filterRuleStatusInput = "All";

    private string _filterRunFiscalYearIdInput = string.Empty;
    private string _filterRunStatusInput = "All";

    private string _newRunFiscalYearIdInput = "1";
    private string _newRunPeriodIdInput = "1";
    private string _newRunKindInput = "Regular";
    private string _newRunPayDateInput = DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private string _newRunRuleVersionIdInput = string.Empty;
    private string _employerSscExpenseAccountIdInput = string.Empty;
    private string _netPayrollPayableAccountIdInput = string.Empty;
    private string _sscPayableAccountIdInput = string.Empty;
    private string _incomeTaxPayableAccountIdInput = string.Empty;
    private string _otherDeductionsPayableAccountIdInput = string.Empty;
    private string _newRunNotesInput = string.Empty;

    private string _workflowApprovalRequestIdInput = string.Empty;
    private string _reversalPostingDateInput = DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private string _reversalReasonInput = string.Empty;
    private string _payslipExportPathInput = string.Empty;

    private PayrollEmployeeResponse? _selectedEmployee;
    private PayrollStatutoryRuleVersionResponse? _selectedStatutoryRule;
    private PayrollRegimeActivationResponse? _latestActivation;
    private PayrollRunSummaryResponse? _selectedRun;
    private PayrollRunDetailResponse? _selectedRunDetail;
    private PayrollRunLineResponse? _selectedRunLine;
    private PayrollLiabilityReconciliationResponse? _reconciliation;
    private PayrollPayslipResponse? _currentPayslip;
    private PrintLayoutDocument? _lastPrintDocument;

    private bool _isPayrollActivationActive;
    private string _activationStateDisplay = string.Empty;
    private string _activationAuthorityDisplay = string.Empty;
    private string _activationReviewValidUntilDisplay = string.Empty;

    private string _selectedRunNo = string.Empty;
    private string _selectedRunStatus = string.Empty;
    private decimal _selectedRunTotalGross;
    private decimal _selectedRunTotalEmployeeSsc;
    private decimal _selectedRunTotalEmployerSsc;
    private decimal _selectedRunTotalIncomeTax;
    private decimal _selectedRunTotalNetPay;

    private bool _reconciliationIsReconciled;
    private decimal _reconciliationTotalSubledger;
    private decimal _reconciliationTotalGlCredit;
    private decimal _reconciliationTotalDifference;

    private bool _isBusy;

    public PayrollViewModel(
        IPayrollApiClient client,
        OutputDeliveryWorkflow? outputDeliveryWorkflow = null,
        LocalizationService? localizationService = null)
        : base(localizationService)
    {
        _client = client;
        _outputDeliveryWorkflow = outputDeliveryWorkflow;

        LoadWorkspaceCommand = new AsyncRelayCommand(LoadWorkspaceAsync, () => !IsBusy);
        LoadEmployeesCommand = new AsyncRelayCommand(LoadEmployeesAsync, () => !IsBusy);
        CreateEmployeeCommand = new AsyncRelayCommand(CreateEmployeeAsync, () => !IsBusy);
        LoadStatutoryRulesCommand = new AsyncRelayCommand(LoadStatutoryRulesAsync, () => !IsBusy);
        ActivateStatutoryRuleCommand = new AsyncRelayCommand(ActivateStatutoryRuleAsync, () => !IsBusy);
        LoadActivationsCommand = new AsyncRelayCommand(LoadActivationsAsync, () => !IsBusy);
        LoadRunsCommand = new AsyncRelayCommand(LoadRunsAsync, () => !IsBusy);
        LoadRunDetailCommand = new AsyncRelayCommand(LoadRunDetailAsync, () => !IsBusy);
        CalculateRunCommand = new AsyncRelayCommand(CalculateRunAsync, () => !IsBusy);
        PostRunCommand = new AsyncRelayCommand(PostRunAsync, () => !IsBusy);
        ReverseRunCommand = new AsyncRelayCommand(ReverseRunAsync, () => !IsBusy);
        LoadReconciliationCommand = new AsyncRelayCommand(LoadReconciliationAsync, () => !IsBusy);
        LoadPayslipCommand = new AsyncRelayCommand(LoadPayslipAsync, () => !IsBusy);
        PrintPayslipCommand = new AsyncRelayCommand(PrintPayslipAsync, () => !IsBusy);
        ExportPayslipPdfCommand = new AsyncRelayCommand(ExportPayslipPdfAsync, () => !IsBusy);
    }

    public IReadOnlyList<string> EmployeeStatusFilterOptions { get; } =
    [
        "All",
        "Active",
        "Suspended",
        "Terminated"
    ];

    public IReadOnlyList<string> RuleStatusFilterOptions { get; } =
    [
        "All",
        "Draft",
        "Active",
        "Superseded"
    ];

    public IReadOnlyList<string> RunStatusFilterOptions { get; } =
    [
        "All",
        "Calculated",
        "Posted",
        "Reversed"
    ];

    public IReadOnlyList<string> RunKindOptions { get; } =
    [
        "Regular",
        "OffCycle",
        "Bonus",
        "FinalSettlement"
    ];

    public ObservableCollection<PayrollEmployeeResponse> Employees { get; } = [];

    public ObservableCollection<PayrollStatutoryRuleVersionResponse> StatutoryRules { get; } = [];

    public ObservableCollection<PayrollRegimeActivationResponse> RegimeActivations { get; } = [];

    public ObservableCollection<PayrollRunSummaryResponse> Runs { get; } = [];

    public ObservableCollection<PayrollRunLineResponse> RunLines { get; } = [];

    public ObservableCollection<PayrollLiabilityBucketResponse> ReconciliationBuckets { get; } = [];

    public string FilterEmployeeStatusInput
    {
        get => _filterEmployeeStatusInput;
        set => SetProperty(ref _filterEmployeeStatusInput, value);
    }

    public string EmployeeCodeInput
    {
        get => _employeeCodeInput;
        set => SetProperty(ref _employeeCodeInput, value);
    }

    public string EmployeeNameEnInput
    {
        get => _employeeNameEnInput;
        set => SetProperty(ref _employeeNameEnInput, value);
    }

    public string EmployeeNameArInput
    {
        get => _employeeNameArInput;
        set => SetProperty(ref _employeeNameArInput, value);
    }

    public string EmployeeNationalIdInput
    {
        get => _employeeNationalIdInput;
        set => SetProperty(ref _employeeNationalIdInput, value);
    }

    public string EmployeeIbanInput
    {
        get => _employeeIbanInput;
        set => SetProperty(ref _employeeIbanInput, value);
    }

    public string EmployeeBankNameInput
    {
        get => _employeeBankNameInput;
        set => SetProperty(ref _employeeBankNameInput, value);
    }

    public string EmployeeHireDateInput
    {
        get => _employeeHireDateInput;
        set => SetProperty(ref _employeeHireDateInput, value);
    }

    public string EmployeeBaseSalaryInput
    {
        get => _employeeBaseSalaryInput;
        set => SetProperty(ref _employeeBaseSalaryInput, value);
    }

    public string EmployeeHousingAllowanceInput
    {
        get => _employeeHousingAllowanceInput;
        set => SetProperty(ref _employeeHousingAllowanceInput, value);
    }

    public string EmployeeTransportAllowanceInput
    {
        get => _employeeTransportAllowanceInput;
        set => SetProperty(ref _employeeTransportAllowanceInput, value);
    }

    public string EmployeeOtherAllowanceInput
    {
        get => _employeeOtherAllowanceInput;
        set => SetProperty(ref _employeeOtherAllowanceInput, value);
    }

    public string EmployeeAnnualExemptionInput
    {
        get => _employeeAnnualExemptionInput;
        set => SetProperty(ref _employeeAnnualExemptionInput, value);
    }

    public string EmployeeExpenseAccountIdInput
    {
        get => _employeeExpenseAccountIdInput;
        set => SetProperty(ref _employeeExpenseAccountIdInput, value);
    }

    public bool EmployeeIsSscEligible
    {
        get => _employeeIsSscEligible;
        set => SetProperty(ref _employeeIsSscEligible, value);
    }

    public bool EmployeeIsTaxExempt
    {
        get => _employeeIsTaxExempt;
        set => SetProperty(ref _employeeIsTaxExempt, value);
    }

    public string FilterRuleCodeInput
    {
        get => _filterRuleCodeInput;
        set => SetProperty(ref _filterRuleCodeInput, value);
    }

    public string FilterRuleStatusInput
    {
        get => _filterRuleStatusInput;
        set => SetProperty(ref _filterRuleStatusInput, value);
    }

    public string FilterRunFiscalYearIdInput
    {
        get => _filterRunFiscalYearIdInput;
        set => SetProperty(ref _filterRunFiscalYearIdInput, value);
    }

    public string FilterRunStatusInput
    {
        get => _filterRunStatusInput;
        set => SetProperty(ref _filterRunStatusInput, value);
    }

    public string NewRunFiscalYearIdInput
    {
        get => _newRunFiscalYearIdInput;
        set => SetProperty(ref _newRunFiscalYearIdInput, value);
    }

    public string NewRunPeriodIdInput
    {
        get => _newRunPeriodIdInput;
        set => SetProperty(ref _newRunPeriodIdInput, value);
    }

    public string NewRunKindInput
    {
        get => _newRunKindInput;
        set => SetProperty(ref _newRunKindInput, value);
    }

    public string NewRunPayDateInput
    {
        get => _newRunPayDateInput;
        set => SetProperty(ref _newRunPayDateInput, value);
    }

    public string NewRunRuleVersionIdInput
    {
        get => _newRunRuleVersionIdInput;
        set => SetProperty(ref _newRunRuleVersionIdInput, value);
    }

    public string EmployerSscExpenseAccountIdInput
    {
        get => _employerSscExpenseAccountIdInput;
        set => SetProperty(ref _employerSscExpenseAccountIdInput, value);
    }

    public string NetPayrollPayableAccountIdInput
    {
        get => _netPayrollPayableAccountIdInput;
        set => SetProperty(ref _netPayrollPayableAccountIdInput, value);
    }

    public string SscPayableAccountIdInput
    {
        get => _sscPayableAccountIdInput;
        set => SetProperty(ref _sscPayableAccountIdInput, value);
    }

    public string IncomeTaxPayableAccountIdInput
    {
        get => _incomeTaxPayableAccountIdInput;
        set => SetProperty(ref _incomeTaxPayableAccountIdInput, value);
    }

    public string OtherDeductionsPayableAccountIdInput
    {
        get => _otherDeductionsPayableAccountIdInput;
        set => SetProperty(ref _otherDeductionsPayableAccountIdInput, value);
    }

    public string NewRunNotesInput
    {
        get => _newRunNotesInput;
        set => SetProperty(ref _newRunNotesInput, value);
    }

    public string WorkflowApprovalRequestIdInput
    {
        get => _workflowApprovalRequestIdInput;
        set => SetProperty(ref _workflowApprovalRequestIdInput, value);
    }

    public string ReversalPostingDateInput
    {
        get => _reversalPostingDateInput;
        set => SetProperty(ref _reversalPostingDateInput, value);
    }

    public string ReversalReasonInput
    {
        get => _reversalReasonInput;
        set => SetProperty(ref _reversalReasonInput, value);
    }

    public string PayslipExportPathInput
    {
        get => _payslipExportPathInput;
        set => SetProperty(ref _payslipExportPathInput, value);
    }

    public PayrollEmployeeResponse? SelectedEmployee
    {
        get => _selectedEmployee;
        set => SetProperty(ref _selectedEmployee, value);
    }

    public PayrollStatutoryRuleVersionResponse? SelectedStatutoryRule
    {
        get => _selectedStatutoryRule;
        set => SetProperty(ref _selectedStatutoryRule, value);
    }

    public PayrollRegimeActivationResponse? LatestActivation
    {
        get => _latestActivation;
        private set => SetProperty(ref _latestActivation, value);
    }

    public PayrollRunSummaryResponse? SelectedRun
    {
        get => _selectedRun;
        set => SetProperty(ref _selectedRun, value);
    }

    public PayrollRunDetailResponse? SelectedRunDetail
    {
        get => _selectedRunDetail;
        private set => SetProperty(ref _selectedRunDetail, value);
    }

    public PayrollRunLineResponse? SelectedRunLine
    {
        get => _selectedRunLine;
        set => SetProperty(ref _selectedRunLine, value);
    }

    public PayrollLiabilityReconciliationResponse? Reconciliation
    {
        get => _reconciliation;
        private set => SetProperty(ref _reconciliation, value);
    }

    public PayrollPayslipResponse? CurrentPayslip
    {
        get => _currentPayslip;
        private set => SetProperty(ref _currentPayslip, value);
    }

    public PrintLayoutDocument? LastPrintDocument
    {
        get => _lastPrintDocument;
        private set => SetProperty(ref _lastPrintDocument, value);
    }

    public bool IsPayrollActivationActive
    {
        get => _isPayrollActivationActive;
        private set => SetProperty(ref _isPayrollActivationActive, value);
    }

    public string ActivationStateDisplay
    {
        get => _activationStateDisplay;
        private set => SetProperty(ref _activationStateDisplay, value);
    }

    public string ActivationAuthorityDisplay
    {
        get => _activationAuthorityDisplay;
        private set => SetProperty(ref _activationAuthorityDisplay, value);
    }

    public string ActivationReviewValidUntilDisplay
    {
        get => _activationReviewValidUntilDisplay;
        private set => SetProperty(ref _activationReviewValidUntilDisplay, value);
    }

    public string SelectedRunNo
    {
        get => _selectedRunNo;
        private set => SetProperty(ref _selectedRunNo, value);
    }

    public string SelectedRunStatus
    {
        get => _selectedRunStatus;
        private set => SetProperty(ref _selectedRunStatus, value);
    }

    public decimal SelectedRunTotalGross
    {
        get => _selectedRunTotalGross;
        private set => SetProperty(ref _selectedRunTotalGross, value);
    }

    public decimal SelectedRunTotalEmployeeSsc
    {
        get => _selectedRunTotalEmployeeSsc;
        private set => SetProperty(ref _selectedRunTotalEmployeeSsc, value);
    }

    public decimal SelectedRunTotalEmployerSsc
    {
        get => _selectedRunTotalEmployerSsc;
        private set => SetProperty(ref _selectedRunTotalEmployerSsc, value);
    }

    public decimal SelectedRunTotalIncomeTax
    {
        get => _selectedRunTotalIncomeTax;
        private set => SetProperty(ref _selectedRunTotalIncomeTax, value);
    }

    public decimal SelectedRunTotalNetPay
    {
        get => _selectedRunTotalNetPay;
        private set => SetProperty(ref _selectedRunTotalNetPay, value);
    }

    public bool ReconciliationIsReconciled
    {
        get => _reconciliationIsReconciled;
        private set => SetProperty(ref _reconciliationIsReconciled, value);
    }

    public decimal ReconciliationTotalSubledger
    {
        get => _reconciliationTotalSubledger;
        private set => SetProperty(ref _reconciliationTotalSubledger, value);
    }

    public decimal ReconciliationTotalGlCredit
    {
        get => _reconciliationTotalGlCredit;
        private set => SetProperty(ref _reconciliationTotalGlCredit, value);
    }

    public decimal ReconciliationTotalDifference
    {
        get => _reconciliationTotalDifference;
        private set => SetProperty(ref _reconciliationTotalDifference, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                LoadWorkspaceCommand.NotifyCanExecuteChanged();
                LoadEmployeesCommand.NotifyCanExecuteChanged();
                CreateEmployeeCommand.NotifyCanExecuteChanged();
                LoadStatutoryRulesCommand.NotifyCanExecuteChanged();
                ActivateStatutoryRuleCommand.NotifyCanExecuteChanged();
                LoadActivationsCommand.NotifyCanExecuteChanged();
                LoadRunsCommand.NotifyCanExecuteChanged();
                LoadRunDetailCommand.NotifyCanExecuteChanged();
                CalculateRunCommand.NotifyCanExecuteChanged();
                PostRunCommand.NotifyCanExecuteChanged();
                ReverseRunCommand.NotifyCanExecuteChanged();
                LoadReconciliationCommand.NotifyCanExecuteChanged();
                LoadPayslipCommand.NotifyCanExecuteChanged();
                PrintPayslipCommand.NotifyCanExecuteChanged();
                ExportPayslipPdfCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public IAsyncRelayCommand LoadWorkspaceCommand { get; }

    public IAsyncRelayCommand LoadEmployeesCommand { get; }

    public IAsyncRelayCommand CreateEmployeeCommand { get; }

    public IAsyncRelayCommand LoadStatutoryRulesCommand { get; }

    public IAsyncRelayCommand ActivateStatutoryRuleCommand { get; }

    public IAsyncRelayCommand LoadActivationsCommand { get; }

    public IAsyncRelayCommand LoadRunsCommand { get; }

    public IAsyncRelayCommand LoadRunDetailCommand { get; }

    public IAsyncRelayCommand CalculateRunCommand { get; }

    public IAsyncRelayCommand PostRunCommand { get; }

    public IAsyncRelayCommand ReverseRunCommand { get; }

    public IAsyncRelayCommand LoadReconciliationCommand { get; }

    public IAsyncRelayCommand LoadPayslipCommand { get; }

    public IAsyncRelayCommand PrintPayslipCommand { get; }

    public IAsyncRelayCommand ExportPayslipPdfCommand { get; }

    public PrintLayoutDocument BuildPayslipPrintDocument(
        PayrollPayslipPrintModelResponse model,
        string? applicationVersion = null) =>
        PayrollPrintTemplates.Payslip(
            model,
            applicationVersion ?? ResolveApplicationVersion(),
            Localization.CurrentCultureName);

    public PrintLayoutDocument BuildRegisterPrintDocument(
        PayrollRegisterPrintModelResponse model,
        string? applicationVersion = null) =>
        PayrollPrintTemplates.Register(
            model,
            applicationVersion ?? ResolveApplicationVersion(),
            Localization.CurrentCultureName);

    public async Task LoadWorkspaceAsync(CancellationToken cancellationToken = default)
    {
        await ExecuteAsync(async () =>
        {
            var activations = await _client.ListRegimeActivationsAsync(cancellationToken);
            ApplyActivations(activations);

            var employees = await _client.ListEmployeesAsync(
                NormalizeStatusFilter(FilterEmployeeStatusInput),
                cancellationToken);
            ReplaceCollection(Employees, employees);
            SelectedEmployee = Employees.FirstOrDefault();

            var rules = await _client.ListStatutoryRulesAsync(
                string.IsNullOrWhiteSpace(FilterRuleCodeInput) ? null : FilterRuleCodeInput.Trim(),
                NormalizeStatusFilter(FilterRuleStatusInput),
                cancellationToken);
            ReplaceCollection(StatutoryRules, rules);
            SelectedStatutoryRule = StatutoryRules.FirstOrDefault();

            var runs = await _client.ListRunsAsync(
                null,
                NormalizeStatusFilter(FilterRunStatusInput),
                cancellationToken);
            ReplaceCollection(Runs, runs);
            SelectedRun = Runs.FirstOrDefault();

            SetStatus(
                "PayrollWorkspaceLoaded",
                Employees.Count,
                StatutoryRules.Count,
                Runs.Count);
        });
    }

    public async Task LoadActivationsAsync(CancellationToken cancellationToken = default)
    {
        await ExecuteAsync(async () =>
        {
            var activations = await _client.ListRegimeActivationsAsync(cancellationToken);
            ApplyActivations(activations);
            SetStatus("PayrollActivationsLoaded", activations.Count);
        });
    }

    public async Task LoadEmployeesAsync(CancellationToken cancellationToken = default)
    {
        await ExecuteAsync(async () =>
        {
            var employees = await _client.ListEmployeesAsync(
                NormalizeStatusFilter(FilterEmployeeStatusInput),
                cancellationToken);
            ReplaceCollection(Employees, employees);
            SelectedEmployee = Employees.FirstOrDefault();
            SetStatus("PayrollEmployeesLoaded", employees.Count);
        });
    }

    public async Task CreateEmployeeAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(EmployeeCodeInput) ||
            string.IsNullOrWhiteSpace(EmployeeNameEnInput) ||
            string.IsNullOrWhiteSpace(EmployeeNameArInput) ||
            string.IsNullOrWhiteSpace(EmployeeNationalIdInput))
        {
            SetStatus("PayrollEmployeeRequiredFieldsMissing");
            return;
        }

        if (!TryParseDate(EmployeeHireDateInput, out var hireDate))
        {
            SetStatus("PayrollDateInvalid");
            return;
        }

        if (!TryParseNonNegativeDecimal(EmployeeBaseSalaryInput, out var baseSalary) ||
            !TryParseNonNegativeDecimal(EmployeeHousingAllowanceInput, out var housingAllowance) ||
            !TryParseNonNegativeDecimal(EmployeeTransportAllowanceInput, out var transportAllowance) ||
            !TryParseNonNegativeDecimal(EmployeeOtherAllowanceInput, out var otherAllowance) ||
            !TryParseNonNegativeDecimal(EmployeeAnnualExemptionInput, out var annualExemption))
        {
            SetStatus("PayrollAmountInvalid");
            return;
        }

        if (!TryParseRequiredPositiveLong(EmployeeExpenseAccountIdInput, out var expenseAccountId))
        {
            SetStatus("PayrollAccountIdInvalid");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var created = await _client.CreateEmployeeAsync(
                new CreatePayrollEmployeeRequest(
                    EmployeeCode: EmployeeCodeInput.Trim(),
                    FullNameEn: EmployeeNameEnInput.Trim(),
                    FullNameAr: EmployeeNameArInput.Trim(),
                    NationalId: EmployeeNationalIdInput.Trim(),
                    Iban: string.IsNullOrWhiteSpace(EmployeeIbanInput) ? null : EmployeeIbanInput.Trim(),
                    BankName: string.IsNullOrWhiteSpace(EmployeeBankNameInput) ? null : EmployeeBankNameInput.Trim(),
                    HireDate: hireDate,
                    BaseSalary: baseSalary,
                    HousingAllowance: housingAllowance,
                    TransportAllowance: transportAllowance,
                    OtherFixedAllowance: otherAllowance,
                    IsSocialSecurityEligible: EmployeeIsSscEligible,
                    IsIncomeTaxExempt: EmployeeIsTaxExempt,
                    AnnualPersonalExemption: annualExemption,
                    ExpenseAccountId: expenseAccountId),
                cancellationToken);

            Employees.Insert(0, created);
            SelectedEmployee = created;
            EmployeeCodeInput = string.Empty;
            EmployeeNameEnInput = string.Empty;
            EmployeeNameArInput = string.Empty;
            EmployeeNationalIdInput = string.Empty;
            EmployeeIbanInput = string.Empty;
            SetStatus("PayrollEmployeeCreated", created.EmployeeCode);
        });
    }

    public async Task LoadStatutoryRulesAsync(CancellationToken cancellationToken = default)
    {
        await ExecuteAsync(async () =>
        {
            var rules = await _client.ListStatutoryRulesAsync(
                string.IsNullOrWhiteSpace(FilterRuleCodeInput) ? null : FilterRuleCodeInput.Trim(),
                NormalizeStatusFilter(FilterRuleStatusInput),
                cancellationToken);
            ReplaceCollection(StatutoryRules, rules);
            SelectedStatutoryRule = StatutoryRules.FirstOrDefault();
            SetStatus("PayrollStatutoryRulesLoaded", rules.Count);
        });
    }

    public async Task ActivateStatutoryRuleAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedStatutoryRule;
        if (selected is null)
        {
            SetStatus("PayrollSelectRuleFirst");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var activated = await _client.ActivateStatutoryRuleAsync(
                selected.Id,
                new ActivatePayrollStatutoryRuleVersionRequest(selected.RowVersionBase64),
                cancellationToken);
            UpsertStatutoryRule(activated);
            SetStatus("PayrollStatutoryRuleActivated", activated.RuleCode, activated.VersionNumber);
        });
    }

    public async Task LoadRunsAsync(CancellationToken cancellationToken = default)
    {
        if (!TryParseOptionalPositiveLong(FilterRunFiscalYearIdInput, out var fiscalYearId))
        {
            SetStatus("PayrollFiscalYearIdInvalid");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var runs = await _client.ListRunsAsync(
                fiscalYearId,
                NormalizeStatusFilter(FilterRunStatusInput),
                cancellationToken);
            ReplaceCollection(Runs, runs);
            SelectedRun = Runs.FirstOrDefault();
            SetStatus("PayrollRunsLoaded", runs.Count);
        });
    }

    public async Task LoadRunDetailAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedRun;
        if (selected is null)
        {
            SetStatus("PayrollSelectRunFirst");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var detail = await _client.GetRunAsync(selected.Id, cancellationToken);
            ApplyRunDetail(detail);
            SetStatus("PayrollRunDetailLoaded", detail.Summary.RunNo, detail.Lines.Count);
        });
    }

    public async Task CalculateRunAsync(CancellationToken cancellationToken = default)
    {
        if (!TryParseRequiredPositiveLong(NewRunFiscalYearIdInput, out var fiscalYearId) ||
            !TryParseRequiredPositiveLong(NewRunPeriodIdInput, out var accountingPeriodId))
        {
            SetStatus("PayrollFiscalYearIdInvalid");
            return;
        }

        if (!TryParseDate(NewRunPayDateInput, out var payDate))
        {
            SetStatus("PayrollDateInvalid");
            return;
        }

        if (!TryParseOptionalPositiveLong(NewRunRuleVersionIdInput, out var ruleVersionId))
        {
            SetStatus("PayrollRuleVersionIdInvalid");
            return;
        }

        if (!TryParseRequiredPositiveLong(EmployerSscExpenseAccountIdInput, out var employerSscAccountId) ||
            !TryParseRequiredPositiveLong(NetPayrollPayableAccountIdInput, out var netPayableAccountId) ||
            !TryParseRequiredPositiveLong(SscPayableAccountIdInput, out var sscPayableAccountId) ||
            !TryParseRequiredPositiveLong(IncomeTaxPayableAccountIdInput, out var incomeTaxPayableAccountId) ||
            !TryParseRequiredPositiveLong(OtherDeductionsPayableAccountIdInput, out var otherDeductionsPayableAccountId))
        {
            SetStatus("PayrollAccountIdInvalid");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var detail = await _client.CreateRunAsync(
                new CreatePayrollRunRequest(
                    CommandId: Guid.NewGuid(),
                    FiscalYearId: fiscalYearId,
                    AccountingPeriodId: accountingPeriodId,
                    RunKind: string.IsNullOrWhiteSpace(NewRunKindInput) ? "Regular" : NewRunKindInput.Trim(),
                    PayDate: payDate,
                    RuleVersionId: ruleVersionId,
                    Accounts: new PayrollJournalAccountMapContract(
                        EmployerSscExpenseAccountId: employerSscAccountId,
                        NetPayrollPayableAccountId: netPayableAccountId,
                        SscPayableAccountId: sscPayableAccountId,
                        IncomeTaxPayableAccountId: incomeTaxPayableAccountId,
                        OtherDeductionsPayableAccountId: otherDeductionsPayableAccountId),
                    Notes: string.IsNullOrWhiteSpace(NewRunNotesInput) ? null : NewRunNotesInput.Trim()),
                cancellationToken);

            UpsertRunSummary(detail.Summary);
            ApplyRunDetail(detail);
            SetStatus("PayrollRunCalculated", detail.Summary.RunNo, detail.Summary.EmployeeCount);
        });
    }

    public async Task PostRunAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedRun;
        if (selected is null)
        {
            SetStatus("PayrollSelectRunFirst");
            return;
        }

        if (!TryParseOptionalPositiveLong(WorkflowApprovalRequestIdInput, out var workflowApprovalId))
        {
            SetStatus("PayrollWorkflowRequestIdInvalid");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var detail = await _client.PostRunAsync(
                selected.Id,
                new PostPayrollRunRequest(
                    CommandId: Guid.NewGuid(),
                    RowVersionBase64: selected.RowVersionBase64,
                    WorkflowApprovalRequestId: workflowApprovalId),
                cancellationToken);

            UpsertRunSummary(detail.Summary);
            ApplyRunDetail(detail);
            SetStatus("PayrollRunPosted", detail.Summary.RunNo);
        });
    }

    public async Task ReverseRunAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedRun;
        if (selected is null)
        {
            SetStatus("PayrollSelectRunFirst");
            return;
        }

        if (!TryParseDate(ReversalPostingDateInput, out var reversalDate))
        {
            SetStatus("PayrollDateInvalid");
            return;
        }

        if (string.IsNullOrWhiteSpace(ReversalReasonInput))
        {
            SetStatus("PayrollReversalReasonRequired");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var detail = await _client.ReverseRunAsync(
                selected.Id,
                new ReversePayrollRunRequest(
                    CommandId: Guid.NewGuid(),
                    ReversalPostingDate: reversalDate,
                    Reason: ReversalReasonInput.Trim(),
                    RowVersionBase64: selected.RowVersionBase64),
                cancellationToken);

            UpsertRunSummary(detail.Summary);
            ApplyRunDetail(detail);
            SetStatus("PayrollRunReversed", detail.Summary.RunNo);
        });
    }

    public async Task LoadReconciliationAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedRun;
        if (selected is null)
        {
            SetStatus("PayrollSelectRunFirst");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var reconciliation = await _client.GetRunReconciliationAsync(selected.Id, cancellationToken);
            ApplyReconciliation(reconciliation);
            SetStatus("PayrollReconciliationLoaded", reconciliation.RunNo, reconciliation.TotalDifference);
        });
    }

    public async Task LoadPayslipAsync(CancellationToken cancellationToken = default)
    {
        var selectedRun = SelectedRun;
        if (selectedRun is null)
        {
            SetStatus("PayrollSelectRunFirst");
            return;
        }

        var employeeId = SelectedRunLine?.EmployeeId ?? SelectedEmployee?.Id;
        if (!employeeId.HasValue)
        {
            SetStatus("PayrollSelectEmployeeFirst");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var payslip = await _client.GetPayslipAsync(selectedRun.Id, employeeId.Value, cancellationToken);
            CurrentPayslip = payslip;
            SetStatus("PayrollPayslipLoaded", payslip.EmployeeCode, payslip.RunNo);
        });
    }

    public async Task PrintPayslipAsync(CancellationToken cancellationToken = default)
    {
        var selectedRun = SelectedRun;
        if (selectedRun is null)
        {
            SetStatus("PayrollSelectRunFirst");
            return;
        }

        var employeeId = SelectedRunLine?.EmployeeId ?? SelectedEmployee?.Id;
        if (!employeeId.HasValue)
        {
            SetStatus("PayrollSelectEmployeeFirst");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var printModel = await _client.GetPayslipPrintModelAsync(
                selectedRun.Id,
                employeeId.Value,
                purpose: "Print",
                cancellationToken);

            CurrentPayslip = printModel.Payslip;
            var layout = BuildPayslipPrintDocument(printModel);
            LastPrintDocument = layout;

            if (_outputDeliveryWorkflow is null)
            {
                SetStatus("PayrollPayslipPrintPrepared", printModel.Payslip.EmployeeCode, printModel.Payslip.RunNo);
                return;
            }

            var rendered = await StaThreadRunner.RunAsync(
                () => FixedDocumentRenderer.Render(layout),
                cancellationToken);

            var result = await _outputDeliveryWorkflow.PrintAsync(rendered, layout, cancellationToken);
            SetStatus(
                result.Printer.Status == PrinterSubmissionStatus.Submitted
                    ? "PayrollPayslipPrinted"
                    : "PayrollPayslipPrintCancelled",
                printModel.Payslip.EmployeeCode,
                printModel.Payslip.RunNo);
        });
    }

    public async Task ExportPayslipPdfAsync(CancellationToken cancellationToken = default)
    {
        var selectedRun = SelectedRun;
        if (selectedRun is null)
        {
            SetStatus("PayrollSelectRunFirst");
            return;
        }

        var employeeId = SelectedRunLine?.EmployeeId ?? SelectedEmployee?.Id;
        if (!employeeId.HasValue)
        {
            SetStatus("PayrollSelectEmployeeFirst");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var printModel = await _client.GetPayslipPrintModelAsync(
                selectedRun.Id,
                employeeId.Value,
                purpose: "PdfExport",
                cancellationToken);

            CurrentPayslip = printModel.Payslip;
            var layout = BuildPayslipPrintDocument(printModel);
            LastPrintDocument = layout;

            if (_outputDeliveryWorkflow is null)
            {
                SetStatus("PayrollPayslipPrintPrepared", printModel.Payslip.EmployeeCode, printModel.Payslip.RunNo);
                return;
            }

            var outputPath = string.IsNullOrWhiteSpace(PayslipExportPathInput)
                ? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    $"Payslip-{printModel.Payslip.RunNo}-{printModel.Payslip.EmployeeCode}.pdf")
                : PayslipExportPathInput.Trim();

            var rendered = await StaThreadRunner.RunAsync(
                () => FixedDocumentRenderer.Render(layout),
                cancellationToken);

            var result = await _outputDeliveryWorkflow.ExportPdfAsync(
                rendered,
                layout,
                outputPath,
                cancellationToken);

            SetStatus(
                "PayrollPayslipPdfExported",
                printModel.Payslip.EmployeeCode,
                result.Pdf.FullPath);
        });
    }

    private void ApplyActivations(IReadOnlyList<PayrollRegimeActivationResponse> activations)
    {
        ReplaceCollection(RegimeActivations, activations);

        var active = activations.FirstOrDefault(item =>
            item.RevokedAtUtc is null &&
            string.Equals(item.ActivationState, "Active", StringComparison.OrdinalIgnoreCase));
        var latest = active ?? (activations.Count > 0 ? activations[0] : null);

        LatestActivation = latest;
        IsPayrollActivationActive = active is not null;
        ActivationStateDisplay = latest?.ActivationState ?? "NotActivated";
        ActivationAuthorityDisplay = latest?.AuthorityReference ?? "-";
        ActivationReviewValidUntilDisplay = latest is null
            ? "-"
            : latest.ReviewValidUntil.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    private void ApplyRunDetail(PayrollRunDetailResponse detail)
    {
        SelectedRunDetail = detail;
        SelectedRunNo = detail.Summary.RunNo;
        SelectedRunStatus = detail.Summary.Status;
        SelectedRunTotalGross = detail.Summary.TotalGrossSalary;
        SelectedRunTotalEmployeeSsc = detail.Summary.TotalEmployeeSsc;
        SelectedRunTotalEmployerSsc = detail.Summary.TotalEmployerSsc;
        SelectedRunTotalIncomeTax = detail.Summary.TotalIncomeTax;
        SelectedRunTotalNetPay = detail.Summary.TotalNetPay;

        ReplaceCollection(RunLines, detail.Lines);
        SelectedRunLine = RunLines.FirstOrDefault();
    }

    private void ApplyReconciliation(PayrollLiabilityReconciliationResponse reconciliation)
    {
        Reconciliation = reconciliation;
        ReconciliationIsReconciled = reconciliation.IsReconciled;
        ReconciliationTotalSubledger = reconciliation.TotalSubledgerLiability;
        ReconciliationTotalGlCredit = reconciliation.TotalPostedGlCredit;
        ReconciliationTotalDifference = reconciliation.TotalDifference;

        ReplaceCollection(ReconciliationBuckets, reconciliation.Buckets);
    }

    private void UpsertStatutoryRule(PayrollStatutoryRuleVersionResponse rule)
    {
        for (var i = 0; i < StatutoryRules.Count; i++)
        {
            if (StatutoryRules[i].Id == rule.Id)
            {
                StatutoryRules[i] = rule;
                SelectedStatutoryRule = rule;
                return;
            }
        }

        StatutoryRules.Insert(0, rule);
        SelectedStatutoryRule = rule;
    }

    private void UpsertRunSummary(PayrollRunSummaryResponse summary)
    {
        for (var i = 0; i < Runs.Count; i++)
        {
            if (Runs[i].Id == summary.Id)
            {
                Runs[i] = summary;
                SelectedRun = summary;
                return;
            }
        }

        Runs.Insert(0, summary);
        SelectedRun = summary;
    }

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
        catch (PayrollApiException ex)
        {
            SetStatus(
                "PayrollServerRejected",
                (int)ex.StatusCode,
                ex.ProblemCode ?? "UNKNOWN");
        }
        catch (PayrollOutcomeUnknownException ex)
        {
            SetStatus("PayrollOutcomeUnknown", ex.CommandId);
        }
        catch (Exception)
        {
            SetStatus("PayrollOperationFailed");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static string? NormalizeStatusFilter(string? raw) =>
        string.IsNullOrWhiteSpace(raw) || string.Equals(raw.Trim(), "All", StringComparison.OrdinalIgnoreCase)
            ? null
            : raw.Trim();

    private static bool TryParseOptionalPositiveLong(string? raw, out long? value)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            value = null;
            return true;
        }

        if (long.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) &&
            parsed > 0)
        {
            value = parsed;
            return true;
        }

        value = null;
        return false;
    }

    private static bool TryParseRequiredPositiveLong(string? raw, out long value)
    {
        if (!string.IsNullOrWhiteSpace(raw) &&
            long.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) &&
            parsed > 0)
        {
            value = parsed;
            return true;
        }

        value = 0;
        return false;
    }

    private static bool TryParseNonNegativeDecimal(string? raw, out decimal value)
    {
        if (!string.IsNullOrWhiteSpace(raw) &&
            decimal.TryParse(raw.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) &&
            parsed >= 0m)
        {
            value = parsed;
            return true;
        }

        value = 0m;
        return false;
    }

    private static bool TryParseDate(string? raw, out DateOnly value)
    {
        if (!string.IsNullOrWhiteSpace(raw) &&
            DateOnly.TryParse(raw.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            value = parsed;
            return true;
        }

        value = default;
        return false;
    }

    private static string ResolveApplicationVersion() =>
        Assembly.GetEntryAssembly()?.GetName().Version?.ToString() ??
        Assembly.GetExecutingAssembly().GetName().Version?.ToString() ??
        "1.0.0";

    private static void ReplaceCollection<T>(ObservableCollection<T> target, IEnumerable<T> items)
    {
        target.Clear();
        foreach (var item in items)
        {
            target.Add(item);
        }
    }
}
