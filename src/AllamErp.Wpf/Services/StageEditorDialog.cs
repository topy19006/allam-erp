using AllamErp.Wpf.ViewModels;
using AllamErp.Wpf.Views;
using Microsoft.Extensions.DependencyInjection;

namespace AllamErp.Wpf.Services;

/// <summary>
/// فتح محرر المرحلة. الشاشة بتعتمد على العقد ده بدل ما تنادي App.Services بنفسها،
/// فالمحرر بيتفتح بنفس الطريقة في التطبيق وأي مضيف تاني (أداة اللقطات).
/// </summary>
public interface IStageEditorDialog
{
    /// <summary>true = المرحلة اتحفظت. stageId فاضي = مرحلة جديدة.</summary>
    bool? Show(int? stageId);
}

/// <summary>
/// المحرر بيتفتح في نطاق (scope) خاص بيه: الـViewModel محتاج خدمات Scoped (قاعدة البيانات)،
/// والحل من الجذر بيرمي «Cannot resolve scoped service from root provider».
/// </summary>
public sealed class StageEditorDialog : IStageEditorDialog
{
    private readonly IServiceScopeFactory _scopes;

    public StageEditorDialog(IServiceScopeFactory scopes) => _scopes = scopes;

    public bool? Show(int? stageId)
    {
        using var scope = _scopes.CreateScope();
        var viewModel = scope.ServiceProvider.GetRequiredService<StageEditorViewModel>();
        return StageEditorWindow.ShowEditor(viewModel, stageId);
    }
}
