using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Wpf.Services;
using AllamErp.Wpf.ViewModels;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// شاشة أسعار القطع: «إضافة مرحلة إنتاج» و«تعديل المرحلة» بيفتحوا المحرر عن طريق العقد
/// <see cref="IStageEditorDialog"/>، مش عن طريق App.Services — اللي كان بيرمي
/// InvalidCastException في أي مضيف مش هو التطبيق (أداة اللقطات مثلًا) وبيمنع الشاشة من الفتح.
/// </summary>
public sealed class PieceRatesStageEditorTests
{
    private sealed class FakeStageEditor : IStageEditorDialog
    {
        public List<int?> Calls { get; } = new();
        public bool? Result { get; set; }

        public bool? Show(int? stageId)
        {
            Calls.Add(stageId);
            return Result;
        }
    }

    private static PieceRatesViewModel Build(IServiceProvider scope, IStageEditorDialog editor) =>
        new(scope.GetRequiredService<IAppDbContext>(), scope.GetRequiredService<IClock>(), editor);

    [Fact]
    public async Task NewStageCommand_OpensTheEditorForANewStage()
    {
        using var host = new ScreenHost();
        var editor = new FakeStageEditor { Result = true };
        using var scope = host.CreateScope();

        var vm = Build(scope.ServiceProvider, editor);
        await vm.LoadAsync();

        await vm.NewStageCommand.ExecuteAsync(null);

        editor.Calls.Should().ContainSingle().Which.Should().BeNull();
        vm.Stages.Should().NotBeEmpty();
    }

    [Fact]
    public async Task EditStageCommand_OpensTheEditorOnTheSelectedStage()
    {
        using var host = new ScreenHost();
        var editor = new FakeStageEditor { Result = false };
        using var scope = host.CreateScope();

        var vm = Build(scope.ServiceProvider, editor);
        await vm.LoadAsync();
        vm.Stages.Should().NotBeEmpty();
        vm.SelectedStage = vm.Stages[0];

        await vm.EditStageCommand.ExecuteAsync(null);

        editor.Calls.Should().ContainSingle().Which.Should().Be(vm.SelectedStage!.Id);
    }

    [Fact]
    public async Task StageEditor_Save_CreatesTheStage()
    {
        using var host = new ScreenHost();
        using var scope = host.CreateScope();

        var vm = scope.ServiceProvider.GetRequiredService<StageEditorViewModel>();
        await vm.LoadAsync(null);
        vm.Name = "تشطيب نهائي";
        vm.SortOrder = "77";
        vm.DepartmentKey = Departments.Sewing;
        vm.DefaultPieceRate = "2.5";

        await vm.SaveCommand.ExecuteAsync(null);

        vm.Message.Should().BeNullOrEmpty();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.ProductionStages.AnyAsync(s => s.Name == "تشطيب نهائي")).Should().BeTrue();
    }
}
