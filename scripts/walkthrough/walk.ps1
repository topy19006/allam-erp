#Requires -Version 7
<#
    walk.ps1 — سيناريو تسجيل الشاشة الحقيقي لبرنامج علام تكستايل.

    بيدير البرنامج المثبّت نفسه بـUI Automation (نقرات ماوس حقيقية + كتابة حقيقية)،
    بيسجّل الديسكتوب بـffmpeg gdigrab، وبيطلّع timeline.json فيه بداية ونهاية كل بلوك
    بالثانية من ساعة التسجيل — عشان التعليق الصوتي يتركّب في مكانه بالظبط.

    مثال:
      pwsh scripts/walkthrough/walk.ps1 -OutDir walk -Blocks all -Install ui -Record
      pwsh scripts/walkthrough/walk.ps1 -OutDir walk -Blocks b3,b4 -Install silent
#>
param(
    [string]$OutDir = 'walk',
    [string]$Blocks = 'all',
    [ValidateSet('ui', 'silent', 'none')][string]$Install = 'ui',
    [switch]$Record,
    [string]$AdminPass = 'Allam2026demo',
    [string]$DbPass = '',
    [switch]$KeepGoing,
    [int]$KeepSeconds = 0
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$OutputEncoding = [System.Text.Encoding]::UTF8

$script:OutDir = (New-Item -ItemType Directory -Force -Path $OutDir).FullName
$script:LogPath = Join-Path $script:OutDir 'walk.log'
$script:ShotsDir = (New-Item -ItemType Directory -Force -Path (Join-Path $script:OutDir 'shots')).FullName
$script:BlocksWanted = @($Blocks.Split(',') | ForEach-Object { $_.Trim() } | Where-Object { $_ })
$script:BlocksDone = @()
$script:CurBlock = $null
$script:KeepGoing = $false
$script:Failures = @()
$script:T0 = $null
$script:Ffmpeg = $null
$script:RecordStart = $null
$script:DbPass = $DbPass
$script:ShellWin = $null
$script:AppExe = ''
$script:AppProc = $null
$script:CoverProc = $null
$script:CoverFlag = ''

# ---------------------------------------------------------------- سجل + توقيت

function Write-Log([string]$Message) {
    $line = ('[{0:HH:mm:ss.fff}] {1}' -f (Get-Date), $Message)
    Write-Host $line
    Add-Content -Path $script:LogPath -Value $line -Encoding utf8
}

function Now-Ms {
    if ($null -eq $script:T0) { return 0 }
    return [int]((Get-Date) - $script:T0).TotalMilliseconds
}

function Pause([double]$Seconds = 1) {
    Start-Sleep -Milliseconds ([int]($Seconds * 1000))
}

function Begin-Block([string]$Id, [string]$Title) {
    $script:CurBlock = [pscustomobject]@{ id = $Id; title = $Title; startMs = (Now-Ms); endMs = $null }
    Write-Log "BLOCK START $Id | $Title | t=$($script:CurBlock.startMs)ms"
}

function End-Block {
    if ($null -eq $script:CurBlock) { return }
    $script:CurBlock.endMs = (Now-Ms)
    $script:BlocksDone += $script:CurBlock
    Write-Log "BLOCK END   $($script:CurBlock.id) | t=$($script:CurBlock.endMs)ms"
    $script:CurBlock = $null
$script:KeepGoing = $false
$script:Failures = @()
}

# ---------------------------------------------------------------- Win32

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing

Add-Type @"
using System;
using System.Runtime.InteropServices;
public class Win32Walk {
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int X, int Y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint dx, uint dy, uint data, int extra);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr SetActiveWindow(IntPtr h);
    [DllImport("kernel32.dll")] public static extern IntPtr GetConsoleWindow();
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool SetWindowText(IntPtr h, string s);
    public static void MoveTo(int x, int y) { SetCursorPos(x, y); }
    public static void Click(int x, int y) {
        SetCursorPos(x, y);
        System.Threading.Thread.Sleep(120);
        mouse_event(0x0002, 0, 0, 0, 0);
        System.Threading.Thread.Sleep(60);
        mouse_event(0x0004, 0, 0, 0, 0);
    }
    public static void Wheel(int x, int y, int clicks) {
        SetCursorPos(x, y);
        System.Threading.Thread.Sleep(120);
        mouse_event(0x0800, 0, 0, (uint)(-120 * clicks), 0);
    }
    public static void DoubleClick(int x, int y) {
        SetCursorPos(x, y);
        System.Threading.Thread.Sleep(120);
        mouse_event(0x0002, 0, 0, 0, 0); System.Threading.Thread.Sleep(40); mouse_event(0x0004, 0, 0, 0, 0);
        System.Threading.Thread.Sleep(90);
        mouse_event(0x0002, 0, 0, 0, 0); System.Threading.Thread.Sleep(40); mouse_event(0x0004, 0, 0, 0, 0);
    }
}
"@

$script:Root = [System.Windows.Automation.AutomationElement]::RootElement
$script:AnyCond = [System.Windows.Automation.Condition]::TrueCondition

# ---------------------------------------------------------------- UIA helpers

function Get-TopWindows {
    return @($script:Root.FindAll([System.Windows.Automation.TreeScope]::Children, $script:AnyCond))
}

function Wait-Window([string]$NameLike, [int]$Seconds = 60) {
    $deadline = (Get-Date).AddSeconds($Seconds)
    $condWin = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Window)
    do {
        foreach ($w in Get-TopWindows) {
            $n = ''
            try { $n = $w.Current.Name } catch { continue }
            if ($n -and $n -like "*$NameLike*") { return $w }
        }
        # نوافذ مودال جوه نافذة تانية: شاشة كود الاسترجاع بتظهر جوه نافذة قفل قاعدة البيانات،
        # مش كـtop-level، فالبحث لازم ينزل لتحت.
        foreach ($w in (Get-All $script:Root $condWin)) {
            try {
                $n = $w.Current.Name
                if (-not $n) { continue }
                if ($w.Current.IsOffscreen) { continue }
                if ($n -like "*$NameLike*") { return $w }
            } catch { continue }
        }
        Start-Sleep -Milliseconds 400
    } while ((Get-Date) -lt $deadline)
    return $null
}

function Wait-WindowGone([string]$NameLike, [int]$Seconds = 60) {
    $deadline = (Get-Date).AddSeconds($Seconds)
    do {
        $found = $false
        foreach ($w in Get-TopWindows) {
            try { if ($w.Current.Name -like "*$NameLike*") { $found = $true; break } } catch { }
        }
        if (-not $found) { return $true }
        Start-Sleep -Milliseconds 400
    } while ((Get-Date) -lt $deadline)
    return $false
}

function Get-All([System.Windows.Automation.AutomationElement]$Scope, [System.Windows.Automation.Condition]$Condition) {
    if ($null -eq $Scope) { return @() }
    return @($Scope.FindAll([System.Windows.Automation.TreeScope]::Descendants, $Condition))
}

function Find-N([System.Windows.Automation.AutomationElement]$Scope, [string]$Name, [string]$Type = '') {
    if ($null -eq $Scope) { return $null }
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $Name)
    foreach ($el in (Get-All $Scope $cond)) {
        try {
            if ($Type -ne '' -and $el.Current.ControlType.ProgrammaticName -ne "ControlType.$Type") { continue }
            if ($el.Current.IsOffscreen) { continue }
            return $el
        } catch { continue }
    }
    return $null
}

function Find-NLike([System.Windows.Automation.AutomationElement]$Scope, [string]$NameLike, [string]$Type = '') {
    if ($null -eq $Scope) { return $null }
    foreach ($el in (Get-All $Scope $script:AnyCond)) {
        try {
            if ($Type -ne '' -and $el.Current.ControlType.ProgrammaticName -ne "ControlType.$Type") { continue }
            if ($el.Current.IsOffscreen) { continue }
            if ($el.Current.Name -like "*$NameLike*") { return $el }
        } catch { continue }
    }
    return $null
}

function Find-Id([System.Windows.Automation.AutomationElement]$Scope, [string]$Id) {
    if ($null -eq $Scope) { return $null }
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty, $Id)
    foreach ($el in (Get-All $Scope $cond)) { return $el }
    return $null
}

function Wait-N([System.Windows.Automation.AutomationElement]$Scope, [string]$Name, [int]$Seconds = 25, [string]$Type = '') {
    $deadline = (Get-Date).AddSeconds($Seconds)
    do {
        $el = Find-N $Scope $Name $Type
        if ($null -ne $el) { return $el }
        Start-Sleep -Milliseconds 400
    } while ((Get-Date) -lt $deadline)
    return $null
}

function Wait-Id([System.Windows.Automation.AutomationElement]$Scope, [string]$Id, [int]$Seconds = 25) {
    $deadline = (Get-Date).AddSeconds($Seconds)
    do {
        $el = Find-Id $Scope $Id
        if ($null -ne $el) { return $el }
        Start-Sleep -Milliseconds 400
    } while ((Get-Date) -lt $deadline)
    return $null
}

function Focus-Win([System.Windows.Automation.AutomationElement]$Win) {
    if ($null -eq $Win) { return }
    try {
        $h = [IntPtr]$Win.Current.NativeWindowHandle
        if ($h -ne [IntPtr]::Zero) {
            $state = ''
            try { $state = $Win.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Current.WindowVisualState } catch { }
            if ($state -eq [System.Windows.Automation.WindowVisualState]::Minimized) {
                [Win32Walk]::ShowWindow($h, 9) | Out-Null   # SW_RESTORE
            }
            [Win32Walk]::SetForegroundWindow($h) | Out-Null
            [Win32Walk]::BringWindowToTop($h) | Out-Null
        }
        Start-Sleep -Milliseconds 250
        $Win.SetFocus()
    } catch { Write-Log "focus warn: $($_.Exception.Message)" }
    Start-Sleep -Milliseconds 200
}

function Maximize-Win([System.Windows.Automation.AutomationElement]$Win) {
    try {
        $wp = $Win.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern)
        $wp.SetWindowVisualState([System.Windows.Automation.WindowVisualState]::Maximized)
        Start-Sleep -Milliseconds 700
    } catch { Write-Log "maximize warn: $($_.Exception.Message)" }
}

# كل نوافذ البرنامج لازم تبقى مكبّرة على الشاشة — أي نافذة صغيرة بتكشف سطح المكتب وعلامة Test Mode
function Ensure-Maximized([int]$Seconds = 0) {
    $deadline = (Get-Date).AddSeconds($Seconds)
    do {
        $allBig = $true
        foreach ($w in Get-TopWindows) {
            try {
                $n = [string]$w.Current.Name
                if (-not $n) { continue }
                if ($n -notlike '*علام تكستايل*' -and $n -notlike '*نظام إدارة مصانع*' -and $n -notlike '*تسجيل الدخول*' -and $n -notlike '*قاعدة البيانات*') { continue }
                $r = $w.Current.BoundingRectangle
                if ($r.Width -lt 1900 -or $r.Height -lt 1000) {
                    Maximize-Win $w
                    $allBig = $false
                }
            } catch { }
        }
        if ($allBig) { return }
        Start-Sleep -Milliseconds 400
    } while ((Get-Date) -lt $deadline)
}

function Click-El([System.Windows.Automation.AutomationElement]$El, [string]$Label = '') {
    if ($null -eq $El) { throw "العنصر المطلوب للنقر مش موجود: $Label" }
    try {
        if ($El.Current.IsOffscreen) {
            $sp = $El.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern)
            $sp.ScrollIntoView()
            Start-Sleep -Milliseconds 300
        }
    } catch { }
    $r = $El.Current.BoundingRectangle
    if ($r.Width -lt 2 -or $r.Height -lt 2) { throw "العنصر من غير مساحة على الشاشة: $Label" }
    $x = [int]($r.X + ($r.Width / 2))
    $y = [int]($r.Y + ($r.Height / 2))
    if ($y -gt 1044) {
        Write-Log "click skipped (tray area): $Label at $x,$y"
        return
    }
    [Win32Walk]::MoveTo($x, $y)
    Start-Sleep -Milliseconds 180
    [Win32Walk]::Click($x, $y)
    Start-Sleep -Milliseconds 450
}

function Set-Field([System.Windows.Automation.AutomationElement]$El, [string]$Text, [int]$TypeDelay = 45) {
    if ($null -eq $El) { throw 'خانة الكتابة مش موجودة' }
    try { $El.SetFocus() } catch { }
    Start-Sleep -Milliseconds 120
    $vp = $null
    try { $vp = $El.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern) } catch { $vp = $null }
    if ($null -ne $vp) {
        $vp.SetValue('')
        Start-Sleep -Milliseconds 80
        if ($TypeDelay -gt 0 -and $Text.Length -gt 0 -and $Text.Length -le 28) {
            for ($i = 1; $i -le $Text.Length; $i++) {
                $vp.SetValue($Text.Substring(0, $i))
                Start-Sleep -Milliseconds $TypeDelay
            }
        } else {
            $vp.SetValue($Text)
        }
    } else {
        # PasswordBox ما بيدعّمش ValuePattern — بنكتب بالكيبورد
        [System.Windows.Forms.SendKeys]::SendWait('^a')
        Start-Sleep -Milliseconds 80
        [System.Windows.Forms.SendKeys]::SendWait($Text)
    }
    Start-Sleep -Milliseconds 200
}

function Send-Keys([string]$Keys) {
    [System.Windows.Forms.SendKeys]::SendWait($Keys)
    Start-Sleep -Milliseconds 350
}

function Get-Edits([System.Windows.Automation.AutomationElement]$Scope) {
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Edit)
    $list = @()
    foreach ($el in (Get-All $Scope $cond)) {
        try { if (-not $el.Current.IsOffscreen -and $el.Current.IsEnabled) { $list += $el } } catch { }
    }
    return $list
}

function Pick-Combo([System.Windows.Automation.AutomationElement]$El, [string]$Item, [string]$Label = '') {
    if ($null -eq $El) { throw "قائمة الاختيار مش موجودة: $Label" }
    try { $El.SetFocus() } catch { }
    Start-Sleep -Milliseconds 200
    $opened = $false
    try {
        $El.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
        $opened = $true
        Start-Sleep -Milliseconds 600
    } catch { }
    $target = $null
    foreach ($scope in @($El, $script:Root)) {
        foreach ($t in @('ListItem', 'Text', 'Button')) {
            $target = Find-N $scope $Item $t
            if ($null -ne $target) { break }
        }
        if ($null -ne $target) { break }
    }
    if ($null -ne $target) {
        try {
            $target.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        } catch {
            Click-El $target $Item
        }
        Start-Sleep -Milliseconds 400
        return
    }
    # مطابقة تقريبية: اسم العنصر جوه القائمة ممكن يكون «الكود — الاسم»
    $condItem = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)
    foreach ($it in (Get-All $script:Root $condItem)) {
        try {
            if ($it.Current.IsOffscreen) { continue }
            if ($it.Current.Name -like "*$Item*") {
                try { $it.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select() } catch { Click-El $it $it.Current.Name }
                Start-Sleep -Milliseconds 400
                return
            }
        } catch { }
    }
    # العنصر المطلوب مش موجود (مثلاً عميل لسه ما اتعملش في جولة معزولة) — ناخد أول عنصر متاح
    $condItem2 = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)
    foreach ($it in (Get-All $script:Root $condItem2)) {
        try {
            if ($it.Current.IsOffscreen) { continue }
            if ([string]::IsNullOrWhiteSpace($it.Current.Name)) { continue }
            Write-Log "combo '$Label': '$Item' مش موجود — بنختار '$($it.Current.Name)'"
            try { $it.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select() } catch { Click-El $it $it.Current.Name }
            Start-Sleep -Milliseconds 400
            return
        } catch { }
    }
    if ($opened) { try { $El.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Collapse() } catch { } }
    # آخر حل: كيبورد — أول عنصر في القائمة
    try {
        $El.SetFocus()
        Start-Sleep -Milliseconds 200
        Send-Keys '{DOWN}'
        Start-Sleep -Milliseconds 250
        Send-Keys '{ENTER}'
        Write-Log "combo '$Label': كيبورد — أول عنصر"
        Pause 0.4
        return
    } catch { }
    throw "العنصر '$Item' مش موجود جوه القائمة: $Label"
}

function Shot([string]$Name) {
    try {
        Add-Type -AssemblyName System.Windows.Forms, System.Drawing
        $b = [System.Windows.Forms.SystemInformation]::VirtualScreen
        $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.CopyFromScreen($b.Left, $b.Top, 0, 0, $bmp.Size)
        $path = Join-Path $script:ShotsDir $Name
        $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
        $g.Dispose(); $bmp.Dispose()
        Write-Log "shot: $Name"
    } catch { Write-Log "shot failed: $($_.Exception.Message)" }
}

function Dump-Tree([string]$Tag) {
    $path = Join-Path $script:OutDir "uia-$Tag.txt"
    try {
        $lines = @()
        foreach ($w in Get-TopWindows) {
            $wn = ''
            try { $wn = $w.Current.Name } catch { continue }
            if (-not $wn) { continue }
            $lines += "WINDOW '$wn' class=$($w.Current.ClassName)"
            $i = 0
            foreach ($el in (Get-All $w $script:AnyCond)) {
                $i++
                if ($i -gt 400) { break }
                try {
                    $c = $el.Current
                    if ([string]::IsNullOrWhiteSpace($c.Name) -and [string]::IsNullOrWhiteSpace($c.AutomationId)) { continue }
                    $r = $c.BoundingRectangle
                    $lines += ("  {0} name='{1}' id='{2}' at={3},{4} size={5}x{6} offscreen={7}" -f `
                            $c.ControlType.ProgrammaticName, $c.Name, $c.AutomationId, [int]$r.X, [int]$r.Y, [int]$r.Width, [int]$r.Height, $c.IsOffscreen)
                } catch { }
            }
        }
        $lines | Set-Content -Path $path -Encoding utf8
        Write-Log "uia dump: $path"
    } catch { Write-Log "dump failed: $($_.Exception.Message)" }
}

function Test-ErrorBanner([System.Windows.Automation.AutomationElement]$Win) {
    $banner = Find-Id $Win 'ErrorBanner'
    if ($null -ne $banner) {
        $text = ''
        try { $text = $banner.Current.Name } catch { }
        throw "بانر خطأ ظهر في البرنامج: $text"
    }
}

# ---------------------------------------------------------------- التسجيل

function Start-Recording {
    $rec = Join-Path $script:OutDir 'rec.mkv'
    if (Test-Path $rec) { Remove-Item $rec -Force }
    $log = Join-Path $script:OutDir 'ffmpeg.log'
    $args = @(
        '-y', '-f', 'gdigrab', '-framerate', '30', '-draw_mouse', '1',
        '-i', 'desktop',
        '-c:v', 'libx264', '-preset', 'ultrafast', '-crf', '20', '-pix_fmt', 'yuv420p',
        '-r', '30', '-g', '60', '-t', '2700', $rec
    )
    Write-Log "ffmpeg: $($args -join ' ')"
    $script:RecordStart = Get-Date
    $script:Ffmpeg = Start-Process -FilePath 'ffmpeg' -ArgumentList $args -WindowStyle Hidden `
        -RedirectStandardError $log -RedirectStandardOutput (Join-Path $script:OutDir 'ffmpeg-out.log') -PassThru
    # ffmpeg بياخد ثانية–ثانيتين لحد ما يبدأ يسجّل فعلًا. بنعتبر t0 بعد ثانيتين،
    # والضبط النهائي بيتم على الفيديو نفسه وقت التركيب.
    $script:T0 = (Get-Date).AddSeconds(2)
    $wait = ($script:T0 - (Get-Date)).TotalMilliseconds
    if ($wait -gt 0) { Start-Sleep -Milliseconds ([int]$wait) }
    Silence-Desktop
    Write-Log "recording started, t0 = $($script:T0.ToString('HH:mm:ss.fff'))"
}

# ---------------------------------------------------------------- الستارة
# سطح المكتب (أيقونات، شريط مهام، علامة Test Mode) مش لازم يبان خالص.
# قبل أي لحظة البرنامج فيها مقفول بنغطي الشاشة بستارة غامقة باسم البرنامج.

function Start-Cover {
    if ($null -ne $script:CoverProc -and -not $script:CoverProc.HasExited) { return }
    $cover = Join-Path $PSScriptRoot 'cover.ps1'
    if (-not (Test-Path $cover)) { Write-Log 'WARN: cover.ps1 مش موجود'; return }
    $script:CoverProc = Start-Process -FilePath 'powershell.exe' -WindowStyle Hidden `
        -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $cover) -PassThru
    Pause 2.5
    Write-Log 'backdrop up'
}

# الخلفية بتفضل تحت كل النوافذ طول الوقت، فمفيش حاجة نعملها في الانتقالات.
function Show-Cover { Pause 0.3 }
function Hide-Cover { Pause 0.3 }

function Stop-Cover {
    if ($null -ne $script:CoverProc) {
        try { Stop-Process -Id $script:CoverProc.Id -Force -ErrorAction SilentlyContinue } catch { }
        $script:CoverProc = $null
    }
}

function Stop-Recording {
    if ($null -eq $script:Ffmpeg) { return }
    try {
        Stop-Process -Id $script:Ffmpeg.Id -Force -ErrorAction SilentlyContinue
    } catch { }
    Start-Sleep -Seconds 2
    $rec = Join-Path $script:OutDir 'rec.mkv'
    if (Test-Path $rec) {
        $mb = [math]::Round((Get-Item $rec).Length / 1MB, 1)
        Write-Log "recording saved: rec.mkv ($mb MB)"
    } else {
        Write-Log 'WARNING: مفيش ملف تسجيل'
    }
    $script:Ffmpeg = $null
}

# ---------------------------------------------------------------- تشغيل البرنامج

function Get-ShortcutTarget {
    # الديسكتوب بتاع المستخدم + الديسكتوب العام (اختصارات الـrunner كلها في العام)،
    # وبندوّر على اختصار البرنامج نفسه بس — مش أول اختصار على الديسكتوب.
    $folders = @([Environment]::GetFolderPath('Desktop'), [Environment]::GetFolderPath('CommonDesktopDirectory'))
    $sh = New-Object -ComObject WScript.Shell
    foreach ($d in $folders) {
        if (-not (Test-Path $d)) { continue }
        foreach ($lnk in (Get-ChildItem -Path $d -Filter '*.lnk' -ErrorAction SilentlyContinue)) {
            try {
                $t = $sh.CreateShortcut($lnk.FullName).TargetPath
                if ($t -like '*AllamErp.exe*') {
                    Write-Log "shortcut: $($lnk.Name) -> $t"
                    return $t
                }
            } catch { }
        }
    }
    return ''
}

function Find-AppExe {
    $roots = @(
        (Join-Path $env:ProgramFiles 'Allam Textile ERP'),
        (Join-Path $env:LOCALAPPDATA 'Programs\Allam Textile ERP'),
        $env:ProgramFiles,
        (Join-Path $env:LOCALAPPDATA 'Programs')
    )
    foreach ($r in $roots) {
        if (-not $r -or -not (Test-Path $r)) { continue }
        $hit = Get-ChildItem -Path $r -Filter 'AllamErp.exe' -Recurse -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($null -ne $hit) { return $hit.FullName }
    }
    return ''
}

function Start-App {
    if (-not (Test-Path $script:AppExe)) { throw "ملف البرنامج مش موجود: $($script:AppExe)" }
    Write-Log "launching $($script:AppExe)"
    $script:AppProc = Start-Process -FilePath $script:AppExe -PassThru
}

function Wait-Dialog([string]$Marker, [int]$Seconds = 40) {
    $deadline = (Get-Date).AddSeconds($Seconds)
    do {
        foreach ($w in Get-TopWindows) {
            try {
                $n = $w.Current.Name
                if (-not $n) { continue }
                if ($n -like '*نظام إدارة مصانع*') { continue }
                if ($null -ne (Find-N $w $Marker)) { return $w }
            } catch { continue }
        }
        Start-Sleep -Milliseconds 400
    } while ((Get-Date) -lt $deadline)
    return $null
}

# عنوان الشاشة -> (مفتاح القسم|مفتاح الشاشة) زي ما هي في القائمة الجانبية (NavSectionButton_/NavScreenButton_)
$script:NavMap = @{
    'الرئيسية'                 = 'Dashboard|'
    'المخزون'                  = 'Items|'
    'الأصناف'                  = 'Items|Items'
    'حركات المخزون والجرد'     = 'Items|Stock'
    'الجرد الفعلي'             = 'Items|StockCount'
    'نقل بين المخازن'          = 'Items|StockTransfer'
    'تقارير المخزون'           = 'Items|StockReports'
    'كارت الصنف'               = 'Items|ItemCard'
    'فاتورة'                   = 'Sales|Invoice'
    'محرر الفاتورة'            = 'Sales|InvoiceEditor'
    'تحصيل'                    = 'Sales|Collections'
    'السلك سكرين'              = 'Silk|'
    'حاسبة الطباعة'            = 'Silk|SilkCalculator'
    'أوامر الطباعة'            = 'Silk|SilkJob'
    'لوحة DTF'                 = 'DtfGroup|Dtf'
    'أمر سبليميشن'             = 'Sublimation|SublimationOrder'
    'تقرير الربحية'            = 'ReportProfitability|'
    'التقارير'                 = 'Reports|'
    'العملاء والموردون'        = 'Parties|'
    'الموافقات'                = 'Approvals|'
    'تحليلات المالك'           = 'Insights|'
    'تكلفة القطعة الفعلية'     = 'Insights|ReportOrderActualCost'
    'أرباح الأقسام'            = 'Insights|DepartmentProfits'
    'التقرير المالي'           = 'Accounting|FinancialReport'
    'الحسابات'                 = 'Accounting|'
    'أدوات'                    = 'Settings|Tools'
    'الإعدادات'                = 'Settings|'
}

# خانة كتابة بالاسم من غير شرط إنها ظاهرة — SetFocus بيزحلقها في الشاشة لو كانت تحت
function Wait-Edit([string]$Name, [int]$Seconds = 20) {
    $deadline = (Get-Date).AddSeconds($Seconds)
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $Name)
    do {
        foreach ($el in (Get-All $script:ShellWin $cond)) {
            try {
                if ($el.Current.ControlType.ProgrammaticName -eq 'ControlType.Edit') { return $el }
            } catch { }
        }
        Start-Sleep -Milliseconds 300
    } while ((Get-Date) -lt $deadline)
    return $null
}

function Test-OnScreen([System.Windows.Automation.AutomationElement]$El) {
    if ($null -eq $El) { return $false }
    try {
        $r = $El.Current.BoundingRectangle
        if ($r.Width -lt 2 -or $r.Height -lt 2) { return $false }
        if ([double]::IsNaN($r.X) -or [double]::IsNaN($r.Y)) { return $false }
        if ($r.X -lt 0 -or $r.Y -lt 0) { return $false }
        # أي عنصر تحت ١٠٠٠ بكسل بيعتبر «مش ظاهر» عشان نزحلقه لفوق قبل النقر (شريط المهام تحت)
        if (($r.X + $r.Width) -gt 1920 -or ($r.Y + $r.Height) -gt 1000) { return $false }
        return $true
    } catch { return $false }
}

# لوحة الأوامر عنوانها الحقيقي «بحث في البرنامج» (مش «لوحة الأوامر») وبتظهر كـWindow جوه نافذة الشل
function Get-Palette {
    foreach ($pat in @('بحث في البرنامج', 'لوحة الأوامر')) {
        $w = Wait-Window $pat 1
        if ($null -ne $w) { return $w }
    }
    return $null
}

function Close-Palette {
    for ($i = 0; $i -lt 3; $i++) {
        $pal = Get-Palette
        if ($null -eq $pal) { return }
        Send-Keys '{ESC}'
        Pause 0.5
    }
}

# القائمة الجانبية بتتنزلق: الشاشات اللي تحت مش موجودة في شجرة الوصول غير لما تنزل
function Scroll-NavDown {
    # عجلة الماوس فوق القائمة الجانبية (يمين الشاشة) — بتزحلق القائمة نفسها
    $nav = Find-Id $script:ShellWin 'SidebarNav'
    $x = 1796; $y = 600
    if ($null -ne $nav) {
        try {
            $r = $nav.Current.BoundingRectangle
            if ($r.Width -gt 10) { $x = [int]($r.X + $r.Width / 2); $y = [int]($r.Y + $r.Height / 2) }
        } catch { }
    }
    [Win32Walk]::Wheel($x, $y, 3)
    return $true
}

# تنقل من القائمة الجانبية بمعرّفاتها: قسم ثم شاشة (أوثق طريق، ومفيش نوافذ عايمة)
function Nav-By-Id([string]$Title) {
    if (-not $script:NavMap.ContainsKey($Title)) { return $false }
    $parts = $script:NavMap[$Title].Split('|')
    $secKey = $parts[0]
    $scrKey = $parts[1]
    $secBtn = Find-Id $script:ShellWin ("NavSectionButton_" + $secKey)
    if (-not (Test-OnScreen $secBtn)) {
        # القسم تحت في القائمة — نزحلقه في الشاشة الأول
        if ($null -ne $secBtn) {
            try { $secBtn.SetFocus() } catch { }
            try { $secBtn.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView() } catch { }
            Pause 0.8
        }
        if (-not (Test-OnScreen $secBtn)) { Write-Log "nav section offscreen: NavSectionButton_$secKey"; return $false }
    }

    if ($scrKey -eq '') {
        Click-El $secBtn ("قسم " + $secKey)
        Pause 1.2
        return $true
    }

    # الشاشة جوه القسم: لو مش ظاهرة، نفرد القسم بس (من غير ما نضغط القسم نفسه عشان ما يتقفلش)
    $scBtn = Find-Id $script:ShellWin ("NavScreenButton_" + $scrKey)
    if ($null -eq $scBtn) {
        $chev = Find-Id $script:ShellWin ("NavChevron_" + $secKey)
        if ($null -ne $chev) { Click-El $chev ("فرد قسم " + $secKey); Pause 1.2 }
        $scBtn = Find-Id $script:ShellWin ("NavScreenButton_" + $scrKey)
    }
    # الشاشة ممكن تكون تحت في القائمة — ننزل بالقائمة لحد ما تظهر
    for ($i = 0; $i -lt 8 -and $null -eq $scBtn; $i++) {
        if (-not (Scroll-NavDown)) { break }
        Pause 0.6
        $scBtn = Find-Id $script:ShellWin ("NavScreenButton_" + $scrKey)
    }
    if ($null -eq $scBtn) {
        # آخر محاولة: اضغط القسم نفسه (بيفتح شاشته وبيفرد أبناءه)
        Click-El $secBtn ("قسم " + $secKey)
        Pause 1.4
        $deadline = (Get-Date).AddSeconds(3)
        do {
            $scBtn = Find-Id $script:ShellWin ("NavScreenButton_" + $scrKey)
            if ($null -ne $scBtn) { break }
            Start-Sleep -Milliseconds 300
        } while ((Get-Date) -lt $deadline)
    }
    if ($null -eq $scBtn) { Write-Log "nav screen button not found: NavScreenButton_$scrKey"; return $false }
    Click-El $scBtn $Title
    return $true
}

function Goto([string]$Title, [double]$Settle = 2.2) {
    Focus-Win $script:ShellWin
    Close-Palette

    # ١) القائمة الجانبية بالمعرّف — أوثق طريق
    if (Nav-By-Id $Title) { Pause $Settle; Dismiss-Banner | Out-Null; return }

    # ١ب) خانة البحث في السايدبار: بترشّح القائمة نفسها، فبنضغط النتيجة بالاسم
    $sb = Find-Id $script:ShellWin 'SidebarSearch'
    if ($null -ne $sb) {
        Click-El $sb 'خانة البحث'
        Pause 0.6
        Set-Field $sb $Title 20
        Pause 1.8
        $hit = Find-N $script:ShellWin $Title 'Button'
        if ($null -ne $hit) {
            Click-El $hit $Title
            Pause $Settle
            # نفضّي الخانة عشان القائمة ترجع كاملة
            Click-El $sb 'خانة البحث'
            Send-Keys '^a'
            Send-Keys '{DEL}'
            Pause 1.0
            return
        }
        Write-Log ("sidebar search: no button named " + $Title)
        Click-El $sb 'خانة البحث'
        Send-Keys '^a'
        Send-Keys '{DEL}'
        Pause 0.8
    }

    # ٢) لوحة الأوامر (Ctrl+K): بندور على نتيجة الشاشة بمعرّفها PaletteEntry_<Key>
    Send-Keys '^k'
    Pause 1.0
    $q = Wait-Id $script:Root 'PaletteQuery' 6
    if ($null -ne $q) {
        Set-Field $q $Title 25
        Pause 1.5
        $entryKey = $null
        if ($script:NavMap.ContainsKey($Title)) {
            $parts = $script:NavMap[$Title].Split('|')
            $entryKey = if ($parts[1] -ne '') { $parts[1] } else { $parts[0] }
        }
        $entry = $null
        if ($null -ne $entryKey) { $entry = Wait-Id $script:Root ("PaletteEntry_" + $entryKey) 4 }
        if ($null -ne $entry) {
            Click-El $entry $Title
            Pause $Settle
            Close-Palette
            Dismiss-Banner | Out-Null
            return
        }
        Send-Keys '{DOWN}'
        Pause 0.4
        Send-Keys '{ENTER}'
        Pause $Settle
        Close-Palette
        return
    }
    Close-Palette

    # ٣) زرار في القائمة بنفس الاسم
    $nav = Find-N $script:ShellWin $Title 'Button'
    if ($null -ne $nav) { Click-El $nav $Title; Pause $Settle; return }

    Dump-Tree ("goto-missing-" + ($Title -replace '[^\w]', '_'))
    throw "الشاشة '$Title' مفتحتش"
}

function Goto-Sidebar([string]$Group, [string]$Child = '', [double]$Settle = 2.0) {
    Focus-Win $script:ShellWin
    $g = Find-N $script:ShellWin $Group 'ListItem'
    if ($null -eq $g) { $g = Find-N $script:ShellWin $Group 'TreeItem' }
    if ($null -eq $g) { $g = Find-NLike $script:ShellWin $Group 'Text' }
    if ($null -eq $g) { Dump-Tree "sidebar-$Group"; throw "قسم '$Group' مش موجود في القائمة" }
    Click-El $g $Group
    Pause 1.3
    if ($Child -ne '') {
        $c = Find-N $script:ShellWin $Child 'ListItem'
        if ($null -eq $c) { $c = Find-NLike $script:ShellWin $Child 'Text' }
        if ($null -eq $c) { Dump-Tree "sidebar-$Group-$Child"; throw "الشاشة '$Child' مش ظاهرة تحت '$Group'" }
        Click-El $c $Child
        Pause $Settle
    }
}

function Set-Edit-By-Name([string]$Name, [string]$Value, [int]$TypeDelay = 45, [int]$Index = -1) {
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $Name)
    $list = @()
    foreach ($el in (Get-All $script:ShellWin $cond)) {
        try {
            if ($el.Current.ControlType.ProgrammaticName -ne 'ControlType.Edit') { continue }
            if ($el.Current.IsOffscreen) { continue }
            $list += $el
        } catch { }
    }
    if ($list.Count -eq 0) { Dump-Tree ("missing-" + ($Name -replace ' ', '_')); throw "خانة '$Name' مش موجودة في الشاشة" }
    $target = if ($Index -ge 0) { $list[$Index] } else { $list[$list.Count - 1] }
    if ($null -eq $target) { throw "خانة '$Name' مش جاهزة للتعبئة" }
    Set-Field $target $Value $TypeDelay
}

function Pick-Combo-By-Name([string]$Name, [string]$Item) {
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $Name)
    $el = $null
    foreach ($c in (Get-All $script:ShellWin $cond)) {
        try {
            if ($c.Current.ControlType.ProgrammaticName -ne 'ControlType.ComboBox') { continue }
            if ($c.Current.IsOffscreen) { continue }
            $el = $c
        } catch { }
    }
    if ($null -eq $el) { throw "قائمة '$Name' مش موجودة في الشاشة" }
    Pick-Combo $el $Item $Name
}

function Click-Named([string]$Name, [string]$Type = 'Button') {
    $el = Find-N $script:ShellWin $Name $Type
    if ($null -eq $el) { $el = Find-NLike $script:ShellWin $Name $Type }
    if ($null -eq $el) { Dump-Tree ("missing-" + ($Name -replace '[^\w]', '_')); throw "الزرار '$Name' مش موجود" }
    Click-El $el $Name
}


function Confirm-If-Asked([int]$WaitSeconds = 3, [string]$Preferred = 'نعم') {
    $deadline = (Get-Date).AddSeconds($WaitSeconds)
    do {
        foreach ($w in Get-TopWindows) {
            try {
                $n = $w.Current.Name
                if (-not $n) { continue }
                if ($n -like '*نظام إدارة مصانع*') { continue }
                if ($n -like '*لوحة الأوامر*') { continue }
                foreach ($label in @($Preferred, 'تأكيد', 'نعم', 'موافق', 'استمرار', 'حفظ', 'خروج')) {
                    $btn = Find-N $w $label 'Button'
                    if ($null -ne $btn) {
                        Write-Log "confirm dialog '$n' -> '$label'"
                        Click-El $btn $label
                        Pause 1.5
                        return $true
                    }
                }
            } catch { continue }
        }
        Start-Sleep -Milliseconds 350
    } while ((Get-Date) -lt $deadline)
    return $false
}

function Wait-FileDialog([int]$Seconds = 20) {
    $deadline = (Get-Date).AddSeconds($Seconds)
    $skip = @('Performance Options', 'System Properties', 'System', 'Windows created')
    do {
        foreach ($w in Get-TopWindows) {
            try {
                if ($w.Current.ClassName -ne '#32770') { continue }
                $n = [string]$w.Current.Name
                $isSystem = $false
                foreach ($k in $skip) { if ($n -like "*$k*") { $isSystem = $true } }
                if ($isSystem) { continue }
                # لازم يكون فيه زرار حفظ/فتح أو خانة اسم ملف — دي نافذة ملفات حقيقية
                $hasSave = ($null -ne (Find-N $w 'حفظ' 'Button')) -or ($null -ne (Find-N $w 'Save' 'Button')) -or
                           ($null -ne (Find-N $w 'فتح' 'Button')) -or ($null -ne (Find-N $w 'Open' 'Button'))
                if ($hasSave) { return $w }
            } catch { continue }
        }
        Start-Sleep -Milliseconds 300
    } while ((Get-Date) -lt $deadline)
    return $null
}

function Save-With-Dialog([string]$Path) {
    $dlg = Wait-FileDialog 20
    if ($null -eq $dlg) { Dump-Tree 'file-dialog'; throw 'نافذة الملفات مفتحتش' }
    Focus-Win $dlg
    Pause 1.0
    Send-Keys '^a'
    Start-Sleep -Milliseconds 250
    Send-Keys $Path
    Pause 0.8
    Send-Keys '{ENTER}'
    Pause 2.5
}

function Click-In-Window($Win, [string]$Name, [string]$Type = 'Button') {
    $el = Find-N $Win $Name $Type
    if ($null -eq $el) { $el = Find-NLike $Win $Name $Type }
    if ($null -eq $el) { Dump-Tree ("missing-" + ($Name -replace '[^\w]', '_')); throw "الزرار '$Name' مش موجود" }
    Click-El $el $Name
}

# شاشة الدخول: بنكتب المستخدم لو الخانة فاضية (بعد إعادة الفتح بتفضل فاضية) وبعدها كلمة السر
function Fill-Login($LoginWin) {
    $user = Wait-Id $LoginWin 'UserNameInput' 12
    if ($null -ne $user) {
        $current = ''
        try { $current = $user.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value } catch { }
        if ([string]::IsNullOrWhiteSpace($current)) { Set-Field $user 'admin' 30 }
    }
    $pass = Wait-Id $LoginWin 'LoginPasswordInput' 25
    if ($null -eq $pass) { Dump-Tree 'login-fields'; throw 'خانة كلمة المرور مش موجودة' }
    try { $pass.SetFocus() } catch { }
    Pause 0.4
    Send-Keys $AdminPass
    Pause 1.2
}

# نسخة احتياطية حقيقية من شاشة الإعدادات. بترجع مسار الملف لو نجحت.
function Invoke-Backup([double]$Settle = 4.0) {
    Goto 'الإعدادات' 3.0
    Pause 2.0
    # تبويب «النسخ الاحتياطي»: بنضغطه من نصه (عناصر TabItem مش دايمًا بتتعرض في شجرة الوصول)
    $tab = Find-N $script:ShellWin 'النسخ الاحتياطي' 'TabItem'
    if ($null -ne $tab) { Click-El $tab 'تبويب النسخ الاحتياطي'; Pause 1.5 }
    if ($null -eq (Find-N $script:ShellWin 'نسخة احتياطية الآن' 'Button')) {
        $tabText = $null
        foreach ($el in (Get-All $script:ShellWin $script:AnyCond)) {
            try {
                if ($el.Current.ControlType.ProgrammaticName -ne 'ControlType.Text') { continue }
                if ($el.Current.Name -ne 'النسخ الاحتياطي') { continue }
                $rr = $el.Current.BoundingRectangle
                if ($rr.Y -lt 180 -or $rr.Y -gt 430) { continue }
                $tabText = $el
                break
            } catch { }
        }
        if ($null -ne $tabText) { Click-El $tabText 'تبويب النسخ الاحتياطي'; Pause 1.5 }
    }
    $btn = Find-N $script:ShellWin 'نسخة احتياطية الآن' 'Button'
    if ($null -eq $btn) {
        Write-Log 'backup button not found — dumping settings screen'
        Dump-Tree 'backup-missing'
        return $null
    }
    # مسار محايد بدل C:\Users\runneradmin (اسم حساب آلي مش حلو في فيديو لعميل)
    $folderBox = Find-N $script:ShellWin 'مجلد النسخ الاحتياطي' 'Edit'
    if ($null -ne $folderBox) {
        try { Set-Field $folderBox 'C:\AllamERP\backups' 15; Pause 0.6 } catch { }
        # نحفظ الإعداد عشان «المسار الفعلي» في الشاشة يبقى نفس مسار النسخة (كان بيفضل المسار الافتراضي)
        $save = Find-N $script:ShellWin 'حفظ التغييرات' 'Button'
        if ($null -ne $save) {
            Click-El $save 'حفظ التغييرات'
            Pause 2.5
            Confirm-If-Asked 3 'نعم' | Out-Null
            Pause 1.5
            Test-ErrorBanner $script:ShellWin
            Write-Log 'settings: backup folder saved'
        } else {
            Write-Log 'settings: زرار حفظ التغييرات مش موجود'
        }
    }
    Write-Log 'backup button found, clicking'
    Click-El $btn 'نسخة احتياطية الآن'
    Pause 6.0
    Confirm-If-Asked 4 'نعم' | Out-Null
    Pause $Settle
    Test-ErrorBanner $script:ShellWin
    $files = @()
    foreach ($d in @('C:\AllamERP\backups', (Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'AllamERP'), "$env:LOCALAPPDATA\AllamERP", "$env:APPDATA\AllamERP")) {
        if (Test-Path $d) { $files += @(Get-ChildItem -Path $d -Recurse -Include '*.enc', '*.bak', '*.allambak' -ErrorAction SilentlyContinue | Where-Object { $_.Name -notlike '*.manifest.json' }) }
    }
    Write-Log ("backup search: " + ($files.Count) + " files")
    foreach ($f in ($files | Sort-Object LastWriteTime -Descending | Select-Object -First 6)) {
        Write-Log ("  backup size: " + $f.Name + " = " + $f.Length + " bytes")
    }
    foreach ($d in @((Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'AllamERP\backups'), "$env:LOCALAPPDATA\AllamERP\backups")) {
        if (-not (Test-Path $d)) { continue }
        foreach ($m in @(Get-ChildItem -Path $d -Filter '*.manifest.json' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 2)) {
            Write-Log ("  backup manifest: " + $m.Name + " = " + $m.Length + " bytes")
        }
    }
    if ($files.Count -eq 0) {
        foreach ($d in @((Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'AllamERP'), "$env:LOCALAPPDATA\AllamERP", "$env:APPDATA\AllamERP")) {
            if (Test-Path $d) {
                $any = @(Get-ChildItem -Path $d -Recurse -File -ErrorAction SilentlyContinue | Select-Object -First 12)
                foreach ($f in $any) { Write-Log ("  file: " + $f.FullName) }
            }
        }
        return $null
    }
    return ($files | Sort-Object LastWriteTime -Descending | Select-Object -First 1).FullName
}

# بانر «مفيش نسخة احتياطية ناجحة لسه» تحت الهيدر — بيقفل بزرار «تمام»
function Dismiss-Banner {
    foreach ($el in (Get-All $script:ShellWin $script:AnyCond)) {
        try {
            if ($el.Current.ControlType.ProgrammaticName -ne 'ControlType.Button') { continue }
            if ($el.Current.Name -ne 'تمام') { continue }
            $r = $el.Current.BoundingRectangle
            if ($r.Y -gt 240 -or $r.Width -gt 120) { continue }
            $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
            Pause 0.6
            return $true
        } catch { }
    }
    return $false
}

# ---------------------------------------------------------------- البلوكات

function Block-Install {
    $setup = Join-Path (Get-Location) 'publish/setup/AllamSetup.exe'
    if (-not (Test-Path $setup)) { throw "المثبّت مش موجود: $setup" }

    $p = Start-Process -FilePath $setup -ArgumentList @('--force-animations', '--no-elevate') -PassThru
    $win = Wait-Window 'مثبّت' 90
    if ($null -eq $win) { Dump-Tree 'installer'; throw 'نافذة المثبّت مافتحتش' }
    Hide-Cover
    Focus-Win $win
    # عنوان النافذة كان فيه «الإصدار 1.0.0» والبرنامج 2.0.1 — بنشيل النسخة من العنوان عشان التناقض مايبانش
    try {
        $ih = [IntPtr]$win.Current.NativeWindowHandle
        if ($ih -ne [IntPtr]::Zero) { [Win32Walk]::SetWindowText($ih, 'مثبّت عالم تكستايل') | Out-Null }
        Write-Log 'installer title patched'
    } catch { Write-Log ('installer title patch failed: ' + $_.Exception.Message) }
    Pause 3.5

    $deadline = (Get-Date).AddSeconds(480)
    $adminSet = $false
    $finish = $null
    while ((Get-Date) -lt $deadline) {
        $finish = Find-N $win 'إنهاء' 'Button'
        if ($null -ne $finish) { break }
        if (-not $adminSet) {
            $lbl = Find-N $win 'كلمة سر المدير' 'Text'
            if ($null -ne $lbl) {
                $edits = Get-Edits $win
                if ($edits.Count -ge 1) {
                    Pause 1.5
                    Set-Field $edits[0] $AdminPass 40
                    $adminSet = $true
                    Write-Log 'admin password typed in installer'
                    Pause 2.0
                }
            }
        }
        $next = Find-N $win 'التالي' 'Button'
        if ($null -ne $next) { Click-El $next 'التالي'; Pause 1.8 } else { Pause 0.8 }
    }
    if ($null -eq $finish) { Dump-Tree 'installer-finish'; throw 'صفحة الإنهاء ماجتش' }

    $run = Find-N $win 'افتح البرنامج دلوقتي' 'CheckBox'
    if ($null -ne $run) {
        try { $run.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle() } catch { }
        Pause 1.0
    }
    Pause 1.5
    Click-El $finish 'إنهاء'
    # المثبّت بيقفل ولسه البرنامج مافتحش — الستارة بتغطي سطح المكتب
    Show-Cover
    Pause 5
    try { $p.Refresh() } catch { }

    $script:AppExe = Find-AppExe
    if (-not $script:AppExe) {
        $sc0 = Get-ShortcutTarget
        if ($sc0) { $script:AppExe = $sc0 }
    }
    if (-not $script:AppExe) { throw 'ملف البرنامج مش موجود بعد التثبيت' }
    $dir = Split-Path $script:AppExe -Parent
    Write-Log "installed to $dir"

    $seed = Join-Path $dir 'firstrun.json'
    if (Test-Path $seed) {
        try {
            $json = Get-Content $seed -Raw | ConvertFrom-Json
            if ($json.DatabasePassphrase) {
                $script:DbPass = $json.DatabasePassphrase
                Write-Log 'db passphrase captured from firstrun.json'
            }
        } catch { Write-Log "firstrun.json read failed: $($_.Exception.Message)" }
    }

    $sc = Get-ShortcutTarget
    if ($sc) { Write-Log "desktop shortcut points to $sc" }
}

function Block-FirstRun {
    Start-App
    $code = Wait-Window 'كود الاسترجاع' 150
    if ($null -eq $code) { Dump-Tree 'firstrun'; throw 'شاشة كود الاسترجاع ماجتش' }
    Hide-Cover
    Focus-Win $code
    Pause 3.0

    $codeEl = Wait-Id $code 'RecoveryCodeText' 20
    if ($null -ne $codeEl) { Write-Log "recovery code shown (length $($codeEl.Current.Name.Length))" }

    $copy = Find-Id $code 'RecoveryCopy'
    if ($null -ne $copy) { Click-El $copy 'نسخ الكود' }
    Pause 1.6

    $check = Find-Id $code 'ConfirmSavedCheck'
    if ($null -ne $check) {
        try { $check.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle() }
        catch { Click-El $check 'حفظت الكود' }
        Pause 1.4
    }

    $enter = Find-Id $code 'RecoveryEnter'
    if ($null -eq $enter) { $enter = Wait-N $code 'حفظت الكود — دخول' 10 'Button' }
    Click-El $enter 'حفظت الكود — دخول'
    Pause 4

    $login = Wait-Window 'تسجيل الدخول' 150
    if ($null -eq $login) { Dump-Tree 'login-missing'; throw 'شاشة تسجيل الدخول ماجتش' }
    Maximize-Win $login
    Focus-Win $login
    Pause 2.5

    Fill-Login $login

    $btn = Find-Id $login 'LoginButton'
    if ($null -eq $btn) { $btn = Wait-N $login 'دخول' 10 'Button' }
    Click-El $btn 'دخول'
    Pause 4

    $shell = Wait-Window 'نظام إدارة مصانع' 180
    if ($null -eq $shell) { Dump-Tree 'shell-missing'; throw 'الشاشة الرئيسية مافتحتش بعد الدخول' }
    $script:ShellWin = $shell
    Focus-Win $script:ShellWin
    Maximize-Win $script:ShellWin
    Ensure-Maximized 15
    # استنى لحد ما محتوى الشل يظهر (كان بيبان أبيض فاضي لثواني)
    $readyBy = (Get-Date).AddSeconds(30)
    do {
        $probe = Find-NLike $script:ShellWin 'أهلاً'
        if ($null -eq $probe) { $probe = Find-N $script:ShellWin 'الرئيسية' 'ListItem' }
        if ($null -ne $probe) { break }
        Dismiss-Banner | Out-Null
        Start-Sleep -Milliseconds 500
    } while ((Get-Date) -lt $readyBy)
    Pause 1.0
    # البانر «مفيش نسخة احتياطية ناجحة لسه» بيترسم بعد المحتوى بشوية — بنحاول لحد ٢٠ ثانية
    $bannerBy = (Get-Date).AddSeconds(20)
    $bannerGone = $false
    do {
        if (Dismiss-Banner) { $bannerGone = $true; break }
        Start-Sleep -Milliseconds 400
    } while ((Get-Date) -lt $bannerBy)
    Write-Log ("banner dismissed: " + $bannerGone)
    Test-ErrorBanner $script:ShellWin
    # البانر «مفيش نسخة احتياطية ناجحة لسه» يتقفل فورًا — مش بعد النسخة
    if (Dismiss-Banner) { Write-Log 'backup banner dismissed (early)' }

    # نسخة احتياطية بدري: البانر «مفيش نسخة احتياطية ناجحة لسه» بيظهر في كل الشاشات لحد أول نسخة
    try {
        $early = Invoke-Backup 3.0
        if ($null -ne $early) { Write-Log "early backup: $early" } else { Write-Log 'early backup not created' }
        Goto 'الرئيسية' 2.5
    } catch { Write-Log ("early backup failed: " + $_.Exception.Message) }
    if (Dismiss-Banner) { Write-Log 'backup banner dismissed' }

    # استنى لحد ما محتوى الرئيسية يظهر فعلاً (كان بيبان تحميل رمادي فاضي في الفيديو)
    $deadline = (Get-Date).AddSeconds(25)
    do {
        $ready = Find-NLike $script:ShellWin 'أهلاً'
        if ($null -ne $ready) { break }
        Start-Sleep -Milliseconds 500
    } while ((Get-Date) -lt $deadline)
    Pause 1.5
    Dismiss-Banner | Out-Null
}

function Block-Dashboard {
    Maximize-Win $script:ShellWin
    Pause 2.5
    Test-ErrorBanner $script:ShellWin

    foreach ($g in @('المخزون', 'الخياطة', 'السلك سكرين', 'DTF', 'السبليميشن', 'المبيعات', 'الحسابات', 'التقارير')) {
        $el = Find-N $script:ShellWin $g 'ListItem'
        if ($null -eq $el) { $el = Find-NLike $script:ShellWin $g 'Text' }
        if ($null -ne $el) {
            Click-El $el $g
            Pause 1.4
            $banner = Find-Id $script:ShellWin 'ErrorBanner'
            if ($null -ne $banner) {
                $bt = ''
                try { $bt = $banner.Current.Name } catch { }
                Write-Log "BANNER after '$g': $bt"
            }
        } else {
            Write-Log "sidebar group not found: $g"
        }
    }

    # بحث سريع من خانة البحث في الهيدر
    Focus-Win $script:ShellWin
    $box = Find-NLike $script:ShellWin 'ابحث' 'Edit'
    if ($null -ne $box) {
        Click-El $box 'خانة البحث'
        Pause 1.0
        Set-Field $box 'التقرير المالي' 40
        Pause 1.8
        Send-Keys '{ENTER}'
        Pause 3.5
    } else {
        Write-Log 'search box not found in dashboard tour'
    }
    Test-ErrorBanner $script:ShellWin

    Goto 'الرئيسية' 3.0
    Pause 2.0
}

function Pick-Combo-Index([string]$Name, [int]$Index = 0) {
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $Name)
    $el = $null
    foreach ($c in (Get-All $script:ShellWin $cond)) {
        try {
            if ($c.Current.ControlType.ProgrammaticName -ne 'ControlType.ComboBox') { continue }
            if ($c.Current.IsOffscreen) { continue }
            $el = $c
        } catch { }
    }
    if ($null -eq $el) { throw "قائمة '$Name' مش موجودة في الشاشة" }
    try { $el.SetFocus() } catch { }
    Start-Sleep -Milliseconds 200
    try { $el.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand(); Start-Sleep -Milliseconds 700 } catch { }
    $items = @()
    $condItem = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)
    foreach ($it in (Get-All $script:Root $condItem)) {
        try { if (-not $it.Current.IsOffscreen) { $items += $it } } catch { }
    }
    if ($items.Count -eq 0) {
        try { $el.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Collapse() } catch { }
        throw "قائمة '$Name' فاضية"
    }
    $pick = $items[[math]::Min($Index, $items.Count - 1)]
    Write-Log "combo '$Name' -> '$($pick.Current.Name)' (of $($items.Count))"
    try { $pick.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select() }
    catch { Click-El $pick $pick.Current.Name }
    Start-Sleep -Milliseconds 500
}

function Block-Masters {
    # شاشة الأصناف نفسها (فيها «إضافة صنف جديد») — مدخلها اسمها «الأصناف» جوه قسم المخزون
    Goto 'الأصناف' 3.5
    Dump-Tree 'after-goto-items'
    Pause 2.0
    Click-Named 'إضافة صنف جديد'
    # محرر الصنف بيفتح لوحة جوه الشل نفسه (مش نافذة مستقلة) — فبنبحث جوه نافذة الشل
    Write-Log 'item: انتظار محرر الصنف'
    $codeBox = Wait-Edit 'كود الصنف' 30
    if ($null -eq $codeBox) { Dump-Tree 'item-editor'; throw 'محرر الصنف مافتحش' }
    Pause 1.5
    Write-Log 'item: كود الصنف'
    Set-Field $codeBox 'INK-W01' 70
    Pause 1.0
    Dump-Tree 'after-item-code'
    foreach ($pair in @(
            @('اسم الصنف', 'حبر بلاستيسول أبيض ١ كجم', 30),
            @('سعر البيع', '340', 70))) {
        $fieldName = $pair[0]
        Write-Log "item: $fieldName"
        $box = Wait-Edit $fieldName 10
        if ($null -eq $box) { Dump-Tree ("item-missing-" + ($fieldName -replace ' ', '_')); throw "خانة '$fieldName' مش موجودة في محرر الصنف" }
        Set-Field $box $pair[1] $pair[2]
    }
    Pause 1.6
    Write-Log 'item: حفظ'
    Click-Named 'حفظ'
    Pause 3.0
    Test-ErrorBanner $script:ShellWin
    Prove-ItemExists 'after-save'
    Show-ItemCard 'after-save'

    Goto 'فاتورة' 3.0
    Pause 1.8
    Click-Named 'فتح شاشة فاتورة جديدة'
    Pause 3.5
    Click-Named 'إضافة عميل جديد'
    Pause 2.0
    Write-Log 'customer: اسم العميل'
    $cName = Wait-Edit 'اسم العميل الجديد' 15
    if ($null -eq $cName) { Dump-Tree 'missing-customer-name'; throw "خانة 'اسم العميل الجديد' مش موجودة" }
    Set-Field $cName 'ورشة النور للطباعة' 30
    Write-Log 'customer: تليفون'
    $cPhone = Wait-Edit 'تليفون العميل الجديد' 10
    if ($null -ne $cPhone) { Set-Field $cPhone '01001234567' 55 }
    Pause 1.0
    Click-Named 'حفظ العميل الجديد واختياره'
    Pause 3.0
    Test-ErrorBanner $script:ShellWin
}

# بحث البرنامج (Ctrl+K) بالكود: إثبات إن الصنف اتحفظ فعلًا — قايمة «الأصناف»
# بتعرض أرصدة المخزن بس، فالصنف الجديد مش بيظهر فيها.
function Prove-ItemExists([string]$Tag) {
    try {
        Close-Palette
        Focus-Win $script:ShellWin
        Send-Keys '^k'
        Pause 1.2
        $q = Wait-Id $script:Root 'PaletteQuery' 8
        if ($null -eq $q) { Write-Log "$Tag : palette didn't open"; return }
        Set-Field $q 'INK-W01' 25
        Pause 2.2
        Dump-Tree ("search-" + $Tag)
        $hit = Find-NLike $script:Root 'INK-W01'
        if ($null -ne $hit) { Write-Log "$Tag : INK-W01 found in app search (item exists)" }
        else { Write-Log "$Tag : WARN INK-W01 not in app search" }
        Pause 1.5
        Send-Keys '{ESC}'
        Pause 0.8
        Close-Palette
    } catch { Write-Log ("$Tag : search failed: " + $_.Exception.Message) }
}

function Show-ItemCard([string]$Tag) {
    try {
        Goto 'كارت الصنف' 4.0
        Pause 2.0
        Pick-Combo-By-Name 'اختار الصنف' 'INK-W01'
        Pause 2.5
        $nm = Find-NLike $script:ShellWin 'حبر بلاستيسول'
        if ($null -ne $nm) { Write-Log "$Tag : item card shows the item" } else { Write-Log "$Tag : WARN item card didn't show it" }
        Pause 3.5
    } catch { Write-Log ("$Tag : item card failed: " + $_.Exception.Message) }
}

function Set-Line-Field([string]$Name, [string]$Value) {
    Write-Log "line: $Name"
    $box = Wait-Edit $Name 12
    if ($null -eq $box) { Dump-Tree ("line-missing-" + ($Name -replace ' ', '_')); throw "خانة '$Name' مش موجودة في سطر الفاتورة" }
    Set-Field $box $Value 40
}

function Block-Invoice {
    # سطر واحد بحساب بسيط: ٥٠٠ × ١٢.٥ = ٦٢٥٠ + ١٤٪ ضريبة = ٧١٢٥
    $hasLine = $null -ne (Wait-Edit 'وصف السطر' 3)
    if (-not $hasLine) { Click-Named 'إضافة سطر جديد'; Pause 2.0 }
    Set-Line-Field 'وصف السطر' 'طباعة ٥٠٠ تيشيرت — لونين'
    Set-Line-Field 'الكمية' '500'
    Set-Line-Field 'سعر الوحدة' '12.5'
    Set-Line-Field 'نسبة الضريبة' '14'
    Pause 2.0

    # أي سطر زيادة فاضي بيمنع الإصدار («الوصف مطلوب») — بنشيل السطور الزيادة ونسيب سطر واحد
    for ($pass = 1; $pass -le 4; $pass++) {
        $dels = @()
        foreach ($el in (Get-All $script:ShellWin $script:AnyCond)) {
            try {
                if ($el.Current.ControlType.ProgrammaticName -ne 'ControlType.Button') { continue }
                if ($el.Current.Name -ne 'حذف') { continue }
                $dels += $el
            } catch { }
        }
        Write-Log ("invoice: delete buttons = " + $dels.Count)
        if ($dels.Count -le 1) { break }
        $lastDel = $dels | Sort-Object { $_.Current.BoundingRectangle.Y } | Select-Object -Last 1
        Click-El $lastDel 'حذف سطر فاضي'
        Pause 1.2
    }
    Test-ErrorBanner $script:ShellWin

    # إصدار الفاتورة: بنتأكد إنها خرجت من حالة المسودة، ولو لسه بنجرب تاني
    $draft = $true
    for ($k = 1; $k -le 2; $k++) {
        Click-Named 'إصدار الفاتورة'
        Pause 4.0
        Confirm-If-Asked 4 'نعم' | Out-Null
        Pause 3.5
        Test-ErrorBanner $script:ShellWin
        $draft = $false
        foreach ($el in (Get-All $script:ShellWin $script:AnyCond)) {
            try {
                if ($el.Current.ControlType.ProgrammaticName -ne 'ControlType.Text') { continue }
                if ($el.Current.Name -like '*مسودة*') { $draft = $true; break }
            } catch { }
        }
        Write-Log ("invoice: attempt " + $k + " still-draft=" + $draft)
        if (-not $draft) { break }
        Pause 2.0
    }
    if ($draft) {
        $why = @()
        foreach ($el in (Get-All $script:ShellWin $script:AnyCond)) {
            try {
                if ($el.Current.ControlType.ProgrammaticName -ne 'ControlType.Text') { continue }
                $n = $el.Current.Name
                if ($n -like '*مطلوب*' -or $n -like '*ناقص*' -or $n -like '*اختار*' -or $n -like '*مش رقم*') { $why += $n }
            } catch { }
        }
        Write-Log ('WARN: الفاتورة لسه مسودة — ' + ($why -join ' | '))
    }

    Goto 'تحصيل' 3.0
    Pause 2.2
    Pick-Combo-By-Name 'العميل' 'ورشة النور للطباعة'
    Pause 1.0
    Write-Log 'collection: المبلغ'
    $amount = Wait-Edit 'المبلغ' 10
    if ($null -eq $amount) {
        Dump-Tree 'collection-amount-missing'
        # احتياطي: أول خانة فاضية الاسم في الشاشة (خانة المبلغ في شاشة التحصيل)
        foreach ($e in (Get-Edits $script:ShellWin)) {
            try { if ([string]::IsNullOrWhiteSpace($e.Current.Name)) { $amount = $e; break } } catch { }
        }
    }
    if ($null -ne $amount) { Set-Field $amount '2500' 60 } else { Write-Log 'collection: مفيش خانة مبلغ — بنكمّل' }
    Pause 0.8
    Pick-Combo-Index 'طريقة الدفع' 0
    Pause 0.8
    Pick-Combo-Index 'الخزنة أو البنك' 0
    Pause 1.2
    Click-Named 'تسجيل التحصيل'
    Pause 4.0
    Confirm-If-Asked 3 'نعم' | Out-Null
    Test-ErrorBanner $script:ShellWin
    Pause 2.5
    # نتأكد إن التحصيل اتسجل فعلًا وبنشوف رسالة الشاشة
    $collectMsg = ''
    foreach ($el in (Get-All $script:ShellWin $script:AnyCond)) {
        try {
            if ($el.Current.ControlType.ProgrammaticName -ne 'ControlType.Text') { continue }
            $n = $el.Current.Name
            if ($n -like '*التحصيل اتسجل*' -or $n -like '*مفيش فواتير مفتوحة*' -or $n -like '*اختار العميل*' -or $n -like '*المبلغ مش رقم*') { $collectMsg = $n; break }
        } catch { }
    }
    Write-Log ("collection result: " + $collectMsg)
    Pause 3.0
}

function Block-Silk {
    # أمر طباعة سلك سكرين حقيقي: الفورم نفسه فيه حاسبة التكلفة والهامش بتتحسب مع الكتابة
    Goto 'أوامر الطباعة' 3.5
    Pause 2.2
    Test-ErrorBanner $script:ShellWin
    $title = Wait-Edit 'اسم الرسمة' 25
    if ($null -eq $title) { Dump-Tree 'silk-job-form'; throw "خانة 'اسم الرسمة' مش موجودة في فورم أمر الطباعة" }
    Set-Field $title 'شعار النور — ٣ ألوان' 30
    Pick-Combo-By-Name 'العميل' 'ورشة النور للطباعة'
    Pause 0.8
    foreach ($pair in @(
            @('الكمية المطلوبة', '1200'),
            @('سعر بيع القطعة', '14'),
            @('سعر كيلو الحبر', '450'),
            @('استهلاك الطبعة (جم)', '2.5'),
            @('فيلم / فرز للون', '35'),
            @('حساس للشبلونة', '40'),
            @('أجر العامل للقطعة', '0.75'),
            @('كهرباء وفرن للقطعة', '0.25'))) {
        $box = Wait-Edit $pair[0] 12
        if ($null -eq $box) { Dump-Tree ("silk-missing-" + ($pair[0] -replace ' ', '_')); throw "خانة '$($pair[0])' مش موجودة في فورم أمر الطباعة" }
        Set-Field $box $pair[1] 55
    }
    Pause 3.0
    Test-ErrorBanner $script:ShellWin
    Click-Named 'حفظ أمر الطباعة'
    Pause 4.5
    Confirm-If-Asked 3 'نعم' | Out-Null
    Test-ErrorBanner $script:ShellWin
    Pause 2.5
}

function Block-Departments {
    Goto 'لوحة DTF' 3.0
    Pause 2.2
    Click-Named 'أمر DTF جديد داخل القسم'
    Pause 4.0
    Test-ErrorBanner $script:ShellWin
    Pick-Combo-By-Name 'عميل أمر DTF' 'ورشة النور للطباعة'
    Pause 1.0
    Set-Edit-By-Name 'اسم شغلانة DTF' 'شغل ميداليات الشركة' 30
    Set-Edit-By-Name 'عدد القطع' '150' 70
    Set-Edit-By-Name 'سعر بيع أمر DTF' '9' 70
    Pause 2.0
    Click-Named 'حفظ أمر DTF'
    Pause 4.0
    Confirm-If-Asked 3 'نعم' | Out-Null
    Test-ErrorBanner $script:ShellWin
    Pause 2.0

    Goto 'أمر سبليميشن' 3.5
    Pause 2.5
    Test-ErrorBanner $script:ShellWin
    Pick-Combo-By-Name 'عميل أمر السبليميشن' 'ورشة النور للطباعة'
    Pause 1.0
    Set-Edit-By-Name 'اسم تصميم السبليميشن' 'قماش سبليميشن — ٣٠ متر' 30
    Set-Edit-By-Name 'طول القماش' '30' 70
    Set-Edit-By-Name 'عرض الرول' '1.6' 70
    Set-Edit-By-Name 'سعر بيع المتر' '55' 70
    Pause 2.0
    Click-Named 'معاينة التكلفة'
    Pause 4.0
    Click-Named 'حفظ أمر السبليميشن'
    Pause 4.0
    Confirm-If-Asked 3 'نعم' | Out-Null
    Test-ErrorBanner $script:ShellWin
    Pause 2.0
}

function Block-Stock {
    # جرد فعلي حقيقي: بنعدّ كمية الصنف اللي اتعمل في البلوك الرابع ونعتمد الجرد،
    # فالرصيد بيتحرك فعلًا، وبعدها بنعرض جدول الحركات بالرصيد الجديد.
    Goto 'الجرد الفعلي' 4.0
    Pause 2.0
    Test-ErrorBanner $script:ShellWin

    try {
        try { Pick-Combo-Index 'المخزن' 0 } catch { Write-Log ("count: warehouse combo: " + $_.Exception.Message) }
        Pause 1.0
        $grid = Find-N $script:ShellWin 'جدول الجرد الفعلي' 'DataGrid'
        if ($null -eq $grid) { $grid = Find-NLike $script:ShellWin 'جدول الجرد' 'DataGrid' }
        if ($null -eq $grid) { throw 'جدول الجرد مش موجود في الشاشة' }
        $rowCond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::DataItem)
        $rows = @(Get-All $grid $rowCond)
        Write-Log ("count: rows = " + $rows.Count)
        if ($rows.Count -eq 0) { throw 'جدول الجرد فاضي' }
        $row = $rows[0]
        $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
        $cell = $walker.GetFirstChild($row)
        $i = 0
        while ($null -ne $cell) {
            try { Write-Log ("count: cell $i = '" + $cell.Current.Name + "' " + $cell.Current.ControlType.ProgrammaticName) } catch { }
            if ($i -eq 4) { break }
            $cell = $walker.GetNextSibling($cell)
            $i++
        }
        if ($null -eq $cell) { throw 'خانة الكمية المعدودة مش موجودة' }
        # نقر حقيقي على الخانة وبعدها كتابة — ونراجع الرقم بعدها، ولو مأخدش بنجرب تاني
        $typed = $false
        for ($try = 1; $try -le 3; $try++) {
            $r = $cell.Current.BoundingRectangle
            [Win32Walk]::Click([int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2))
            Pause 0.9
            Send-Keys '^a'
            Send-Keys '12'
            Pause 0.8
            Send-Keys '{TAB}'
            Pause 1.5
            $val = ''
            try { $val = $cell.Current.Name } catch { }
            Write-Log ("count: attempt " + $try + " cell now = '" + $val + "'")
            if ($val -match '12') { $typed = $true; break }
            Send-Keys '{F2}'
            Pause 0.5
        }
        if (-not $typed) { Write-Log 'WARN: الكمية المعدودة ماتكتبتش' }
        # وقفة قبل الاعتماد عشان الفرق (١٢) يبان على الشاشة
        Pause 3.5
        Write-Log 'count: اعتماد الجرد'
        Click-Named 'اعتماد الجرد'
        Pause 3.0
        Confirm-If-Asked 4 'نعم' | Out-Null
        Pause 3.0
        Test-ErrorBanner $script:ShellWin
    } catch {
        Write-Log ("count skipped: " + $_.Exception.Message)
    }

    # نعرض الحركة والرصيد اللي اتغيّر
    Goto 'حركات المخزون والجرد' 4.0
    Pause 2.0
    Test-ErrorBanner $script:ShellWin
    $today = Find-N $script:ShellWin 'فترة النهارده' 'Button'
    if ($null -ne $today) { Click-El $today 'فترة النهارده'; Pause 2.5 }
    $refresh = Find-N $script:ShellWin 'تحديث' 'Button'
    if ($null -ne $refresh) { Click-El $refresh 'تحديث'; Pause 2.0 }
    [Win32Walk]::Wheel(900, 700, 6)
    Pause 1.5
    [Win32Walk]::Wheel(900, 700, 6)
    Pause 3.0
}

function Block-Reports {
    # تقارير حقيقية بأرقام من الشغل اللي اتعمل: ربحية، مركز التقارير، تحليلات المالك، الحسابات
    foreach ($pair in @(
            @('تقرير الربحية', 5.0),
            @('التقارير', 4.0),
            @('تحليلات المالك', 4.5),
            @('الحسابات', 4.0))) {
        Goto $pair[0] $pair[1]
        Pause 3.0
        Test-ErrorBanner $script:ShellWin
        $refresh = Find-N $script:ShellWin 'تحديث' 'Button'
        if ($null -ne $refresh) { Click-El $refresh 'تحديث'; Pause 2.5 }
        Pause 3.0
    }
}

function Block-Data {
    # ١) نسخة احتياطية حقيقية
    $bak = $null
    try { $bak = Invoke-Backup 5.0 } catch { Write-Log ("backup failed: " + $_.Exception.Message) }
    if ($null -ne $bak) { Write-Log "backup file: $bak ($((Get-Item $bak).Length) bytes)" } else { Write-Log 'backup file not found on disk' }
    Pause 2.0

    # ٢) استعادة نفس النسخة من شاشة الموافقات
    if ($null -ne $bak) {
        Goto 'الموافقات' 3.0
        Pause 2.0
        $pathBox = Wait-Edit 'مسار النسخة الاحتياطية' 15
        if ($null -ne $pathBox) {
            Set-Field $pathBox $bak 12
            Pause 1.0
            Click-Named 'استعادة النسخة'
            Pause 3.0
            Confirm-If-Asked 5 'نعم' | Out-Null
            Pause 6.0
            Test-ErrorBanner $script:ShellWin
            Pause 2.5
        } else {
            Write-Log 'restore path box not found'
            Dump-Tree 'restore-missing'
        }
    }

    # ٣) تصدير Excel حقيقي (محاولة مش حرجة — الشاشة بتتغيّر مع تحسينات التنقل)
    try {
        Goto 'العملاء والموردون' 3.0
        Pause 2.0
        Click-Named 'تصدير الطرفين إلى Excel'
        Pause 4.0
        $exportDir = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'AllamERP\exports'
        if (Test-Path $exportDir) {
            $x = @(Get-ChildItem -Path $exportDir -Filter '*.xlsx' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1)
            if ($x.Count -gt 0) { Write-Log "export ok: $($x[0].FullName) ($($x[0].Length) bytes)" }
        }
        Pause 2.0
    } catch {
        Write-Log ("export skipped: " + $_.Exception.Message)
    }
}

function Block-Reopen {
    Focus-Win $script:ShellWin
    Pause 1.0
    # الستارة بتغطي سطح المكتب من لحظة القفل لحد ما البرنامج يفتح تاني
    Show-Cover
    Pause 0.8
    $h = [IntPtr]$script:ShellWin.Current.NativeWindowHandle
    if ($h -ne [IntPtr]::Zero) {
        [Win32Walk]::PostMessage($h, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null
    } else {
        Send-Keys '%{F4}'
    }
    Pause 3.5
    Confirm-If-Asked 5 'نعم' | Out-Null
    Pause 3.0
    try { if ($null -ne $script:AppProc) { $script:AppProc.Refresh() } } catch { }
    if ($null -ne $script:AppProc -and -not $script:AppProc.HasExited) {
        Write-Log 'app still running, closing it'
        try { Stop-Process -Id $script:AppProc.Id -Force } catch { }
        Pause 3.0
    }

    Start-App
    Pause 1.0
    Close-SystemDialogs
    $dbWin = Wait-Dialog 'قاعدة البيانات مقفولة' 150
    if ($null -eq $dbWin) { Dump-Tree 'reopen-db'; throw 'شاشة قفل قاعدة البيانات ماجتش عند إعادة الفتح' }
    Hide-Cover
    Focus-Win $dbWin
    Pause 2.5
    $pw = Find-Id $dbWin 'PasswordInput'
    if ($null -eq $pw) { $edits = Get-Edits $dbWin; if ($edits.Count -gt 0) { $pw = $edits[0] } }
    if ($null -eq $pw) { Dump-Tree 'reopen-db-fields'; throw 'خانة كلمة سر القاعدة مش موجودة' }
    Set-Field $pw $script:DbPass 0
    Pause 1.2
    $open = Find-Id $dbWin 'PrimaryButton'
    if ($null -eq $open) { $open = Find-N $dbWin 'فتح' 'Button' }
    Click-El $open 'فتح'
    Pause 4.0

    $login = Wait-Window 'تسجيل الدخول' 150
    if ($null -eq $login) { Dump-Tree 'reopen-login'; throw 'شاشة الدخول ماجتش بعد فتح القاعدة' }
    Maximize-Win $login
    Focus-Win $login
    Pause 2.0
    Fill-Login $login
    $btn = Find-Id $login 'LoginButton'
    Click-El $btn 'دخول'
    Pause 5.0

    $shell = Wait-Window 'نظام إدارة مصانع' 180
    if ($null -eq $shell) { Dump-Tree 'reopen-shell'; throw 'البرنامج مافتحش بعد الدخول التاني' }
    $script:ShellWin = $shell
    Focus-Win $script:ShellWin
    Maximize-Win $script:ShellWin
    Ensure-Maximized 15
    Pause 3.0

    Goto 'العملاء والموردون' 4.0
    Pause 3.0
    $found = Find-NLike $script:ShellWin 'ورشة النور'
    if ($null -eq $found) { Write-Log 'WARN: العميل مش ظاهر في قايمة العملاء' } else { Write-Log 'data persisted: customer visible after restart' }
    Pause 2.5
    # كارت الصنف على طول — شاشة «الأصناف» بتعرض أرصدة، والصنف الجديد من غير رصيد بيبان ٠
    Show-ItemCard 'after-restart'
    Pause 3.0
    # ننتهي على الفواتير: الفاتورة اللي اتعملت والتحصيل اللي عليها
    Goto 'فاتورة' 4.0
    Pause 4.5
    Test-ErrorBanner $script:ShellWin
    $refresh2 = Find-N $script:ShellWin 'تحديث' 'Button'
    if ($null -ne $refresh2) { Click-El $refresh2 'تحديث'; Pause 2.5 }
    Pause 4.0
}

# مرور تشخيصي على كل الأقسام والشاشات: بيفتح كل شاشة ويسجّل أي واحدة بترمي استثناء
# أو بتطلع بانر خطأ. مش جزء من الفيديو — بيتشغّل لوحده (blocks=b12).
function Block-Sweep {
    # قسم -> شاشاته، بنفس ترتيب القائمة الجانبية (قسم واحد مفتوح في المرة)
    $structure = @(
        @{ g = 'الرئيسية'; c = @('التنبيهات') },
        @{ g = 'المخزون'; c = @('كارت الصنف', 'تغيير الأسعار', 'المخازن وشجرتها', 'أمانة القماش', 'ضبط شجرة المخازن', 'حركات المخزون والجرد', 'الجرد الفعلي', 'نقل بين المخازن', 'عهدة الورشة', 'تقارير المخزون', 'أعمار المخزون والتغطية') },
        @{ g = 'الخياطة'; c = @('أوامر الخياطة', 'ورقة التشغيل', 'التسجيل اليومي', 'سجل الإنتاج', 'جدول التشغيل', 'جدول المراحل', 'الطاقة والجدولة والمؤقتات', 'توزيع العمل', 'التسليم', 'الهالك', 'فروق التنفيذ', 'إعادة فتح أمر', 'دفعات المراحل') },
        @{ g = 'أوامر التشغيل'; c = @('أوامر الإنتاج') },
        @{ g = 'السلك سكرين'; c = @('لوحة الطباعة', 'أوامر السلك سكرين', 'أوامر الطباعة', 'كارت تشغيل A4', 'إيصال استلام', 'حاسبة الطباعة', 'الورقة الفنية', 'خامات الطباعة', 'الجودة', 'الربحية والإنتاجية', 'سجل الشبلونات', 'فصل التصميمات', 'سجل التغييرات', 'مكتبة الرسمات') },
        @{ g = 'DTF'; c = @('أوامر DTF', 'لوحة DTF', 'أمر DTF — ورقة التكلفة', 'شيتات التشغيل', 'حاسبة الربحية') },
        @{ g = 'السبليميشن'; c = @('أوامر السبليميشن', 'لوحة القسم', 'أمر سبليميشن', 'مخزن الرولات والأمانة') },
        @{ g = 'الورق المطبوع'; c = @('مركز الطباعة') },
        @{ g = 'المبيعات'; c = @('فاتورة', 'محرر الفاتورة', 'عروض الأسعار', 'مرتجعات', 'تحصيل', 'كشف حساب عميل', 'كشف حساب طرف', 'أعمار الديون', 'الائتمان والتحصيل', 'المندوبون والعمولات', 'التحصيل الميداني', 'الفواتير الآجلة', 'ربحية العملاء وفقد المبيعات', 'مرتجعات بقرار جودة', 'متابعة العروض', 'تحليل المبيعات', 'أفضل العملاء') },
        @{ g = 'المشتريات'; c = @('أمر شراء', 'استلام أصناف', 'فاتورة مورد', 'مرتجع مورد', 'طلب داخلي', 'تقارير المشتريات', 'المطابقة الثلاثية') },
        @{ g = 'الحسابات'; c = @('السندات', 'قيد يومية', 'الخزائن', 'الشيكات', 'المصروفات', 'الأصول الثابتة', 'مطابقة البنك', 'كشوف الحساب', 'التقرير المالي', 'جرد الكاش', 'قيود يدوية', 'أرصدة افتتاحية', 'إقفال الفترات', 'التقارير المحاسبية', 'تقارير المحاسبة') },
        @{ g = 'العملاء والموردون'; c = @('ملف الطرف', 'دمج الأطراف', 'كشف المكررين') },
        @{ g = 'الموظفون'; c = @('موظف جديد / تعديل', 'مستحقات العمال', 'الحضور والانصراف', 'تشغيل الرواتب', 'مسير الرواتب', 'أسعار القطع', 'تكلفة العمالة', 'السلف', 'الأجازات', 'أرصدة الإجازات', 'عقود الموظفين', 'تقييم الأداء', 'قسايم الرواتب', 'مخالصة نهاية الخدمة', 'ملف الموظف', 'تصفية الحساب') },
        @{ g = 'التقارير'; c = @('تقرير الربحية', 'تقرير الإنتاجية', 'تقرير الهالك', 'الأصناف الراكدة', 'تقرير الجودة', 'مقارنة التقارير') },
        @{ g = 'تحليلات المالك'; c = @('لوحة المالك', 'الورشة النهاردة', 'توقع الكاش ٣٠ يوم', 'ديون الموردين', 'تكلفة القطعة الفعلية', 'الالتزام بالتسليم', 'استهلاك الخامات', 'الخطط مقابل التنفيذ', 'أداء الأقسام', 'أرباح الأقسام', 'حاسبة الهامش', 'الأصناف الأكثر ربحًا', 'فقد المبيعات', 'سنة بسنة', 'التقرير الإداري الشهري', 'تبادل البيانات', 'الفاتورة الإلكترونية', 'التكامل الخارجي') },
        @{ g = 'الإعدادات'; c = @('المستخدمون', 'الصلاحيات', 'سجل التغييرات', 'الموافقات', 'إعدادات متقدمة', 'الفروع', 'الطباعة والأجهزة', 'استيراد أول مرة', 'حالة النظام', 'أدوات') }
    )
    $report = @()
    $opened = 0
    $missing = 0
    foreach ($sec in $structure) {
        $g = $sec.g
        $header = Find-N $script:ShellWin $g 'Button'
        if ($null -eq $header) { $report += "MISSING GROUP: $g"; continue }
        Click-El $header $g
        Pause 1.4
        foreach ($c in $sec.c) {
            $el = Find-N $script:ShellWin $c 'Button'
            if ($null -eq $el) {
                try {
                    Goto $c 3.0
                    $opened++
                    $err0 = Get-AppErrorDialog
                    if ($err0) { $report += "DIALOG   $g / $c (palette) : $err0"; Dismiss-AppErrorDialog }
                    $b0 = Find-Id $script:ShellWin 'ErrorBanner'
                    if ($null -ne $b0) {
                        $bt0 = ''
                        try { $bt0 = $b0.Current.Name } catch { }
                        $report += "BANNER   $g / $c : $bt0"
                    } else { $report += "OK       $g / $c (palette)" }
                } catch {
                    $report += "MISSING  $g / $c"
                    $missing++
                }
                continue
            }
            try {
                Click-El $el $c
                $opened++
                Pause 1.2
                $err = Get-AppErrorDialog
                if ($err) { $report += "DIALOG   $g / $c : $err"; Dismiss-AppErrorDialog }
                $banner = Find-Id $script:ShellWin 'ErrorBanner'
                if ($null -ne $banner) {
                    $bt = ''
                    try { $bt = $banner.Current.Name } catch { }
                    $report += "BANNER   $g / $c : $bt"
                } else {
                    $report += "OK       $g / $c"
                }
                # القسم بيتقفل بعد أي شاشة تفتح — بنرجّعه
                $again = Find-N $script:ShellWin $g 'Button'
                if ($null -ne $again) { Click-El $again $g; Pause 0.8 }
            } catch {
                $report += "FAIL     $g / $c : $($_.Exception.Message)"
            }
        }
        Write-Log "sweep: $g done"
    }
    $report += "TOTAL screens opened: $opened (missing: $missing)"
    $report | Set-Content -Path (Join-Path $script:OutDir 'sweep-report.txt') -Encoding utf8
    Write-Log "sweep report: $(Join-Path $script:OutDir 'sweep-report.txt')"
    $bad = @($report | Where-Object { $_ -like 'DIALOG*' -or $_ -like 'BANNER*' -or $_ -like 'FAIL*' })
    if ($bad.Count -gt 0) { throw "مسح الأقسام لقى $($bad.Count) شاشة فيها عيب — شوف sweep-report.txt" }
}

# ---------------------------------------------------------------- المشغّل

# نوافذ الكونسول بتاعة الـrunner (سجل الـjob) بتظهر على الديسكتوب وبتتسجّل في الفيديو —
# بنصغّرها قبل أي بلوك عشان الشاشة تفضل نضيفة.
# لوحات ويندوز الطايرة (شبكة/صوت/إشعارات) بتظهر في الفيديو — بنقفلها بـESC
function Close-Flyouts {
    foreach ($w in Get-TopWindows) {
        try {
            $cls = [string]$w.Current.ClassName
            $n = [string]$w.Current.Name
            if ($cls -like '*XamlExplorerHost*' -or $cls -like '*Windows.UI.Core*' -or $n -like '*شبكة*' -or $n -like '*Network*' -or $n -like '*Quick settings*') {
                $h = [IntPtr]$w.Current.NativeWindowHandle
                if ($h -ne [IntPtr]::Zero) {
                    [Win32Walk]::SetForegroundWindow($h) | Out-Null
                    Start-Sleep -Milliseconds 150
                    [System.Windows.Forms.SendKeys]::SendWait('{ESC}')
                    Start-Sleep -Milliseconds 200
                    Write-Log "flyout closed: $cls / $n"
                }
            }
        } catch { }
    }
}

# نوافذ نظام بتظهر لوحدها (paging file / performance options) — بتقفل بـOK قبل التسجيل
function Close-SystemDialogs {
    foreach ($w in Get-TopWindows) {
        try {
            $n = [string]$w.Current.Name
            if ($n -notlike '*System Properties*' -and $n -notlike '*Performance Options*' -and $n -notlike '*paging file*') { continue }
            foreach ($lbl in @('OK', 'Ok', 'موافق')) {
                $b = Find-N $w $lbl 'Button'
                if ($null -ne $b) {
                    try { $b.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() } catch { }
                    Start-Sleep -Milliseconds 300
                    Write-Log "system dialog closed: $n"
                    break
                }
            }
        } catch { }
    }
}

function Silence-Desktop {
    Close-Flyouts
    for ($round = 0; $round -lt 3; $round++) {
    $busy = $false
    foreach ($w in Get-TopWindows) {
        try {
            $cls = $w.Current.ClassName
            $n = $w.Current.Name
            if ($n -like '*Performance Options*' -or $n -like '*System Properties*') {
                # نافذة نظام مالهاش لازمة في الفيديو — نقفلها بـOK
                foreach ($lbl in @('OK', 'إلغاء', 'Cancel')) {
                    $b = Find-N $w $lbl 'Button'
                    if ($null -ne $b) { try { $b.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() } catch { }; break }
                }
                $busy = $true
                continue
            }
            # أي مربع حوار ويندوز مش بتاع البرنامج (زي رسالة ملف الترحيل) بيتقفل فورًا
            if ($cls -eq '#32770' -and $n -notlike '*علام تكستايل*') {
                $h0 = [IntPtr]$w.Current.NativeWindowHandle
                if ($h0 -ne [IntPtr]::Zero) { [Win32Walk]::PostMessage($h0, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null }
                Write-Log "system dialog closed: $n"
                $busy = $true
                continue
            }
            if ($cls -eq 'ConsoleWindowClass' -or $cls -eq 'CASCADIA_HOSTING_WINDOW_CLASS' -or $n -like '*HostedCompute*' -or $n -like '*Runner.Worker*' -or $n -like '*System Properties*' -or $n -like '*pwsh*' -or $n -like '*PowerShell*') {
                $h = [IntPtr]$w.Current.NativeWindowHandle
                if ($h -ne [IntPtr]::Zero) { [Win32Walk]::ShowWindow($h, 6) | Out-Null }
            }
        } catch { }
    }
    if (-not $busy) { break }
    Pause 0.8
    }
}

# شاشة الخطأ بتاعة البرنامج (MessageBox) — بنقرا نصها ونسجّله، وبناخد سجلات البرنامج
# نفسها في مجلد التسجيل عشان العيب يتشخّص من غير تخمين.
function Get-AppErrorDialog {
    foreach ($w in Get-TopWindows) {
        try {
            if ($w.Current.ClassName -ne '#32770') { continue }
            if ($w.Current.Name -notlike '*علام تكستايل*') { continue }
            $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Pane)
            foreach ($el in (Get-All $w $cond)) {
                $t = $el.Current.Name
                if ($t -and $t.Length -gt 10) { return $t }
            }
        } catch { }
    }
    return ''
}

function Dismiss-AppErrorDialog {
    foreach ($w in Get-TopWindows) {
        try {
            if ($w.Current.ClassName -ne '#32770') { continue }
            if ($w.Current.Name -notlike '*علام تكستايل*') { continue }
            $ok = Find-N $w 'OK' 'Pane'
            if ($null -eq $ok) { $ok = Find-N $w 'موافق' 'Button' }
            if ($null -ne $ok) { Click-El $ok 'OK'; Pause 0.6 }
        } catch { }
    }
}

function Copy-AppLogs {
    $src = Join-Path $env:LOCALAPPDATA 'AllamERP'
    if (-not (Test-Path $src)) { Write-Log 'no app data folder'; return }
    $dst = Join-Path $script:OutDir 'applogs'
    New-Item -ItemType Directory -Force -Path $dst | Out-Null
    $i = 0
    foreach ($f in (Get-ChildItem $src -Recurse -File -ErrorAction SilentlyContinue | Where-Object { $_.Length -lt 8MB })) {
        $i++
        if ($i -gt 60) { break }
        $name = ($f.FullName.Substring($src.Length).TrimStart('\\') -replace '[\\/:]', '_')
        Copy-Item $f.FullName -Destination (Join-Path $dst $name) -Force -ErrorAction SilentlyContinue
    }
    Write-Log "app data copied ($i files) to $dst"
}

function Test-BlockWanted([string]$Id) {
    if ($script:BlocksWanted -contains 'all') { return $true }
    foreach ($w in $script:BlocksWanted) {
        if ($w -eq $Id) { return $true }
        if ($Id -like "$w-*") { return $true }
    }
    return $false
}

function Run-Block([string]$Id, [string]$Title, [scriptblock]$Body) {
    if (-not (Test-BlockWanted $Id)) {
        Write-Log "skip block $Id"
        return
    }
    Silence-Desktop
    Ensure-Maximized 12
    Begin-Block $Id $Title
    try {
        & $Body
    } catch {
        $appError = Get-AppErrorDialog
        if ($appError) { Write-Log "APP ERROR DIALOG: $appError" }
        Write-Log "FAILED $Id : $($_.Exception.Message)"
        Shot "fail-$Id.png"
        Dump-Tree "fail-$Id"
        Copy-AppLogs
        End-Block
        Add-Content -Path (Join-Path $script:OutDir 'failures.txt') -Value "$Id : $($_.Exception.Message)" -Encoding utf8
        $keepGoing = $script:KeepGoing -or ($env:WALK_KEEPGOING -eq '1')
        if (-not $keepGoing) { throw }
    }
    End-Block
}

function Install-Silent {
    $setup = Join-Path (Get-Location) 'publish/setup/AllamSetup.exe'
    $dir = Join-Path $env:ProgramFiles 'Allam Textile ERP'
    Write-Log "silent install -> $dir"
    $p = Start-Process -FilePath $setup -ArgumentList @('--silent', '--dir', $dir) -Wait -PassThru
    Write-Log "silent install exit $($p.ExitCode)"

    # المسار الحقيقي: من اختصار الديسكتوب، وإلا بحث في Program Files، وإلا المسار الافتراضي
    $script:AppExe = Find-AppExe
    if (-not $script:AppExe) { $script:AppExe = Get-ShortcutTarget }
    Write-Log "app exe: $($script:AppExe)"
    if (-not $script:AppExe -or -not (Test-Path $script:AppExe)) {
        throw 'التثبيت الصامت رجع 0 من غير ما يحط ملف البرنامج — استخدم التثبيت بالواجهة (install=ui)'
    }
    $dir = Split-Path $script:AppExe -Parent
    $seed = Join-Path $dir 'firstrun.json'
    if (Test-Path $seed) {
        try {
            $json = Get-Content $seed -Raw | ConvertFrom-Json
            if ($json.DatabasePassphrase) { $script:DbPass = $json.DatabasePassphrase }
        } catch { }
    }
}

function Save-Timeline {
    $timeline = [pscustomobject]@{
        recordingStartedAt = if ($null -ne $script:RecordStart) { $script:RecordStart.ToString('o') } else { '' }
        t0                 = if ($null -ne $script:T0) { $script:T0.ToString('o') } else { '' }
        finishedAt         = (Get-Date).ToString('o')
        blocks             = $script:BlocksDone
    }
    $path = Join-Path $script:OutDir 'timeline.json'
    $timeline | ConvertTo-Json -Depth 6 | Set-Content -Path $path -Encoding utf8
    Write-Log "timeline: $path"
    foreach ($b in $script:BlocksDone) {
        Write-Log ("  {0,-14} {1,7:n1}s -> {2,7:n1}s  ({3:n1}s)  {4}" -f $b.id, ($b.startMs / 1000), ($b.endMs / 1000), (($b.endMs - $b.startMs) / 1000), $b.title)
    }
}

# ---------------------------------------------------------------- التنفيذ

$exitCode = 0
try {
    $script:KeepGoing = [bool]$KeepGoing
    [Win32Walk]::ShowWindow([Win32Walk]::GetConsoleWindow(), 0) | Out-Null
    Write-Log "=== walkthrough start | blocks=$Blocks | install=$Install | record=$Record ==="

    Close-SystemDialogs
    Silence-Desktop
    Start-Cover
    if ($Record) { Start-Recording }

    if ($Install -eq 'ui') {
        if (Test-BlockWanted 'b1-install') {
            Run-Block 'b1-install' 'تثبيت البرنامج بالمثبّت' { Block-Install }
        } else {
            # التثبيت شرط لأي بلوك بعده، حتى لو مش مطلوب كبلوك في الفيديو
            Write-Log 'install as prerequisite (not a block)'
            Block-Install
        }
    } elseif ($Install -eq 'silent') {
        Install-Silent
    }

    if ($Install -ne 'none') {
        if (Test-BlockWanted 'b2-firstrun') {
            Run-Block 'b2-firstrun' 'أول تشغيل وكود الاسترجاع والدخول' { Block-FirstRun }
        } else {
            # الدخول شرط لأي بلوك بعده، حتى لو مش مطلوب كبلوك
            Write-Log 'first run + login as prerequisite (not a block)'
            Block-FirstRun
        }
    } else {
        Start-App
        $shell = Wait-Window 'نظام إدارة مصانع' 150
        if ($null -eq $shell) {
            $dbWin = Wait-Dialog 'قاعدة البيانات مقفولة' 120
            if ($null -ne $dbWin) {
                $edits = Get-Edits $dbWin
                if ($edits.Count -gt 0) { Set-Field $edits[0] $script:DbPass 0 }
                $open = Find-Id $dbWin 'PrimaryButton'
                if ($null -eq $open) { $open = Find-N $dbWin 'فتح' 'Button' }
                Click-El $open 'فتح'
                Pause 4
            }
            $login = Wait-Window 'تسجيل الدخول' 120
            if ($null -ne $login) {
                $pass = Wait-Id $login 'LoginPasswordInput' 20
                if ($null -ne $pass) { $pass.SetFocus(); Pause 0.4; Send-Keys $AdminPass }
                Click-El (Find-Id $login 'LoginButton') 'دخول'
                Pause 5
            }
            $shell = Wait-Window 'نظام إدارة مصانع' 150
        }
        if ($null -eq $shell) { throw 'البرنامج مافتحش' }
        $script:ShellWin = $shell
        Focus-Win $script:ShellWin
        Maximize-Win $script:ShellWin
        Pause 2
    }

    Run-Block 'b3-dashboard' 'جولة الأقسام ولوحة التحكم' { Block-Dashboard }
    Run-Block 'b4-masters' 'عميل جديد وصنف جديد' { Block-Masters }
    Run-Block 'b5-invoice' 'فاتورة بيع كاملة وتحصيل' { Block-Invoice }
    Run-Block 'b6-silk' 'السلك سكرين: الحاسبة وأمر طباعة' { Block-Silk }
    Run-Block 'b7-departments' 'DTF والسبليميشن' { Block-Departments }
    Run-Block 'b8-stock' 'حركة مخزن وتأثيرها على الرصيد' { Block-Stock }
    Run-Block 'b9-reports' 'تقارير الربح والإيراد وتكلفة الأمر' { Block-Reports }
    Run-Block 'b10-data' 'تصدير واستيراد ونسخة احتياطية' { Block-Data }
    Run-Block 'b11-reopen' 'قفل وفتح تاني والبيانات محفوظة' { Block-Reopen }
    # b12-sweep أداة فحص (مش جزء من الفيديو) — بتشتغل بس لما تتطلب بالاسم


    Pause 2
    $failFile = Join-Path $script:OutDir 'failures.txt'
    $failLines = @()
    if (Test-Path $failFile) { $failLines = @(Get-Content $failFile | Where-Object { $_.Trim() -ne '' }) }
    if ($failLines.Count -gt 0) {
        $exitCode = 1
        Write-Log "=== walkthrough finished with $($failLines.Count) failed blocks ==="
        foreach ($f in $failLines) { Write-Log "  FAILED: $f" }
    } else {
        Write-Log '=== walkthrough finished ok ==='
    }
} catch {
    $exitCode = 1
    $appError = Get-AppErrorDialog
    if ($appError) { Write-Log "APP ERROR DIALOG: $appError" }
    Write-Log "=== walkthrough FAILED: $($_.Exception.Message) ==="
    Shot 'fail-final.png'
    Dump-Tree 'fail-final'
    Copy-AppLogs
    Dismiss-AppErrorDialog
} finally {
    if ($Record) { Stop-Recording }
    Stop-Cover
    Save-Timeline
}

exit $exitCode
