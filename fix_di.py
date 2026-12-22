import subprocess, os, re
os.chdir('/home/sandbox/work/allam-erp')

p = 'src/AllamErp.Infrastructure/ServiceCollectionExtensions.cs'
s = open(p, encoding='utf-8').read()

# The desktop app has no DI scopes, so every scoped service became a root singleton sharing one DbContext.
# Transient gives every view model and service its own context, so two screens can load at the same time.
s = s.replace('''        services.AddDbContext<AppDbContext>(options =>
        {
            if (isSqlite) options.UseSqlite(connectionString);
            else options.UseSqlServer(connectionString);
        });''', '''        services.AddDbContext<AppDbContext>(options =>
        {
            if (isSqlite) options.UseSqlite(connectionString);
            else options.UseSqlServer(connectionString);
        }, ServiceLifetime.Transient);''')

s = s.replace('services.AddScoped<', 'services.AddTransient<')

open(p, 'w', encoding='utf-8').write(s)

subprocess.run(['git', 'add', '-A'], check=True)
subprocess.run(['git', 'commit', '-q', '-m', 'fix(di): give every screen its own DbContext so two loads never race on one context'], check=True)
subprocess.run(['git', 'push', 'https://github.com/topy19006/allam-erp.git', 'main'], check=True)
print('pushed')
