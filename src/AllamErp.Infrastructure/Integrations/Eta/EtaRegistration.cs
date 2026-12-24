using System.Net;
using AllamErp.Application.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AllamErp.Infrastructure.Integrations.Eta;

/// <summary>
/// HttpClient واحد مشترك لكل عمليات ETA: إعادة استخدام الاتصالات، ومن غير مهلة ثابتة —
/// المهلة بتتحسب لكل طلب من الإعدادات (EtaApiOptions.RequestTimeout).
/// </summary>
public sealed class EtaHttpClientProvider
{
    private readonly Lazy<HttpClient> _client = new(() => new HttpClient(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
    })
    {
        Timeout = Timeout.InfiniteTimeSpan
    });

    public HttpClient Client => _client.Value;
}

/// <summary>تسجيل عميل واجهة ETA (مصادقة + إرسال + متابعة حالة) في ملف لوحده.</summary>
public static class EtaRegistration
{
    public static IServiceCollection AddAllamErpEtaApi(this IServiceCollection services)
    {
        services.AddSingleton<EtaHttpClientProvider>();

        services.AddScoped<IEtaApiOptionsProvider, EtaApiOptionsProvider>();
        services.AddSingleton<IEtaAccessTokenProvider>(sp => new EtaAccessTokenProvider(
            sp.GetRequiredService<EtaHttpClientProvider>().Client,
            sp.GetRequiredService<ILogger<EtaAccessTokenProvider>>()));
        services.AddScoped<IEtaApiClient>(sp => new EtaApiClient(
            sp.GetRequiredService<EtaHttpClientProvider>().Client,
            sp.GetRequiredService<IEtaAccessTokenProvider>(),
            sp.GetRequiredService<IEtaApiOptionsProvider>(),
            sp.GetRequiredService<ILogger<EtaApiClient>>()));
        services.AddScoped<EtaSubmissionService>();
        return services;
    }
}
