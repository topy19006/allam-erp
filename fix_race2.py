import subprocess, os
os.chdir('/home/sandbox/work/allam-erp')

p = 'src/AllamErp.Wpf/ViewModels/ShellViewModel.cs'
s = open(p, encoding='utf-8').read()
s = s.replace('''    private readonly NavigationService _navigation;
    private readonly SettingsService _settings;''', '''    private readonly NavigationService _navigation;
    private readonly SettingsService _settings;

    /// <summary>التحميل الأول للشل — بيتستنى قبل أي شاشة تانية عشان مفيش تحميلين على نفس الـDbContext.</summary>
    public Task Initialized { get; }''')
open(p, 'w', encoding='utf-8').write(s)

# the snapshot tool waits for the shell load before switching screens
p = 'tools/AllamErp.UiSnapshot/Program.cs'
s = open(p, encoding='utf-8').read()
s = s.replace('''        var shell = (ShellViewModel)window.DataContext;
        shell.ShowScreen(screen);''', '''        var shell = (ShellViewModel)window.DataContext;

        // بنستنى التحميل الأول للشل يخلص، وإلا الشاشة الجديدة بتفتح تحميل تاني على نفس الـDbContext.
        var waited = 0;
        while (!shell.Initialized.IsCompleted && waited < 30000)
        {
            Pump(100);
            waited += 100;
        }

        Log($"shell initialized after {waited} ms (completed={shell.Initialized.IsCompleted})");

        shell.ShowScreen(screen);''')
open(p, 'w', encoding='utf-8').write(s)

subprocess.run(['git', 'add', '-A'], check=True)
subprocess.run(['git', 'commit', '-q', '-m', 'fix(render): wait for the shell load before opening a screen, and keep one shared context'], check=True)
subprocess.run(['git', 'push', 'https://github.com/topy19006/allam-erp.git', 'main'], check=True)
print('pushed')
