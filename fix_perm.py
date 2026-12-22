import subprocess, os
os.chdir('/home/sandbox/work/allam-erp')

p = 'src/AllamErp.Wpf/ViewModels/PermissionsViewModel.cs'
s = open(p, encoding='utf-8').read()
s = s.replace('''public sealed partial class PermissionCellItem : ObservableObject
{
    /// <summary>أثناء التحميل بنمنع أي تحميل تاني على نفس الـDbContext.</summary>
    private bool _suppressReload;
    public PermissionCellItem(PermissionCell cell)''', '''public sealed partial class PermissionCellItem : ObservableObject
{
    public PermissionCellItem(PermissionCell cell)''')
s = s.replace('''public sealed partial class PermissionsViewModel : ObservableObject
{
    private readonly PermissionAdminService _permissions;''', '''public sealed partial class PermissionsViewModel : ObservableObject
{
    private readonly PermissionAdminService _permissions;

    /// <summary>أثناء التحميل بنمنع أي تحميل تاني على نفس الـDbContext.</summary>
    private bool _suppressReload;''')
open(p, 'w', encoding='utf-8').write(s)

subprocess.run(['git', 'add', '-A'], check=True)
subprocess.run(['git', 'commit', '-q', '-m', 'fix(permissions): put the load guard on the view model, not the cell item'], check=True)
subprocess.run(['git', 'push', 'https://github.com/topy19006/allam-erp.git', 'HEAD:refs/heads/main'], check=True)
print('pushed')
