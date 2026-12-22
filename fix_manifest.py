import subprocess, os
os.chdir('/home/sandbox/work/allam-erp')

# manifest to a file as well as stdout, plus a diagnostic line
p = 'tools/AllamErp.UiSnapshot/Program.cs'
s = open(p, encoding='utf-8').read()
old = '''        if (args.Contains("--manifest"))
        {
            foreach (var registration in AllamErp.Wpf.Navigation.NavigationService.Registrations)
            {
                Console.WriteLine($"{registration.Key}|ui-{registration.Key.ToLowerInvariant()}-sqlite.png|");
                foreach (var variant in registration.SnapshotVariants)
                {
                    var extra = variant.Args.Length == 0 ? string.Empty : " " + string.Join(" ", variant.Args);
                    Console.WriteLine($"{registration.Key}|ui-{registration.Key.ToLowerInvariant()}-{variant.Suffix}-sqlite.png|{extra}");
                }
            }

            return 0;
        }'''
new = '''        if (args.Contains("--manifest"))
        {
            var lines = new List<string>();
            foreach (var registration in AllamErp.Wpf.Navigation.NavigationService.Registrations)
            {
                lines.Add($"{registration.Key}|ui-{registration.Key.ToLowerInvariant()}-sqlite.png|");
                foreach (var variant in registration.SnapshotVariants)
                {
                    var extra = variant.Args.Length == 0 ? string.Empty : " " + string.Join(" ", variant.Args);
                    lines.Add($"{registration.Key}|ui-{registration.Key.ToLowerInvariant()}-{variant.Suffix}-sqlite.png|{extra}");
                }
            }

            Log($"manifest: {lines.Count} entries");
            foreach (var line in lines) Console.WriteLine(line);

            // التطبيق ده WinExe، فبنكتب الملف كمان عشان الـworkflow يقراه من غير ما يعتمد على stdout.
            var manifestPath = ValueOf(args, "--manifest-file") ?? "screens.manifest";
            File.WriteAllLines(manifestPath, lines);
            return 0;
        }'''
assert old in s
s = s.replace(old, new)
open(p, 'w', encoding='utf-8').write(s)

# workflow reads the file
p = '.github/workflows/ui-screenshots.yml'
s = open(p, encoding='utf-8').read()
s = s.replace('''          $manifest = & "publish-snapshot\\AllamErp.UiSnapshot.exe" --manifest
          if (-not $manifest) { Write-Host "مفيش بيان شاشات"; exit 1 }''',
'''          Remove-Item screens.manifest -ErrorAction SilentlyContinue
          & "publish-snapshot\\AllamErp.UiSnapshot.exe" --manifest --manifest-file screens.manifest | Out-Null
          if (-not (Test-Path screens.manifest)) { Write-Host "مفيش بيان شاشات"; exit 1 }
          $manifest = Get-Content screens.manifest
          if (-not $manifest) { Write-Host "بيان الشاشات فاضي"; exit 1 }
          Write-Host "بيان الشاشات: $($manifest.Count) سطر"''')
open(p, 'w', encoding='utf-8').write(s)

subprocess.run(['git', 'add', '-A'], check=True)
subprocess.run(['git', 'commit', '-q', '-m', 'ci(screens): write the screen manifest to a file so the runner always reads it'], check=True)
subprocess.run(['git', 'push', 'https://github.com/topy19006/allam-erp.git', 'main'], check=True)
print('pushed')
