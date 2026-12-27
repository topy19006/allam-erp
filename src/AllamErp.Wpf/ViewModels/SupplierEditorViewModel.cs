using System.Globalization;
using AllamErp.Application.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

/// <summary>شاشة إضافة/تعديل مورد — الموردين كانوا بيتضافوا باستيراد Excel بس.</summary>
public sealed partial class SupplierEditorViewModel : ObservableObject
{
    private readonly SupplierService _suppliers;
    private int? _supplierId;

    public SupplierEditorViewModel(SupplierService suppliers) => _suppliers = suppliers;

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
    [ObservableProperty] private bool isBusy;

    public event EventHandler? Saved;

    public async Task LoadAsync(int? supplierId, CancellationToken cancellationToken = default)
    {
        _supplierId = supplierId;
        Title = supplierId is null ? "مورد جديد" : "تعديل مورد";
        if (supplierId is null) return;

        var supplier = await _suppliers.FindAsync(supplierId.Value, cancellationToken);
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
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        Message = null;
        try
        {
            if (!AllamErp.Shared.ArabicInput.TryInt(PaymentTermsDays, out var terms))
            {
                Message = "مدة السداد مش رقم صحيح.";
                return;
            }

            var draft = new SupplierDraft(Code, Name, Phone, Address, Category, terms, PaymentTermsText, TaxRegNo, Notes,
                IsActive);
            var result = _supplierId is null
                ? await _suppliers.CreateAsync(draft)
                : await _suppliers.UpdateAsync(_supplierId.Value, draft);

            if (result.IsFailure) { Message = result.Error.Message; return; }
            Saved?.Invoke(this, EventArgs.Empty);
        }
        finally { IsBusy = false; }
    }
}
