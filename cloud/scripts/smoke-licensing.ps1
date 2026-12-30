#Requires -Version 7.0
<#
.SYNOPSIS
  Smoke test إنتاجي لترخيص Allam ERP (السيريال السحابي) — يتشغّل بعد نشر الـWorker.

.DESCRIPTION
  بيتأكد من ٥ حاجات على البيئة الحقيقية، من غير ما يفتح البرنامج:
    1) الـWorker بيرد والـAPI key مقبول (سيريال غلط بيرجّع 404 invalid_code، مش 401).
    2) تنشيط سيريال تجريبي على بصمة جهاز اختبار بينجح، والمظروف الراجع بيتحقق
       بالمفتاح العام اللي جوه البرنامج (ECDSA P-256 / SHA-256 / IEEE P1363)
       وبيقول نفس بصمة الجهاز.
    3) نفس الجهاز تاني: بينجح برضه من غير ما ياخد جهاز جديد.
    4) جهاز تاني: بيترفض بـ device_limit والرسالة فيها رقم السيريال وعدد الأجهزة
       (أو بينجح لو max_devices أكبر من ١).
    5) api_log بقى بيسجّل عمود serial (تأكيد إن migration 0008 والنشر شغالين).
  وبعدها بيفكّ ربط أجهزة الاختبار من اللوحة، ويكتب تقرير pass/fail في ملف.

.PARAMETER Serial
  سيريال تجريبي موجود على اللوحة. لازم يكون max_devices صغير (١ أو ٢) عشان اختبار الرفض يبقى حقيقي.

.EXAMPLE
  $env:ALLAM_API_KEY = '...'      # نفس API_KEY اللي في إعدادات التطبيق
  $env:ALLAM_ADMIN_PW = '...'     # كلمة سر لوحة /admin
  pwsh ./smoke-licensing.ps1 -Serial ALLAM-SMOKE-0001

.NOTES
  المفاتيح بتيجي من متغيرات بيئة مش من سطر الأوامر عشان متتسجلش في history.
  بيشتغل على PowerShell 7 (ويندوز أو لينكس).
#>
[CmdletBinding()]
param(
    [string]$BaseUrl = 'https://allam-license.allamtextile.workers.dev',
    [string]$ApiKey = $env:ALLAM_API_KEY,
    [string]$AdminPassword = $env:ALLAM_ADMIN_PW,
    [Parameter(Mandatory = $true)][string]$Serial,
    [string]$PublicKeyPath = (Join-Path $PSScriptRoot '..\src\AllamErp.Infrastructure\Licensing\license-public-key.pem'),
    [string]$OutDir = (Join-Path $PSScriptRoot 'smoke-out'),
    [switch]$KeepDevices
)

$ErrorActionPreference = 'Stop'
$script:results = [System.Collections.Generic.List[object]]::new()
$script:session = $null

function Add-Result {
    param([string]$Step, [bool]$Ok, [string]$Detail)
    $script:results.Add([pscustomobject]@{ step = $Step; ok = $Ok; detail = $Detail })
    $tag = if ($Ok) { 'PASS' } else { 'FAIL' }
    Write-Host ('[{0}] {1} - {2}' -f $tag, $Step, $Detail)
}

function Invoke-Json {
    param(
        [string]$Method,
        [string]$Path,
        $Body,
        [hashtable]$Headers,
        [switch]$UseSession
    )
    $params = @{
        Method             = $Method
        Uri                = "$BaseUrl$Path"
        SkipHttpErrorCheck = $true
    }
    if ($Headers) { $params.Headers = $Headers }
    if ($UseSession -and $script:session) { $params.WebSession = $script:session }
    if ($null -ne $Body) {
        $params.Body = ($Body | ConvertTo-Json -Depth 8)
        $params.ContentType = 'application/json'
    }
    $resp = Invoke-WebRequest @params
    $json = $null
    try { $json = $resp.Content | ConvertFrom-Json } catch { }
    return [pscustomobject]@{ Status = [int]$resp.StatusCode; Json = $json; Raw = $resp.Content }
}

function New-SmokeFingerprint {
    param([string]$Tag)
    $h = ([guid]::NewGuid().ToString('N')).ToUpperInvariant()
    return "ALLAM-$Tag$($h.Substring(0,3))-$($h.Substring(3,4))-$($h.Substring(7,4))-$($h.Substring(11,4))"
}

function Get-EnvelopeJson {
    param($LicenseField)
    if ($null -eq $LicenseField) { return $null }
    if ($LicenseField -is [string]) { return $LicenseField }
    return ($LicenseField | ConvertTo-Json -Depth 8 -Compress)
}

function Test-Envelope {
    param([string]$EnvelopeJson, [string]$Pem, [string]$ExpectedMachine)
    if (-not $EnvelopeJson) {
        return [pscustomobject]@{ Ok = $false; Why = 'مفيش مظروف في الرد'; Payload = $null }
    }
    $envObj = $EnvelopeJson | ConvertFrom-Json
    if (-not $envObj.payload -or -not $envObj.signature) {
        return [pscustomobject]@{ Ok = $false; Why = 'المظروف مفيهوش payload/signature'; Payload = $null }
    }
    $payloadBytes = [Convert]::FromBase64String($envObj.payload)
    $signatureBytes = [Convert]::FromBase64String($envObj.signature)
    $ecdsa = [System.Security.Cryptography.ECDsa]::Create()
    try {
        $ecdsa.ImportFromPem($Pem)
        $sigOk = $ecdsa.VerifyData(
            $payloadBytes,
            $signatureBytes,
            [System.Security.Cryptography.HashAlgorithmName]::SHA256,
            [System.Security.Cryptography.DSASignatureFormat]::IeeeP1363)
    } finally {
        $ecdsa.Dispose()
    }
    $payload = [Text.Encoding]::UTF8.GetString($payloadBytes) | ConvertFrom-Json
    $why = if (-not $sigOk) { 'التوقيع مش بيتحقق بالمفتاح اللي جوه البرنامج' }
           elseif ($payload.machineId -ne $ExpectedMachine) { "المظروف لبصمة تانية: $($payload.machineId)" }
           else { "التوقيع سليم — ينتهي $($payload.expiresAt)" }
    return [pscustomobject]@{ Ok = ($sigOk -and $payload.machineId -eq $ExpectedMachine); Why = $why; Payload = $payload }
}

if (-not $ApiKey) { throw 'محتاج -ApiKey أو متغير البيئة ALLAM_API_KEY' }
if (-not $AdminPassword) { throw 'محتاج -AdminPassword أو متغير البيئة ALLAM_ADMIN_PW' }
if (-not (Test-Path $PublicKeyPath)) { throw "مش لاقي المفتاح العام: $PublicKeyPath" }

$pem = Get-Content -Raw -Path $PublicKeyPath
$apiHeaders = @{ 'x-api-key' = $ApiKey }
$csrfHeaders = @{ 'x-csrf' = '1' }
$fpA = New-SmokeFingerprint 'SMK1'
$fpB = New-SmokeFingerprint 'SMK2'
$licenseId = $null
$maxDevices = 1

Write-Host "Smoke ترخيص — $BaseUrl — سيريال $Serial"
Write-Host "بصمة جهاز الاختبار: $fpA"

try {
    # 1) الـWorker بيرد والـAPI key مقبول
    $probe = Invoke-Json -Method POST -Path '/v1/wpf/activate' -Headers $apiHeaders `
        -Body @{ code = 'ALLAM-0000-0000-0000-0000'; fingerprint = $fpA }
    if ($probe.Status -eq 401) {
        Add-Result '1) الـWorker بيرد والـAPI key مقبول' $false 'HTTP 401 — API_KEY على الـWorker مش زي اللي في البرنامج'
        throw 'المفتاح مرفوض — مش هينفع نكمل'
    }
    $ok = ($probe.Status -eq 404 -and $probe.Json.error -eq 'invalid_code')
    Add-Result '1) الـWorker بيرد والـAPI key مقبول' $ok ("HTTP {0} / {1}" -f $probe.Status, $probe.Json.error)

    # 2) دخول اللوحة وقراءة السيريال
    $loginResp = Invoke-WebRequest -Method POST -Uri "$BaseUrl/v1/admin/login" `
        -ContentType 'application/json' -Body (@{ password = $AdminPassword } | ConvertTo-Json) `
        -SkipHttpErrorCheck -SessionVariable webSession
    $script:session = $webSession
    if ([int]$loginResp.StatusCode -ne 200) {
        Add-Result '2) دخول لوحة /admin' $false ("HTTP {0} — كلمة السر غلط؟" -f $loginResp.StatusCode)
        throw 'مش قادر أدخل اللوحة'
    }
    Add-Result '2) دخول لوحة /admin' $true 'الجلسة اتفعّلت'

    $list = Invoke-Json -Method GET -Path ('/v1/admin/licenses?q=' + [uri]::EscapeDataString($Serial)) -UseSession
    $item = $list.Json.items | Where-Object { $_.code -eq $Serial } | Select-Object -First 1
    if (-not $item) {
        Add-Result '3) السيريال التجريبي موجود على اللوحة' $false "مش لاقي $Serial — اعمل سيريال تجريبي الأول"
        throw 'مفيش سيريال تجريبي'
    }
    $licenseId = $item.id
    $maxDevices = [int]$item.maxDevices
    Add-Result '3) السيريال التجريبي موجود على اللوحة' $true ("id {0} — max_devices {1} — devices_active {2}" -f $licenseId, $maxDevices, $item.devicesActive)

    # 4) تنشيط جهاز A + التحقق من التوقيع
    $actA = Invoke-Json -Method POST -Path '/v1/wpf/activate' -Headers $apiHeaders `
        -Body @{ code = $Serial; fingerprint = $fpA; machineName = 'SMOKE-A'; appVersion = 'smoke' }
    $envA = Test-Envelope -EnvelopeJson (Get-EnvelopeJson $actA.Json.license) -Pem $pem -ExpectedMachine $fpA
    $okA = ($actA.Status -eq 200 -and $actA.Json.ok -and $envA.Ok)
    Add-Result '4) تنشيط جهاز A والمظروف موقّع بالمفتاح الصح' $okA ("HTTP {0} — {1}" -f $actA.Status, $envA.Why)

    # 5) نفس الجهاز تاني
    $actA2 = Invoke-Json -Method POST -Path '/v1/wpf/activate' -Headers $apiHeaders `
        -Body @{ code = $Serial; fingerprint = $fpA; machineName = 'SMOKE-A'; appVersion = 'smoke' }
    $envA2 = Test-Envelope -EnvelopeJson (Get-EnvelopeJson $actA2.Json.license) -Pem $pem -ExpectedMachine $fpA
    $okA2 = ($actA2.Status -eq 200 -and $actA2.Json.ok -and $envA2.Ok)
    $counterNote = ''
    if ($okA2 -and $envA.Payload -and $envA2.Payload) {
        $counterNote = "counter: $($envA.Payload.counter) → $($envA2.Payload.counter)"
        if ([long]$envA2.Payload.counter -le [long]$envA.Payload.counter) {
            $okA2 = $false
            $counterNote = "$counterNote — العدّاد مش بيزيد (مشكلة replay)"
        }
    }
    Add-Result '5) نفس الجهاز تاني بينجح والعدّاد بيزيد' $okA2 ("HTTP {0} — {1}" -f $actA2.Status, $counterNote)

    # 6) جهاز تاني
    $actB = Invoke-Json -Method POST -Path '/v1/wpf/activate' -Headers $apiHeaders `
        -Body @{ code = $Serial; fingerprint = $fpB; machineName = 'SMOKE-B'; appVersion = 'smoke' }
    if ($maxDevices -le 1) {
        $msg = [string]$actB.Json.message
        $okB = ($actB.Status -eq 403 -and $actB.Json.error -eq 'device_limit' -and $msg.Contains($Serial))
        Add-Result '6) الجهاز التاني بيترفض برسالة فيها السيريال' $okB ("HTTP {0} / {1} — {2}" -f $actB.Status, $actB.Json.error, $msg)
    } else {
        $okB = ($actB.Status -eq 200 -and $actB.Json.ok)
        Add-Result '6) الجهاز التاني بينجح (max_devices > 1)' $okB ("HTTP {0} — max_devices {1}" -f $actB.Status, $maxDevices)
    }

    # 7) api_log فيه عمود serial
    Start-Sleep -Seconds 3
    $log = Invoke-Json -Method GET -Path '/v1/admin/log' -UseSession
    $entries = @($log.Json.entries)
    $withSerial = @($entries | Where-Object { $_.serial -eq $Serial })
    $okSerial = $withSerial.Count -gt 0
    Add-Result '7) api_log بيسجّل عمود serial' $okSerial ("{0} صف بالسيريال من آخر {1}" -f $withSerial.Count, $entries.Count)
    if ($maxDevices -le 1) {
        $limitEntry = @($withSerial | Where-Object { [string]$_.reason -like 'device_limit*' }) | Select-Object -First 1
        Add-Result '8) سبب الرفض متسجل بالتفاصيل' ($null -ne $limitEntry) ("reason: {0}" -f $(if ($limitEntry) { $limitEntry.reason } else { 'مش موجود' }))
    }
}
catch {
    Add-Result 'توقف' $false $_.Exception.Message
}
finally {
    # 9) تنظيف: فكّ ربط أجهزة الاختبار
    if (-not $KeepDevices -and $licenseId -and $script:session) {
        try {
            $detail = Invoke-Json -Method GET -Path "/v1/admin/licenses/$licenseId" -UseSession
            $targets = @($detail.Json.devices | Where-Object { ($_.fingerprint -eq $fpA -or $_.fingerprint -eq $fpB) -and -not $_.deactivatedAt })
            foreach ($d in $targets) {
                $r = Invoke-Json -Method POST -Path "/v1/admin/devices/$($d.id)/deactivate" -Headers $csrfHeaders `
                    -Body @{ deviceId = $d.id } -UseSession
                Add-Result ("9) فكّ ربط جهاز الاختبار {0}" -f $d.machineName) ($r.Status -eq 200) ("HTTP {0}" -f $r.Status)
            }
            if ($targets.Count -eq 0) {
                Add-Result '9) فكّ ربط أجهزة الاختبار' $true 'مفيش أجهزة اختبار مسجّلة — مفيش حاجة تتنضف'
            }
        } catch {
            Add-Result '9) فكّ ربط أجهزة الاختبار' $false $_.Exception.Message
        }
    }

    New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
    $stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
    $failed = @($script:results | Where-Object { -not $_.ok })
    $verdict = if ($failed.Count -eq 0) { 'PASS' } else { 'FAIL' }
    $lines = @(
        "Smoke ترخيص Allam ERP — $((Get-Date).ToString('yyyy-MM-dd HH:mm:ss'))",
        "BaseUrl: $BaseUrl",
        "Serial: $Serial",
        "بصمة A: $fpA",
        "بصمة B: $fpB",
        ''
    )
    foreach ($r in $script:results) {
        $tag = if ($r.ok) { 'PASS' } else { 'FAIL' }
        $lines += ('{0}  {1} - {2}' -f $tag, $r.step, $r.detail)
    }
    $lines += ''
    $lines += "النتيجة: $verdict ($($failed.Count) فشل من $($script:results.Count))"
    $reportPath = Join-Path $OutDir "smoke-$stamp.txt"
    Set-Content -Path $reportPath -Value $lines -Encoding UTF8
    $script:results | ConvertTo-Json -Depth 5 | Set-Content -Path (Join-Path $OutDir "smoke-$stamp.json") -Encoding UTF8
    Write-Host ''
    Write-Host "النتيجة: $verdict"
    Write-Host "التقرير: $reportPath"
    if ($failed.Count -gt 0) { exit 1 } else { exit 0 }
}
