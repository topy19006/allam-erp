using AllamErp.Application.Services.Insights;
using AllamErp.Infrastructure.Integrations.Eta;
using Microsoft.Extensions.DependencyInjection;

namespace AllamErp.Infrastructure.Integrations;

/// <summary>تسجيل خدمات القسم ٩ (التقارير) والقسم ١١ (التكامل الخارجي) في ملف لوحده.</summary>
public static class IntegrationRegistration
{
    public static IServiceCollection AddAllamErpIntegrations(this IServiceCollection services)
    {
        // نفس الـDbContext لكن بواجهة التكامل (جداول الرسائل والفاتورة الإلكترونية ومفاتيح الـAPI).
        services.AddScoped<AllamErp.Application.Abstractions.IIntegrationDbContext>(sp =>
            sp.GetRequiredService<AllamErp.Infrastructure.Persistence.AppDbContext>());

        // القسم ٩ — التقارير والتحليلات
        services.AddScoped<ReportsInsightsService>();
        services.AddScoped<ReportFavoritesService>();
        services.AddScoped<ManagementReportService>();
        services.AddScoped<ReportDeliveryService>();

        // القسم ١١ — التكامل الخارجي
        services.AddScoped<IntegrationSettingsService>();
        services.AddScoped<OutboundMessagingService>();
        services.AddScoped<EtaInvoiceService>();
        // واجهة الفاتورة الإلكترونية اللي الشاشات بتتكلم معاها — الشاشات مش عارفة حاجة عن التنفيذ.
        services.AddScoped<AllamErp.Application.Abstractions.IEtaInvoicingService, EtaInvoicingService>();
        services.AddScoped<BankStatementImportService>();
        services.AddScoped<BarcodeLookupService>();
        services.AddScoped<AccountantExportService>();
        services.AddScoped<PaymentCollectionService>();
        services.AddScoped<StoreOrderImportService>();
        services.AddScoped<NotificationService>();
        services.AddScoped<ApiKeyService>();
        services.AddSingleton<LocalApiHostedService>();

        // عميل واجهة الفاتورة الإلكترونية (ETA): مصادقة + إرسال + متابعة حالة.
        services.AddAllamErpEtaApi();
        return services;
    }
}
