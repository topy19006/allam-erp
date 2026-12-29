using AllamErp.Wpf.Navigation;
using AllamErp.Wpf.ViewModels;
using AllamErp.Wpf.Views;
using AllamErp.Wpf.Views.Screens;
using Microsoft.Extensions.DependencyInjection;

namespace AllamErp.Wpf;

/// <summary>Registers every window, screen and view model of the desktop app.</summary>
public static class UiRegistration
{
    public static IServiceCollection AddAllamErpUi(this IServiceCollection services)
    {
        services.AddSingleton<NavigationService>();

        // آخر خطوات المستخدم لملف «في مشكلة» (بند ١٧٣) + ضغط الصور والمصغّرات (بند ٨٧).
        services.AddSingleton<AllamErp.Application.Abstractions.IActivityTrail,
            AllamErp.Wpf.Services.ActivityTrail>();
        services.AddSingleton<AllamErp.Application.Abstractions.IImageProcessor,
            AllamErp.Wpf.Services.WpfImageProcessor>();

        // حفظ المرفقات بحدود الحجم والنوع والضغط (بند ٨٧).
        services.AddTransient<AllamErp.Wpf.Services.AttachmentStore>();

        // طباعة السندات والملصقات + الخروج التلقائي بعد الخمول (١١.٩).
        services.AddTransient<AllamErp.Wpf.Services.PrintService>();

        // تصدير ورقة PDF من الشاشة (جرد المخزون وكشوف العملاء) بترويسة الشركة.
        services.AddTransient<AllamErp.Wpf.Services.DocumentShareService>();

        // الورق المطبوع: بيبني المستند من البيانات الحقيقية ويحفظه PDF في مجلد الطباعة.
        services.AddTransient<AllamErp.Wpf.Services.PaperPrintService>();

        // كشوف الرواتب: بتتبني على الورق المعتمد وتتحفظ PDF في مجلد الطباعة.
        services.AddTransient<AllamErp.Wpf.Services.PayrollPrintService>();

        // محرر المراحل: الشاشة بتطلبه بالعقد وبيتفتح في نطاقه، مش من App.Services.
        services.AddTransient<AllamErp.Wpf.Services.IStageEditorDialog, AllamErp.Wpf.Services.StageEditorDialog>();

        // محررات الأصناف والموردين: نفس النمط — عقد ونطاق بدل App.Services.
        services.AddTransient<AllamErp.Wpf.Services.IItemEditorDialog, AllamErp.Wpf.Services.ItemEditorDialog>();
        services.AddTransient<AllamErp.Wpf.Services.ISupplierEditorDialog, AllamErp.Wpf.Services.SupplierEditorDialog>();
        services.AddSingleton<Microsoft.Extensions.Hosting.IHostedService, AllamErp.Wpf.Services.IdleSessionService>();

        // نموذج أمر السلك سكرين: القسم متعبّي ومعطّل، والحساب من SilkOrderCosting.
        // فصل التصميمات: المحرك والكانفس وشريط الأفلام — قسم السلك سكرين.
        services.AddTransient<SeparationWorkspaceViewModel>();
        services.AddTransient<SeparationRecoveryViewModel>();
        services.AddTransient<Views.Screens.SeparationWorkspaceView>();
        services.AddTransient<SilkOrderFormViewModel>();
        services.AddTransient<SilkOrderFormView>();

        services.AddTransient<LoginViewModel>();
        services.AddTransient<LoginWindow>();
        services.AddTransient<ActivationViewModel>();
        services.AddTransient<ActivationWindow>();
        services.AddTransient<PricingViewModel>();
        services.AddTransient<PricingWindow>();
        services.AddTransient<SupportViewModel>();
        services.AddTransient<SupportWindow>();
        services.AddTransient<ChangePasswordViewModel>();
        services.AddTransient<ChangePasswordWindow>();
        services.AddTransient<ShellViewModel>();
        services.AddTransient<ShellWindow>();

        // كل الـViewModels وكل شاشات المجلد بتتسجل أوتوماتيك — الشاشة الجديدة مش محتاجة تعديل هنا.
        foreach (var type in typeof(UiRegistration).Assembly.GetTypes()
                     .Where(type => type is { IsAbstract: false, IsInterface: false }
                                    && ((type.Namespace?.StartsWith("AllamErp.Wpf.ViewModels", StringComparison.Ordinal) == true
                                         && type.Name.EndsWith("ViewModel", StringComparison.Ordinal))
                                        || (type.Namespace?.StartsWith("AllamErp.Wpf.Views.Screens", StringComparison.Ordinal) == true
                                            && typeof(System.Windows.FrameworkElement).IsAssignableFrom(type)))))
        {
            services.AddTransient(type);

            // فورم أمر القسم بيتسجّل كمان بعقده، فشاشة الأوامر الموحّدة بتاخد IEnumerable<IDepartmentOrderForm>
            // وبتلاقي كل أقسام النظام من غير ما تعرف أسماء كلاساتها.
            if (typeof(AllamErp.Wpf.Navigation.IDepartmentOrderForm).IsAssignableFrom(type))
                services.AddTransient(typeof(AllamErp.Wpf.Navigation.IDepartmentOrderForm), type);
        }

        return services;
    }
}
