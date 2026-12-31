#Requires -Version 5
<#
    cover.ps1 — خلفية غامقة باسم البرنامج بتغطي سطح المكتب طول التسجيل.

    النافذة مش fullscreen topmost: هي نافذة عادية بتتبعت لآخر الترتيب (bottom)،
    فبتغطي خلفية ويندوز وأيقونات سطح المكتب وعلامة Test Mode، وأي نافذة برنامج
    بتفتح فوقها عادي. يعني حتى الشاشات اللي بتفتح صغيرة (زي كود الاسترجاع أو
    قفل قاعدة البيانات) بيبان حواليها لون البرنامج مش سطح المكتب.

    مثال: powershell -File cover.ps1
#>
param(
    [string]$Flag = ''
)

Add-Type -AssemblyName System.Windows.Forms, System.Drawing

Add-Type -ReferencedAssemblies System.Windows.Forms, System.Drawing @"
using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

public class AllamBackdrop : Form
{
    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    private static readonly IntPtr HWND_BOTTOM = new IntPtr(1);
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOACTIVATE = 0x0010;

    protected override bool ShowWithoutActivation { get { return true; } }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE
            return cp;
        }
    }

    public void SendToBottom()
    {
        SetWindowPos(this.Handle, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }
}
"@

$form = New-Object AllamBackdrop
$form.FormBorderStyle = 'None'
$form.StartPosition = 'Manual'
$form.Bounds = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
$form.BackColor = [System.Drawing.Color]::FromArgb(13, 40, 34)
$form.ShowInTaskbar = $false
$form.RightToLeft = 'Yes'
$form.RightToLeftLayout = $true
$form.Text = 'AllamBackdrop'

$title = New-Object System.Windows.Forms.Label
$title.Text = 'علام تكستايل'
$title.ForeColor = [System.Drawing.Color]::FromArgb(245, 245, 242)
$title.Font = New-Object System.Drawing.Font('Segoe UI', 46, [System.Drawing.FontStyle]::Bold)
$title.TextAlign = 'MiddleCenter'
$title.Dock = 'Fill'
$form.Controls.Add($title)

$sub = New-Object System.Windows.Forms.Label
$sub.Text = 'TEXTILE ERP'
$sub.ForeColor = [System.Drawing.Color]::FromArgb(120, 190, 160)
$sub.Font = New-Object System.Drawing.Font('Segoe UI', 20)
$sub.TextAlign = 'MiddleCenter'
$sub.Dock = 'Top'
$sub.Height = 220
$form.Controls.Add($sub)
$sub.BringToFront()

$form.Show()
$form.SendToBottom()

# كل ثانيتين نتأكد إنها لسه في الآخر — أي نافذة جديدة تفضل فوقها
$timer = New-Object System.Windows.Forms.Timer
$timer.Interval = 2000
$timer.Add_Tick({ try { $form.SendToBottom() } catch { } })
$timer.Start()

[System.Windows.Forms.Application]::Run()
