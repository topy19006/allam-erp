import re, subprocess, os
os.chdir('/home/sandbox/work/allam-erp')

targets = [
    ('src/AllamErp.Wpf/ViewModels/CustomerStatementViewModel.cs', 'OnSelectedCustomerChanged', 'LoadAsync', 'ReportPageViewModel'),
    ('src/AllamErp.Wpf/ViewModels/PermissionsViewModel.cs', 'OnSelectedRoleChanged', 'LoadMatrixAsync', 'ObservableObject'),
]

for path, handler, loader, base in targets:
    s = open(path, encoding='utf-8').read()

    if '_suppressReload' not in s:
        match = re.search(r'public sealed partial class \w+ : %s\n\{\n' % base, s)
        assert match, path + ' class'
        insert_at = match.end()
        s = s[:insert_at] + '    /// <summary>أثناء التحميل بنمنع أي تحميل تاني على نفس الـDbContext.</summary>\n    private bool _suppressReload;\n' + s[insert_at:]

    old = re.search(r'    partial void %s\(([^)]*)\) => _ = %s\(\);' % (handler, loader), s)
    assert old, path + ' handler'
    s = s[:old.start()] + (
        '    partial void %s(%s)\n    {\n        if (!_suppressReload) _ = %s();\n    }' % (handler, old.group(1), loader)
    ) + s[old.end():]

    pattern = re.compile(r'(    (?:public |private |internal |protected )?(?:override )?async Task %s\(\)\n    \{\n)' % loader)
    match = pattern.search(s)
    assert match, path + ' loader'
    body_start = match.end()
    depth = 1
    i = body_start
    while depth > 0:
        if s[i] == '{':
            depth += 1
        elif s[i] == '}':
            depth -= 1
        i += 1
    body_end = i - 1
    body = s[body_start:body_end]
    indented = '\n'.join(('    ' + line if line.strip() else line) for line in body.split('\n'))
    new_body = ('        _suppressReload = true;\n        try\n        {\n' + indented +
                '\n        }\n        finally\n        {\n            _suppressReload = false;\n        }\n')
    s = s[:body_start] + new_body + s[body_end:]

    open(path, 'w', encoding='utf-8').write(s)
    print('guarded', path)

subprocess.run(['git', 'add', '-A'], check=True)
subprocess.run(['git', 'commit', '-q', '-m', 'fix(ui): one load at a time in cash boxes, customer statement and permissions'], check=True)
subprocess.run(['git', 'push', 'https://github.com/topy19006/allam-erp.git', 'main'], check=True)
print('pushed')
