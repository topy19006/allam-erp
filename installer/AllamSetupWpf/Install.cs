using System.IO;
using System.Linq;
using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using Microsoft.Win32;

namespace AllamSetup;

static class Installer
{
    public const string AppName = "علام تكستايل";
    /// <summary>
    /// رقم الإصدار — من Directory.Build.props (مصدر واحد لكل الأسمبليات) عن طريق أسمبلية المثبّت.
    /// قبل كده كان مكتوب "1.0.0" هنا، فنافذة التثبيت كانت تقول 1.0.0 والبرنامج 2.0.1.
    /// </summary>
    public static string Version { get; } = ReadVersion();

    static string ReadVersion()
    {
        var asm = typeof(Installer).Assembly;
        var info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(info))
        {
            // SourceLink بيضيف "+<commit sha>" على نهاية الرقم — بنعرض الرقم بس.
            var plus = info.IndexOf('+');
            return plus > 0 ? info[..plus] : info;
        }
        return asm.GetName().Version?.ToString(3) ?? "0.0.0";
    }
    public const string Publisher = "علام تكستايل";
    public const string ExeName = "AllamErp.exe";
    public const string KeyName = "AllamTextileERP";
    public static readonly System.Collections.Generic.List<string> Warnings = new();
    public static int InstalledFileCount;
    public static bool FailShortcuts;
    public static bool SlowInstall;
    /// <summary>عدد ملفات البرنامج اللي اتأكد وجودها بعد التثبيت.</summary>

    public static void LogLine(string msg)
    {
        try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "allam-setup.log"), $"[{DateTime.Now:u}] {msg}\n"); } catch { }
    }

    public static void LogError(string where, Exception ex)
    {
        try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "allam-setup.log"), $"[{DateTime.Now:u}] {where}: {ex}\n"); } catch { }
    }

    public static string ProgramFilesDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Allam Textile ERP");

    /// <summary>مجلد المستخدم — الخطة البديلة لو صلاحية المدير مش متاحة.</summary>
    public static string UserDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Allam Textile ERP");

    /// <summary>اتسطب في مجلد المستخدم بدل Program Files؟</summary>
    public static bool PerUserMode { get; private set; }

    public static bool IsElevated
    {
        get
        {
            try
            {
                using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
                return new System.Security.Principal.WindowsPrincipal(identity)
                    .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }
    }

    /// <summary>
    /// بيعيد تشغيل المثبّت بصلاحية مدير (UAC). بيرجع true لو النسخة الجديدة بدأت،
    /// و false لو المستخدم رفض أو حصل خطأ — وساعتها المثبت بيكمّل في مجلد المستخدم.
    /// </summary>
    public static bool TryElevate(string[] args)
    {
        try
        {
            var forwarded = args.Where(a => a != "--elevated").ToList();
            forwarded.Add("--elevated");
            var psi = new ProcessStartInfo(Environment.ProcessPath ?? System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName)
            {
                UseShellExecute = true,
                Verb = "runas",
                Arguments = string.Join(" ", forwarded)
            };
            var p = Process.Start(psi);
            return p is not null;
        }
        catch (Exception ex)
        {
            LogError("elevate", ex);
            return false;
        }
    }

    /// <summary>هل نقدر نكتب في المجلد ده فعلاً؟ بنجرب كتابة ملف ومسحه، مش بنفترض.</summary>
    public static bool CanWrite(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            var probe = Path.Combine(dir, ".allam-write-test");
            File.WriteAllText(probe, "x");
            File.Delete(probe);
            return true;
        }
        catch { return false; }
    }

    /// <summary>المسار الافتراضي: Program Files لو نقدر نكتب فيه، وإلا مجلد المستخدم.</summary>
    public static string DefaultDir
    {
        get
        {
            if (CanWrite(ProgramFilesDir)) return ProgramFilesDir;
            PerUserMode = true;
            return UserDir;
        }
    }

    public static void Run(string target, bool desktop, bool startMenu, bool autoStart, Action<int, string> report, string? adminPassword = null)
    {
        report(2, "بيتم إيقاف أي نسخة شغالة من البرنامج");
        foreach (var p in Process.GetProcessesByName("AllamErp"))
        {
            try { p.Kill(true); p.WaitForExit(4000); } catch { }
        }

        Warnings.Clear();
        if (!CanWrite(target))
        {
            PerUserMode = true;
            target = UserDir;
            if (!CanWrite(target))
                throw new IOException("مفيش مكان نقدر نكتب فيه على الجهاز ده");
            Warnings.Add("اتعمل التثبيت في مجلد المستخدم لأن صلاحية المدير مش متاحة");
        }
        if (PerUserMode && !Warnings.Any(w => w.Contains("مجلد المستخدم")))
            Warnings.Add("اتعمل التثبيت في مجلد المستخدم لأن صلاحية المدير مش متاحة");
        Directory.CreateDirectory(target);
        int totalFiles = 0;
        report(6, "بيتم فك ملفات البرنامج");

        using var zipStream = Assembly.GetExecutingAssembly().GetManifestResourceStream("client.zip")
            ?? throw new InvalidOperationException("ملفات البرنامج مش موجودة جوه المثبّت");
        using var zip = new ZipArchive(zipStream, ZipArchiveMode.Read);
        foreach (var e in zip.Entries) if (!string.IsNullOrEmpty(e.Name)) totalFiles++;
        try
        {
            var free = new DriveInfo(Path.GetPathRoot(target)!).AvailableFreeSpace;
            if (free < 250L * 1024 * 1024)
                throw new IOException("المساحة على الجهاز مش كفاية");
        }
        catch (IOException) { throw; }
        catch (Exception ex) { LogError("disk space check", ex); }

        int done = 0;
        foreach (var entry in zip.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name)) continue;
            try
            {
                var dest = Path.Combine(target, entry.FullName);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                entry.ExtractToFile(dest, true);
            }
            catch (Exception ex)
            {
                LogError("extract " + entry.FullName, ex);
                throw new IOException("ملفات البرنامج ما اتعملتش. المكان ممكن يكون مقفول أو المساحة مش كفاية.");
            }
            done++;
            if (SlowInstall) System.Threading.Thread.Sleep(450);
            report(6 + (int)(62.0 * done / Math.Max(1, totalFiles)), $"بيتم فك ملفات البرنامج ({done} من {totalFiles})");
        }

        report(70, "بيتم التأكد من ملفات البرنامج");
        var missing = new List<string>();
        var manifest = new System.Text.StringBuilder();
        manifest.AppendLine("علام تكستايل " + Version + " — ملفات التثبيت");
        manifest.AppendLine("المجلد: " + target);
        manifest.AppendLine();
        foreach (var entry in zip.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name)) continue;
            var dest = Path.Combine(target, entry.FullName);
            var ok = File.Exists(dest) && new FileInfo(dest).Length == entry.Length;
            if (!ok) missing.Add(entry.FullName);
            manifest.AppendLine((ok ? "موجود  " : "ناقص  ") + entry.FullName + "  ·  " + entry.Length.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + " بايت");
        }
        InstalledFileCount = zip.Entries.Count(e => !string.IsNullOrEmpty(e.Name)) - missing.Count;
        try { File.WriteAllText(Path.Combine(target, "install-manifest.txt"), manifest.ToString(), System.Text.Encoding.UTF8); }
        catch (Exception ex) { LogError("write manifest", ex); }
        if (missing.Count > 0)
        {
            LogError("verify files", new IOException("missing or wrong size: " + string.Join(", ", missing)));
            Warnings.Add($"ملفات البرنامج ما اتأكدتش ({missing.Count} ملف ناقص). شغّل المثبّت تاني، ولو كررت ابعت ملف الدعم.");
        }

        // الأيقونة لازم تتكتب قبل الاختصارات: الاختصار بياخد مكان أيقونته من allam.ico
        // اللي في مجلد التثبيت، ولو الملف لسه مش موجود بيرجع لأيقونة الـexe.
        try
        {
            using var ico = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico");
            if (ico is not null)
                using (var fs = File.Create(Path.Combine(target, "allam.ico"))) ico.CopyTo(fs);
        }
        catch (Exception ex) { LogError("icon copy", ex); }

        report(72, "بيتم عمل الاختصارات");
        var exe = Path.Combine(target, ExeName);
        try
        {
            if (desktop)
            {
                var desk = DesktopDir;
                Directory.CreateDirectory(desk);
                var lnkPath = Path.Combine(desk, AppName + ".lnk");
                Shortcut(lnkPath, exe, target);
                if (!File.Exists(lnkPath)) throw new IOException("الاختصار ما اتعملش في " + desk);
            }
        }
        catch (Exception ex) { LogError("desktop shortcut", ex); Warnings.Add("اتعمل التثبيت، بس اختصار الديسكتوب ما اتعملش — تقدر تفتح البرنامج من مجلد التثبيت"); report(74, "بيتم عمل الاختصارات"); }
        try
        {
            if (startMenu)
            {
                var root = StartMenuDir;
                if (!string.IsNullOrEmpty(root)) Directory.CreateDirectory(root);
                var programs = Path.Combine(root, AppName);
                Directory.CreateDirectory(programs);
                var lnkPath = Path.Combine(programs, AppName + ".lnk");
                Shortcut(lnkPath, exe, target);
                if (!File.Exists(lnkPath)) throw new IOException("الاختصار ما اتعملش في " + programs);
            }
        }
        catch (Exception ex) { LogError("start menu shortcut", ex); Warnings.Add("اتعمل التثبيت، بس اختصار قائمة ابدأ ما اتعملش — تقدر تفتحه من الديسكتوب أو من مجلد التثبيت"); report(75, "بيتم عمل الاختصارات"); }
        try
        {
            using var run = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true);
            if (autoStart) run?.SetValue(KeyName, "\"" + exe + "\"");
            else run?.DeleteValue(KeyName, false);
        }
        catch (Exception ex) { LogError("autostart", ex); }

        report(84, "بيتم تسجيل البرنامج في إضافة أو إزالة البرامج");
        try { WriteUninstaller(target); }
        catch (Exception ex) { LogError("write uninstaller", ex); Warnings.Add("اتعمل التثبيت، بس ملف إلغاء التثبيت ما اتكتبش"); }
        Register(target);

        PrepareSharedDataFolder();

        report(100, "خلص التثبيت");
    }

    /// <summary>مجلد الديسكتوب الصح: ديسكتوب كل المستخدمين لو المثبّت شغال بصلاحية مدير.</summary>
    /// <summary>
    /// مجلد البيانات المشترك للجهاز كله (`%PROGRAMDATA%\AllamERP`): المثبّت اللي شغال
    /// بصلاحية مدير بيعمله ويدي صلاحية تعديل لمستخدمي الجهاز، فكل حسابات ويندوز بتشوف نفس
    /// القاعدة. من غير الخطوة دي كل حساب كان بياخد قاعدة فاضية في مجلده.
    /// لو التثبيت لكل-مستخدم (مفيش صلاحية مدير) بنسيبها — البرنامج هيلاقيها مش موجودة
    /// ويستخدم مجلد المستخدم مع تحذير.
    /// </summary>
    public static void PrepareSharedDataFolder()
    {
        if (!IsElevated)
        {
            Warnings.Add("التثبيت اتعمل من غير صلاحية مدير، فبيانات البرنامج هتبقى للحساب ده بس. "
                         + "شغّل المثبّت كمسؤول عشان كل حسابات الجهاز تشوف نفس البيانات.");
            return;
        }

        var shared = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AllamERP");
        try
        {
            var dir = Directory.CreateDirectory(shared);
            var security = dir.GetAccessControl();
            security.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(
                new System.Security.Principal.SecurityIdentifier(
                    System.Security.Principal.WellKnownSidType.BuiltinUsersSid, null),
                System.Security.AccessControl.FileSystemRights.Modify,
                System.Security.AccessControl.InheritanceFlags.ContainerInherit
                | System.Security.AccessControl.InheritanceFlags.ObjectInherit,
                System.Security.AccessControl.PropagationFlags.None,
                System.Security.AccessControl.AccessControlType.Allow));
            dir.SetAccessControl(security);
            LogLine("shared data folder ready: " + shared);
        }
        catch (Exception ex)
        {
            LogError("shared data folder", ex);
            Warnings.Add("مجلد البيانات المشترك ما اتظبطش — البرنامج هيستخدم مجلد المستخدم، "
                         + "وأي حساب ويندوز تاني هيلاقي بيانات منفصلة.");
        }
    }

    /// <summary>
    /// ملف أول تشغيل: كلمة سر قاعدة البيانات (المثبّت هو اللي بيولّدها) وكلمة سر المدير
    /// اللي المستخدم كتبها في الويزارد. البرنامج بيقراه أول تشغيل ويمسحه.
    /// المثبّت مش بيعمل القاعدة ولا بيفتح مفاتيح التشفير — بيسلّم كلمة السر للبرنامج بس.
    /// </summary>
    public static void WriteFirstRunSeed(string target, string? adminPassword)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(adminPassword)) return;

            const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789@#!";
            var buffer = new char[20];
            for (var i = 0; i < buffer.Length; i++)
                buffer[i] = alphabet[System.Security.Cryptography.RandomNumberGenerator.GetInt32(alphabet.Length)];
            var databasePassphrase = new string(buffer);

            var json = "{\"DatabasePassphrase\":\"" + databasePassphrase + "\",\"AdminPassword\":\"" +
                       adminPassword.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"}";
            System.IO.File.WriteAllText(System.IO.Path.Combine(target, "firstrun.json"), json);
            LogLine("firstrun seed written");
        }
        catch (Exception ex)
        {
            LogError("firstrun", ex);
            Warnings.Add("ملف أول تشغيل ماتكتبش — البرنامج هيسأل عن كلمة سر القاعدة وكلمة سر المدير أول مرة.");
        }
    }

    public static string DesktopDir
    {
        get
        {
            var common = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
            if (IsElevated && !string.IsNullOrEmpty(common)) return common;
            return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        }
    }

    /// <summary>جذر قائمة ابدأ: كل المستخدمين لو المثبّت شغال بصلاحية مدير.</summary>
    public static string StartMenuDir
    {
        get
        {
            var common = Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms);
            if (IsElevated && !string.IsNullOrEmpty(common)) return common;
            return Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        }
    }

    [System.Runtime.InteropServices.ComImport]
    [System.Runtime.InteropServices.Guid("00021401-0000-0000-C000-000000000046")]
    class ShellLinkCoClass { }

    [System.Runtime.InteropServices.ComImport]
    [System.Runtime.InteropServices.InterfaceType(System.Runtime.InteropServices.ComInterfaceType.InterfaceIsIUnknown)]
    [System.Runtime.InteropServices.Guid("000214F9-0000-0000-C000-000000000046")]
    interface IShellLinkW
    {
        void GetPath([System.Runtime.InteropServices.Out, System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] System.Text.StringBuilder pszFile, int cch, IntPtr pfd, uint fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([System.Runtime.InteropServices.Out, System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] System.Text.StringBuilder pszName, int cch);
        void SetDescription([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([System.Runtime.InteropServices.Out, System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] System.Text.StringBuilder pszDir, int cch);
        void SetWorkingDirectory([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([System.Runtime.InteropServices.Out, System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] System.Text.StringBuilder pszArgs, int cch);
        void SetArguments([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([System.Runtime.InteropServices.Out, System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] System.Text.StringBuilder pszIconPath, int cch, out int piIcon);
        void SetIconLocation([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
        void Resolve(IntPtr hwnd, uint fFlags);
        void SetPath([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] string pszFile);
    }

    [System.Runtime.InteropServices.ComImport]
    [System.Runtime.InteropServices.InterfaceType(System.Runtime.InteropServices.ComInterfaceType.InterfaceIsIUnknown)]
    [System.Runtime.InteropServices.Guid("0000010b-0000-0000-C000-000000000046")]
    interface IPersistFile
    {
        void GetClassID(out Guid pClassID);
        [System.Runtime.InteropServices.PreserveSig] int IsDirty();
        void Load([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
        void Save([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] string? pszFileName, [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)] bool fRemember);
        void SaveCompleted([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] string pszFileName);
        void GetCurFile([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] out string ppszFileName);
    }

    /// <summary>بيعمل اختصار .lnk بـIShellLink. بيرمي استثناء لو فشل عشان السبب يتكتب في اللوج.</summary>
    static void Shortcut(string path, string exe, string workdir)
    {
        if (FailShortcuts) throw new IOException("simulated shortcut failure");
        var clsid = new Guid("00021401-0000-0000-C000-000000000046");
        var type = Type.GetTypeFromCLSID(clsid, true)!;
        object? com = null;
        try
        {
            com = Activator.CreateInstance(type) ?? throw new InvalidOperationException("IShellLink مش متاح");
            var link = (IShellLinkW)com;
            link.SetPath(exe);
            link.SetWorkingDirectory(workdir);
            var ico = Path.Combine(workdir, "allam.ico");
            link.SetIconLocation(File.Exists(ico) ? ico : exe, 0);
            link.SetDescription(AppName);
            ((IPersistFile)com).Save(path, true);
            if (!File.Exists(path)) throw new IOException("ملف الاختصار ما اتكتبش");
        }
        finally
        {
            if (com is not null && System.Runtime.InteropServices.Marshal.IsComObject(com))
                System.Runtime.InteropServices.Marshal.ReleaseComObject(com);
        }
    }

    static void Register(string target)
    {
        RegistryKey? key;
        try
        {
            key = PerUserMode
                ? Registry.CurrentUser.CreateSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + KeyName, RegistryKeyPermissionCheck.ReadWriteSubTree)
                : Registry.LocalMachine.CreateSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + KeyName, RegistryKeyPermissionCheck.ReadWriteSubTree);
        }
        catch (Exception ex) { LogError("register uninstall key", ex); Warnings.Add("اتعمل التثبيت، بس البرنامج ما اتسجلش في إضافة أو إزالة البرامج"); return; }

        using var _ = key;
        if (key is null) { Warnings.Add("اتعمل التثبيت، بس البرنامج ما اتسجلش في إضافة أو إزالة البرامج"); return; }
        key.SetValue("DisplayName", AppName + "، نظام إدارة مصانع الملابس");
        key.SetValue("DisplayVersion", Version);
        key.SetValue("Publisher", Publisher);
        key.SetValue("InstallLocation", target);
        key.SetValue("DisplayIcon", Path.Combine(target, "allam.ico"));
        key.SetValue("UninstallString", "powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + Path.Combine(target, "uninstall.ps1") + "\"");
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        try { key.SetValue("EstimatedSize", (int)(new DirectoryInfo(target).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) / 1024), RegistryValueKind.DWord); } catch { }
    }

    static void WriteUninstaller(string target)
    {
        var script = """
param([switch]$Quiet, [string]$Target = '')
$ErrorActionPreference = 'SilentlyContinue'
$app = 'علام تكستايل'
$self = $MyInvocation.MyCommand.Path

if (-not $Target) {
  $Target = Split-Path -Parent $self
  if (-not $Quiet) {
    Add-Type -AssemblyName System.Windows.Forms
    $answer = [System.Windows.Forms.MessageBox]::Show(
      "هيتم إزالة $app من الجهاز.`nقاعدة البيانات وبياناتك هتفضل في مكانها.`n`nعايز تكمل؟",
      "إزالة $app", 'YesNo', 'Question')
    if ($answer -ne 'Yes') { exit }
  }
  $tmp = Join-Path $env:TEMP ('allam-uninstall-' + [Guid]::NewGuid().ToString('N') + '.ps1')
  Copy-Item $self $tmp -Force
  Start-Process powershell.exe -ArgumentList @('-NoProfile','-ExecutionPolicy','Bypass','-WindowStyle','Hidden','-File',('"' + $tmp + '"'),'-Quiet','-Target',('"' + $Target + '"')) -Wait
  exit
}

Get-Process AllamErp | Stop-Process -Force
foreach ($desk in @([Environment]::GetFolderPath('Desktop'), [Environment]::GetFolderPath('CommonDesktopDirectory'))) {
  Remove-Item (Join-Path $desk ($app + '.lnk')) -Force
}
foreach ($prog in @([Environment]::GetFolderPath('Programs'), [Environment]::GetFolderPath('CommonPrograms'))) {
  Remove-Item (Join-Path $prog $app) -Recurse -Force
}
Remove-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' 'AllamTextileERP' -Force
# المفتاح بيتكتب في HKCU لو التثبيت لكل-مستخدم، وفي HKLM لو مرفوع الصلاحيات —
# بنمسح من الاتنين، وإلا بيفضل إدخال ميت في «إضافة أو إزالة البرامج».
foreach ($root in @('HKCU:', 'HKLM:')) {
  Remove-Item "$root\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\AllamTextileERP" -Recurse -Force -ErrorAction SilentlyContinue
}
Start-Sleep -Milliseconds 400
Remove-Item $Target -Recurse -Force
Remove-Item $self -Force
""";
        File.WriteAllText(Path.Combine(target, "uninstall.ps1"), script, new System.Text.UTF8Encoding(true));
    }

    public static void Uninstall()
    {
        // Register() بيكتب في HKCU لما التثبيت لكل-مستخدم وفي HKLM لما المثبّت مرفوع —
        // فلازم نمسح من المكان اللي اتكتب فيه فعلًا، مش من HKLM على طول.
        foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            try
            {
                using var key = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", true);
                key?.DeleteSubKeyTree(KeyName, false);
            }
            catch (Exception ex) { LogError("uninstall key " + root.Name, ex); }
        }
    }
}
