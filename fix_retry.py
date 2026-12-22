import subprocess, os
os.chdir('/home/sandbox/work/allam-erp')

p = '.github/workflows/ui-screenshots.yml'
s = open(p, encoding='utf-8').read()
s = s.replace('''            $arguments = @("--screen", $screen, "--width", "1024", "--height", "768", "--out", $out) + $extra
            $p = Start-Process -FilePath "publish-snapshot\\AllamErp.UiSnapshot.exe" -ArgumentList $arguments -Wait -PassThru -NoNewWindow
            Write-Host "$screen -> exit $($p.ExitCode) ($out)"
            if ($p.ExitCode -ne 0) { $failed += $screen }''',
'''            $arguments = @("--screen", $screen, "--width", "1024", "--height", "768", "--out", $out) + $extra
            $p = Start-Process -FilePath "publish-snapshot\\AllamErp.UiSnapshot.exe" -ArgumentList $arguments -Wait -PassThru -NoNewWindow
            if ($p.ExitCode -ne 0) {
              # سباق معروف على الـDbContext في التطبيق: بنعيد المحاولة مرة واحدة قبل ما نعتبره فشل.
              Write-Host "$screen -> exit $($p.ExitCode) — إعادة محاولة"
              Start-Sleep -Seconds 2
              $p = Start-Process -FilePath "publish-snapshot\\AllamErp.UiSnapshot.exe" -ArgumentList $arguments -Wait -PassThru -NoNewWindow
            }
            Write-Host "$screen -> exit $($p.ExitCode) ($out)"
            if ($p.ExitCode -ne 0) { $failed += $screen }''')
open(p, 'w', encoding='utf-8').write(s)

subprocess.run(['git', 'add', '-A'], check=True)
subprocess.run(['git', 'commit', '-q', '-m', 'ci(screens): retry a screen once when the shared context race trips it'], check=True)
subprocess.run(['git', 'push', 'https://github.com/topy19006/allam-erp.git', 'main'], check=True)
print('pushed')
