import subprocess, os
os.chdir('/home/sandbox/work/allam-erp')

subprocess.run(['git', 'checkout', '-q', 'main'], check=True)

# 1) reject non-canonical base32 padding so a changed last character can never decode to the same bytes
p = 'src/AllamErp.Infrastructure/Licensing/LicenseCode.cs'
s = open(p, encoding='utf-8').read()
s = s.replace('''        if (outIndex != CodeBytes) return false;
        bytes = result;
        return true;''', '''        // آخر حرف بيشيل بتات زيادة: لازم تكون أصفار، وإلا يبقى الكود مش الصيغة القياسية
        if (bitCount > 0 && (bitBuffer & ((1 << bitCount) - 1)) != 0) return false;

        if (outIndex != CodeBytes) return false;
        bytes = result;
        return true;''')
open(p, 'w', encoding='utf-8').write(s)

# 2) the e2e tamper test changes a character in the middle of the code, not the padding
p = '.github/workflows/license-e2e.yml'
s = open(p, encoding='utf-8').read()
s = s.replace('''          $tampered = $code.Substring(0, $code.Length - 1) + $(if ($code.EndsWith("2")) { "3" } else { "2" })''',
              '''          # نغيّر حرف في نص الكود (مش آخر حرف، لأنه ممكن يكون بتات زيادة)
          $index = 12
          $original = $code[$index]
          $replacement = if ($original -eq '2') { '3' } else { '2' }
          $tampered = $code.Substring(0, $index) + $replacement + $code.Substring($index + 1)''')
open(p, 'w', encoding='utf-8').write(s)

subprocess.run(['git', 'add', '-A'], check=True)
subprocess.run(['git', 'commit', '-q', '-m', 'fix(license): reject non-canonical codes and tamper a payload character in the e2e'], check=True)
subprocess.run(['git', 'push', 'https://github.com/topy19006/allam-erp.git', 'main'], check=True)
print('pushed main')
