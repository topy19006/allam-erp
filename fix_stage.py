import subprocess, os
os.chdir('/home/sandbox/work/allam-erp')

p = 'src/AllamErp.Wpf/ViewModels/StagePaymentsViewModel.cs'
s = open(p, encoding='utf-8').read()

s = s.replace('''    public async Task LoadAsync()
    {
        Orders.Clear();''', '''    private bool _loading;

    public async Task LoadAsync()
    {
        // أثناء التحميل بنمنع الـhandler إنه يبدأ تحديث تاني على نفس الـDbContext.
        _loading = true;
        try
        {
            await LoadCoreAsync();
        }
        finally
        {
            _loading = false;
        }

        await RefreshAsync();
    }

    private async Task LoadCoreAsync()
    {
        Orders.Clear();''')

s = s.replace('''        SelectedOrder ??= Orders.FirstOrDefault();
        await RefreshAsync();
    }''', '''        SelectedOrder ??= Orders.FirstOrDefault();
    }''')

s = s.replace('''    partial void OnSelectedOrderChanged(StageOrderOption? value)
    {
        if (value is not null) _ = RefreshAsync();
    }''', '''    partial void OnSelectedOrderChanged(StageOrderOption? value)
    {
        if (!_loading && value is not null) _ = RefreshAsync();
    }''')

open(p, 'w', encoding='utf-8').write(s)

subprocess.run(['git', 'add', '-A'], check=True)
subprocess.run(['git', 'commit', '-q', '-m', 'fix(stage-payments): one load at a time so the screen never races itself'], check=True)
subprocess.run(['git', 'push', 'https://github.com/topy19006/allam-erp.git', 'main'], check=True)
print('pushed')
