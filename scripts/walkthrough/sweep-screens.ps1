# فحص شامل لكل شاشات البرنامج (مش جزء من فيديو التسويق).
# بيفتح كل قسم وكل شاشة جواه ويسجّل أي شاشة بترمي استثناء أو بانر خطأ في sweep-report.txt.
# مثال: pwsh scripts/walkthrough/walk.ps1 -Blocks b12 -Install ui -OutDir sweep
# (السكربت ده مجرد تذكير بالمسار — الفحص نفسه جوه walk.ps1 باسم b12-sweep.)
Write-Host 'شغّل: pwsh scripts/walkthrough/walk.ps1 -Blocks b12 -Install ui -OutDir sweep'
