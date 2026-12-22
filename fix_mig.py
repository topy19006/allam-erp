import subprocess, os
os.chdir('/home/sandbox/work/allam-erp')

p = '.github/workflows/ef-migrations.yml'
s = open(p, encoding='utf-8').read()
s = s.replace('''    inputs:
      name:
        description: "Migration name"
        required: true
        default: "InitialCreate"''', '''    inputs:
      name:
        description: "Migration name"
        required: true
        default: "InitialCreate"
      ref:
        description: "Branch to generate the migration on"
        required: false
        default: "main"''')
s = s.replace('''      - uses: actions/checkout@v4
''', '''      - uses: actions/checkout@v4
        with:
          ref: ${{ inputs.ref }}
''')
s = s.replace('''          git add -A
          git commit -m "migrations: ${{ inputs.name }}"
          git push origin HEAD:main''', '''          git add -A
          if (git status --porcelain) {
            git commit -m "migrations: ${{ inputs.name }}"
            git push origin HEAD:${{ inputs.ref }}
          } else {
            Write-Host "مفيش تغيير في الـmodel — مش محتاج migration"
          }''')
open(p, 'w', encoding='utf-8').write(s)

subprocess.run(['git', 'add', '-A'], check=True)
subprocess.run(['git', 'commit', '-q', '-m', 'ci(migrations): let the owner generate a migration on any branch'], check=True)
subprocess.run(['git', 'push', 'https://github.com/topy19006/allam-erp.git', 'main'], check=True)
print('pushed')
