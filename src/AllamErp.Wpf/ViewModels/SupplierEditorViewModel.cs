using System.Globalization;
using AllamErp.Application.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

/// <summary>
/// شاشة إضافة/تعديل طرف — مورد أو عميل. الموردين كانوا بيتضافوا باستيراد Excel بس،
/// والعملاء كانوا بيتضافوا من محرر الفاتورة بس، فشاشة العملاء ماكانش ليها زر إضافة.
/// </summary>
public sealed partial class SupplierEditorViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly SupplierService _suppliers;
    private readonly CustomerService _customers;
    private int? _partyId;

    public SupplierEditorViewModel(SupplierService suppliers, CustomerService customers)
    {
        _suppliers = suppliers;
        _customers = customers;
    }

    /// <summary>supplier أو customer — بيحدد الخدمة والتسميات.</summary>
    [ObservableProperty] private string kind = "supplier";
    [ObservableProperty] private string title = "مورد جديد";
    [ObservableProperty] private string code = string.Empty;
    [ObservableProperty] private string name = string.Empty;
    [ObservableProperty] private string phone = string.Empty;
    [ObservableProperty] private string address = string.Empty;
    [ObservableProperty] private string category = string.Empty;
    [ObservableProperty] private string paymentTermsDays = "30";
    [ObservableProperty] private string paymentTermsText = string.Empty;
    [ObservableProperty] private string taxRegNo = string.Empty;
    [ObservableProperty] private string notes = string.Empty;
    [ObservableProperty] private bool isActive = true;
    [ObservableProperty] private string? message;
    /// <summary>
    /// اسم الحقل اللي سبب آخر رسالة خطأ — <see cref="Controls.ErrorFocus"/> بيرجّع التركيز عليه.
    /// بيتحط عند كل فحص بيخص حقل بعينه، وبيتفضّى مع بداية كل حفظ.
    /// </summary>
    public string? ErrorFieldName { get; private set; }

    [ObservableProperty] private bool isBusy;

    public event EventHandler? Saved;

    /// <summary>العميل مالوش «مفعّل» في قاعدة البيانات — الاختيار ده للموردين بس.</summary>
    public bool IsSupplier => Kind == "supplier";
    public string Hint => IsSupplier
        ? "بيانات المورد اللي بتظهر في أوامر الشراء وفواتير الموردين."
        : "بيانات العميل اللي بتظهر في الفواتير وكشوف الحساب.";
    public string CodeLabel => IsSupplier ? "كود المورد" : "كود العميل";
    public string NameLabel => IsSupplier ? "اسم المورد" : "اسم العميل";
    public string ActiveLabel => "مورد مفعّل (الموقوف مايظهرش في اختيار الموردين)";

    partial void OnKindChanged(string value)
    {
        OnPropertyChanged(nameof(IsSupplier));
        OnPropertyChanged(nameof(Hint));
        OnPropertyChanged(nameof(CodeLabel));
        OnPropertyChanged(nameof(NameLabel));
        OnPropertyChanged(nameof(ActiveLabel));
        RefreshTitle();
    }

    private void RefreshTitle()
    {
        Title = (_partyId is null, IsSupplier) switch
        {
            (true, true) => "مورد جديد",
            (true, false) => "عميل جديد",
            (false, true) => "تعديل مورد",
            (false, false) => "تعديل عميل"
        };
    }

    public async Task LoadAsync(int? partyId, string kind = "supplier",
        CancellationToken cancellationToken = default)
    {
        Kind = kind;
        _partyId = partyId;
        RefreshTitle();
        if (partyId is null) return;

        if (IsSupplier)
        {
            var supplier = await _suppliers.FindAsync(partyId.Value, cancellationToken);
            if (supplier is null) { Message = "المورد غير موجود."; return; }

            Code = supplier.Code;
            Name = supplier.Name;
            Phone = supplier.Phone ?? string.Empty;
            Address = supplier.Address ?? string.Empty;
            Category = supplier.Category ?? string.Empty;
            PaymentTermsDays = supplier.PaymentTermsDays.ToString(CultureInfo.InvariantCulture);
            PaymentTermsText = supplier.PaymentTermsText ?? string.Empty;
            TaxRegNo = supplier.TaxRegNo ?? string.Empty;
            Notes = supplier.Notes ?? string.Empty;
            IsActive = supplier.IsActive;
            return;
        }

        var customer = await _customers.FindAsync(partyId.Value, cancellationToken);
        if (customer is null) { Message = "العميل غير موجود."; return; }

        Code = customer.Code;
        Name = customer.Name;
        Phone = customer.Phone ?? string.Empty;
        Address = customer.Address ?? string.Empty;
        PaymentTermsDays = customer.PaymentTermsDays.ToString(CultureInfo.InvariantCulture);
        PaymentTermsText = customer.PaymentTermsText ?? string.Empty;
        TaxRegNo = customer.TaxRegNo ?? string.Empty;
        Notes = customer.Notes ?? string.Empty;
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        Message = null;
        ErrorFieldName = null;
        try
        {
            if (!AllamErp.Shared.ArabicInput.TryInt(PaymentTermsDays, out var terms))
            {
                ErrorFieldName = "مدة السداد";
                Message = "مدة السداد مش رقم صحيح.";
                return;
            }

            if (IsSupplier)
            {
                var draft = new SupplierDraft(Code, Name, Phone, Address, Category, terms, PaymentTermsText, TaxRegNo,
                    Notes, IsActive);
                var result = _partyId is null
                    ? await _suppliers.CreateAsync(draft)
                    : await _suppliers.UpdateAsync(_partyId.Value, draft);

                if (result.IsFailure) { Message = result.Error.Message; return; }
                Saved?.Invoke(this, EventArgs.Empty);
                return;
            }

            var customerDraft = new CustomerDraft(Code, Name, Phone, Address, terms, PaymentTermsText, TaxRegNo, Notes);
            var customerResult = _partyId is null
                ? await _customers.CreateAsync(customerDraft)
                : await _customers.UpdateAsync(_partyId.Value, customerDraft);

            if (customerResult.IsFailure) { Message = customerResult.Error.Message; return; }
            Saved?.Invoke(this, EventArgs.Empty);
        }
        finally { IsBusy = false; }
    }
}
