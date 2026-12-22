import subprocess, os
os.chdir('/home/sandbox/work/allam-erp')

# close the wrapped method properly in both view models
for path in ['src/AllamErp.Wpf/ViewModels/CustomerStatementViewModel.cs',
             'src/AllamErp.Wpf/ViewModels/PermissionsViewModel.cs']:
    s = open(path, encoding='utf-8').read()
    s = s.replace('''        }
        finally
        {
            _suppressReload = false;
        }
}
''', '''        }
        finally
        {
            _suppressReload = false;
        }
    }
''')
    open(path, 'w', encoding='utf-8').write(s)
    print('closed', path)

subprocess.run(['git', 'add', '-A'], check=True)
subprocess.run(['git', 'commit', '-q', '-m', 'fix(ui): correct the load guards in the cash box, statement and permissions view models'], check=True)
print('committed')
