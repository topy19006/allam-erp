import subprocess, os
os.chdir('/home/sandbox/work/allam-erp')

subprocess.run(['git', 'checkout', '-q', 'main'], check=True)
subprocess.run(['git', 'pull', '-q', 'https://github.com/topy19006/allam-erp.git', 'main'], check=True)

p = 'src/AllamErp.Wpf/Navigation/NavigationService.cs'
s = open(p, encoding='utf-8').read()
s = s.replace('''using System.Windows;''', '''using System.Windows;
using Microsoft.Extensions.DependencyInjection;''')
s = s.replace('''    private readonly IServiceProvider _services;

    public NavigationService(IServiceProvider services) => _services = services;''', '''    private readonly IServiceProvider _services;
    private readonly Dictionary<string, IServiceScope> _scopes = new(StringComparer.Ordinal);

    public NavigationService(IServiceProvider services) => _services = services;''')
s = s.replace('''    public FrameworkElement? Create(string key)
    {
        if (!Screens.TryGetValue(key, out var type)) return null;
        return _services.GetService(type) as FrameworkElement;
    }''', '''    /// <summary>
    /// كل شاشة بتتعمل جوه scope لوحدها، فكل شاشة ليها DbContext خاص بيها —
    /// ومن غير كده شاشتين بيحملوا في نفس الوقت بيتخانقوا على نفس الـcontext.
    /// الـscope بيفضل حي مع الشاشة (مش بنعمله dispose عشان مفيش تحميل شغال يتقفل تحته).
    /// </summary>
    public FrameworkElement? Create(string key)
    {
        if (!Screens.TryGetValue(key, out var type)) return null;

        var scope = _services.GetRequiredService<IServiceScopeFactory>().CreateScope();
        _scopes[key] = scope;
        return scope.ServiceProvider.GetService(type) as FrameworkElement;
    }''')
open(p, 'w', encoding='utf-8').write(s)

subprocess.run(['git', 'add', '-A'], check=True)
subprocess.run(['git', 'commit', '-q', '-m', 'fix(ui): give every screen its own DI scope so two screens never share one DbContext'], check=True)
subprocess.run(['git', 'push', 'https://github.com/topy19006/allam-erp.git', 'main'], check=True)
print('main pushed')
