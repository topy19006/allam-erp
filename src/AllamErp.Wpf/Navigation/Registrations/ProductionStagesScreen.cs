using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة ProductionStages (جدول المراحل — قسم الخياطة).</summary>
public sealed class ProductionStagesScreen : IScreenRegistration
{
    public string Key => "ProductionStages";

    public Type ViewType => typeof(ProductionStagesView);
}
