import subprocess, os
os.chdir('/home/sandbox/work/allam-erp')

# 1) the panel generates its own ECDSA keypair now - drop the RSA temp key from the render step
p = '.github/workflows/ui-screenshots.yml'
s = open(p, encoding='utf-8').read()
s = s.replace('''          # مفتاح خاص مؤقت للرندر بس — بيتولد على الرنر وبيتمسح في الآخر.
          $rsa = [System.Security.Cryptography.RSA]::Create(2048)
          Set-Content -Path "license-test-key.pem" -Value $rsa.ExportRSAPrivateKeyPem() -NoNewline
          $env:ALLAM_LICENSE_PRIVATE_KEY = (Resolve-Path "license-test-key.pem").Path
''', '''          # اللوحة بتولّد زوج مفاتيحها بنفسها أول تشغيل — مفيش أي مفتاح جاهز هنا
          Remove-Item publish-license\\license-private-key.pem, publish-license\\license-public-key.pem -ErrorAction SilentlyContinue
''')
s = s.replace('          Remove-Item "license-test-key.pem" -Force\n', '')
open(p, 'w', encoding='utf-8').write(s)

# 2) EnsureKeyPair must never crash the panel because of a stale or foreign key file
p = 'src/AllamErp.Infrastructure/Licensing/LicenseKeys.cs'
s = open(p, encoding='utf-8').read()
s = s.replace('''        if (File.Exists(privatePath))
        {
            if (!File.Exists(PublicKeyPath())) WritePublicFrom(privatePath);
            CopyPublicKeyNextToApp();
            return;
        }''', '''        if (File.Exists(privatePath))
        {
            if (!File.Exists(PublicKeyPath()))
            {
                try
                {
                    WritePublicFrom(privatePath);
                }
                catch (Exception)
                {
                    // مفتاح قديم أو مش صالح: منكملش ونخلي التوقيع يشتكي برسالة واضحة بدل ما اللوحة تقع.
                }
            }

            CopyPublicKeyNextToApp();
            return;
        }''')
open(p, 'w', encoding='utf-8').write(s)

subprocess.run(['git', 'add', '-A'], check=True)
subprocess.run(['git', 'commit', '-q', '-m', 'fix(license): the panel owns its ECDSA keypair and a stale key file never crashes it'], check=True)
subprocess.run(['git', 'push', 'https://github.com/topy19006/allam-erp.git', 'main'], check=True)
print('pushed')
