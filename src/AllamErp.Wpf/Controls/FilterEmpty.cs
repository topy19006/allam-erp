using System.ComponentModel;
using System.Reflection;
using System.Windows;
using System.Windows.Input;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// بند ٢٩: بيربط «مفيش نتائج للفلتر ده» بالفلتر اللي على الشاشة من غير ما كل ViewModel يكتب حاجة.
/// بيدوّر على خانة البحث (SearchText / FilterText / Query / Search) في الـDataContext:
/// لو فيها كلام، الحالة بتبقى «فلتر» وبيظهر زر «امسح الفلتر»؛ لو فاضية، تفضل الرسالة العادية.
/// </summary>
public static class FilterEmpty
{
    private static readonly string[] SearchNames = { "SearchText", "FilterText", "Query", "Search", "SearchTerm", "Terms" };

    public static readonly DependencyProperty SourceProperty = DependencyProperty.RegisterAttached(
        "Source", typeof(object), typeof(FilterEmpty), new PropertyMetadata(null, OnSourceChanged));

    private static readonly DependencyProperty HandlerProperty = DependencyProperty.RegisterAttached(
        "Handler", typeof(PropertyChangedEventHandler), typeof(FilterEmpty), new PropertyMetadata(null));

    public static void SetSource(DependencyObject element, object? value) => element.SetValue(SourceProperty, value);

    public static object? GetSource(DependencyObject element) => element.GetValue(SourceProperty);

    private static void OnSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not EmptyState state) return;

        if (state.GetValue(HandlerProperty) is PropertyChangedEventHandler previous
            && e.OldValue is INotifyPropertyChanged oldSource)
        {
            oldSource.PropertyChanged -= previous;
        }

        state.SetValue(HandlerProperty, null);

        if (e.NewValue is not INotifyPropertyChanged source)
        {
            state.Filtered = false;
            state.ActionCommand = null;
            return;
        }

        PropertyChangedEventHandler handler = (_, args) =>
        {
            if (args.PropertyName is null || SearchNames.Contains(args.PropertyName)) Apply(state, source);
        };

        source.PropertyChanged += handler;
        state.SetValue(HandlerProperty, handler);
        Apply(state, source);
    }

    private static void Apply(EmptyState state, object source)
    {
        var property = SearchNames
            .Select(name => source.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance))
            .FirstOrDefault(info => info is { CanRead: true, CanWrite: true } && info.PropertyType == typeof(string));

        if (property is null)
        {
            state.Filtered = false;
            state.ActionCommand = null;
            return;
        }

        var active = !string.IsNullOrWhiteSpace(property.GetValue(source) as string);
        state.Filtered = active;
        state.ActionCommand = active
            ? new ClearCommand(() =>
            {
                property.SetValue(source, string.Empty);
                InvokeIfPresent(source, "ReloadCommand", "RefreshCommand", "LoadCommand");
            })
            : null;
    }

    private static void InvokeIfPresent(object source, params string[] commandNames)
    {
        foreach (var name in commandNames)
        {
            if (source.GetType().GetProperty(name)?.GetValue(source) is ICommand command
                && command.CanExecute(null))
            {
                command.Execute(null);
                return;
            }
        }
    }

    private sealed class ClearCommand : ICommand
    {
        private readonly Action _action;

        public ClearCommand(Action action) => _action = action;

        public event EventHandler? CanExecuteChanged
        {
            add { }
            remove { }
        }

        public bool CanExecute(object? parameter) => true;

        public void Execute(object? parameter) => _action();
    }
}
