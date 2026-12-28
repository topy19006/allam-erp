# الدفع على GitHub من المتصفح (من غير توكن ومن غير `git push`)

البيئة اللي بيشتغل فيها الوكلاء **مفيهاش credentials** لـGitHub: مفيش توكن شغال في الفولت، ومفيش SSH key،
و`git push` بيرجع:

```
fatal: could not read Username for 'https://github.com': terminal prompts disabled
```

الطريق الوحيد المتاح هو **المتصفح السحابي** على `github.com` بحساب مسجّل دخول. الملف ده هو الـplaybook
الكامل: كل حاجة متجرّبة فعليًا على `topy19006/allam-erp`.

---

## ٠) قبل ما تبدأ

```bash
tools cloud_browser_scheduler acquire --task-description "..." --save-cookies
```
بيرجع `lease_id`. كل أمر بعده بياخد `--lease-id <id> --tab-id 1`.

المتصفح مسجّل دخول على `config-h`. لو مش مسجّل، سجّل الدخول مرة واحدة وسيبه — الكوكيز بتتحفظ.

**قاعدة ذهبية:** أي كتابة على الريبو لازم تتحقق بعدها. المتصفح بيكدب في حالات كتير (زرار مش اشتغل،
صفحة اتنقلت، كوميت راح على فرع تاني). التحقق من برّه المتصفح:

```bash
git fetch origin && git log --oneline origin/<branch> -1
# أو
curl -s -o /dev/null -w "%{http_code}\n" "https://api.github.com/repos/<owner>/<repo>/contents/<path>?ref=<branch>"
```

---

## ١) ملف واحد: صفحة المحرر

- ملف موجود: `https://github.com/<owner>/<repo>/edit/main/<path>`
- ملف جديد: `https://github.com/<owner>/<repo>/new/main?filename=<path>`

```bash
tools cloud_browser navigate --lease-id $L --tab-id 1 --url "<URL>" --wait-until load
sleep 3
tools cloud_browser execute-js --lease-id $L --tab-id 1 --script-file /tmp/paste.js
```

`/tmp/paste.js` (المحتوى كامل base64 في `B64`):

```js
(async () => {
  const txt = new TextDecoder().decode(Uint8Array.from(atob(B64), c => c.charCodeAt(0)));
  const cm = document.querySelector('.cm-content');
  if (!cm) return { err: 'no cm-content' };
  cm.focus();
  document.execCommand('selectAll');
  const dt = new DataTransfer();
  dt.setData('text/plain', txt);
  cm.dispatchEvent(new ClipboardEvent('paste', { clipboardData: dt, bubbles: true, cancelable: true }));
  await new Promise(r => setTimeout(r, 1400));
  return { ok: true };
})()
```

بعدين الكوميت: اضغط زرار فيه `Commit changes` → الـdialog → اختار
`input[type=radio][value=pr]` (فرع جديد + PR) أو `input[type=radio][value=direct]` (على الفرع الحالي)
→ اضغط الزرار اللي نصه بقى **`Propose changes`** (لو اخترت pr) أو `Commit changes`.

> الزرار بيغيّر اسمه حسب الاختيار. لو استهدفت النص الغلط، مفيش حاجة بتحصل.

---

## ٢) ملفات كتير مرة واحدة: صفحة الرفع

أسرع طريق لدفعة ملفات — صفحة واحدة وكوميت واحد.

```
https://github.com/<owner>/<repo>/upload/<branch>          # الملفات في جذر الريبو
https://github.com/<owner>/<repo>/upload/<branch>/<subdir>  # الملفات في فولدر معيّن
```

الملفات بتتحقن كـ`File` objects (مفيش حاجة على القرص، كله من الـJS):

```js
(async () => {
  const inp = document.querySelector('input[type=file]');
  const dt = new DataTransfer();
  for (const [name, b64] of FILES) {          // FILES = [["src/a.cs", "<base64>"], ...]
    const bytes = Uint8Array.from(atob(b64), c => c.charCodeAt(0));
    dt.items.add(new File([new Blob([bytes])], name));
  }
  inp.files = dt.files;
  inp.dispatchEvent(new Event('change', { bubbles: true }));
  await new Promise(r => setTimeout(r, 3000));
  return { listed: document.body.innerText.includes(FILES[0][0]) };
})()
```

**المسارات بتتحفظ:** اسم ملف فيه شرطة مائلة (`src/AllamErp.Wpf/Services/X.cs`) بيتعمل كمسار كامل —
الفولدرات بتتعمل لوحدها. (متأكد بالتجربة: `docs/probe/probe-c.md` اتعمل كمسار.)

بعد ما الصفحة تعرض الملفات، اختار الفرع واكتب الـcommit message واضغط `Commit changes`.

### ⚠️ أخطر حاجة في الصفحة دي

**الـradio بتاع «Create a new branch» بيتجاهل ساعات** والكوميت بيروح على **main** مباشرة،
حتى لو كتبت اسم الفرع في الخانة. حصلت فعلًا أثناء تجربة الصفحة دي.

يعني: **بعد أي رفع، اتأكد إن الكوميت نزل على الفرع اللي انت عايزه** (`git fetch && git log origin/<branch>`)،
ولو نزل على main، امسح الملفات فورًا (شوف §٥) وابدأ تاني بالمحرر (§١) اللي بيحترم اختيار الفرع.

---

## ٣) فتح PR

```
https://github.com/<owner>/<repo>/compare/main...<branch>?expand=1
```

اضغط `Create pull request` → املأ العنوان والوصف بـnative setter (مش `.value =` مباشرة):

```js
const set = Object.getOwnPropertyDescriptor(window.HTMLInputElement.prototype, 'value').set;
set.call(document.querySelector('input[name="pull_request[title]"]'), TITLE);
document.querySelector('input[name="pull_request[title]"]').dispatchEvent(new Event('input', { bubbles: true }));

const setT = Object.getOwnPropertyDescriptor(window.HTMLTextAreaElement.prototype, 'value').set;
setT.call(document.querySelector('textarea[name="pull_request[body]"]'), BODY);
document.querySelector('textarea[name="pull_request[body]"]').dispatchEvent(new Event('input', { bubbles: true }));
```

بعدين اضغط الزرار `type=submit` اللي نصه `Create pull request` (مش زرار الـdropdown).

> **متحطش نص فيه backticks جوه أمر bash بـdouble quotes** — bash بينفّذها وبيقطّع النص.
> ابعت السكربت كملف (`--script-file`) واكتب النص جواه.

---

## ٤) الدمج

على صفحة الـPR، بعد ما تشوف **`All checks have passed`**:

```js
const b = [...document.querySelectorAll('button')].find(x => x.textContent.trim() === 'Merge pull request');
b.click();
for (let i = 0; i < 10; i++) {
  await new Promise(r => setTimeout(r, 900));
  const c = [...document.querySelectorAll('button')].find(x => /^Confirm (merge|squash|rebase)/i.test(x.textContent.trim()));
  if (c) { c.click(); break; }
}
```

- **ساعات الـmerge box بيعلّق** على «Checking for the ability to merge automatically…» والزرار ميعملش حاجة.
  الحل: reload للصفحة، استنى ٥ ثواني، جرّب تاني.
- نص زرار التأكيد أحيانًا بيبقى `LoadingConfirm merge` — الـregex فوق بيمسكه.
- الريبو ده **merge commits بس، ممنوع squash**.

---

## ٥) مسح ملف

```
https://github.com/<owner>/<repo>/delete/<branch>/<path>
```

الزرار اسمه **`Commit changes...`** (بثلاث نقط) وبيفتح dialog — اضغط `Commit changes` جواه كمان.

> على صفحة `/blob/...` الزرار مش موجود مباشرة؛ لازم من قائمة `⋯` أو من URL الـdelete فوق.

---

## ٦) تشغيل workflow يدوي

صفحة الـworkflow → اضغط عنصر `Run workflow` (summary) → بعدين:

```js
document.querySelector('button[data-telemetry-action="actions.workflow_dispatch.submit"]').click();
```

بعد ~٦ ثواني اعمل reload لصفحة الـworkflow واتأكد إن الـrun الجديد ظهر. لو مظهرش، الـoverlay
ماكانش مفتوح — افتحه تاني وجرّب.

---

## ٧) github.dev (VS Code في المتصفح)

**النتيجة من التجربة: مش مسار موثوق للوكلاء.**

الصفحة بتفتح (`vscode.dev/github/<owner>/<repo>`) والـworkbench بيشتغل، لكن إضافة GitHub بتطلب
موافقة تسجيل دخول:

> The extension 'GitHub Repositories' wants to sign in using GitHub.

وبعد الموافقة بتفضل واقفة على «Signing in to github.com…» ومابتخلصش من غير تفاعل بشري
(نافذة OAuth / popup). يعني مش بديل يتعتمد عليه في تشغيل غير مراقَب.

لو إنسان فتحها مرة وكمّل تسجيل الدخول، بتفضل شغالة في البروفايل — ساعتها تقدر تعدّل ملفات كتير
من الـSource Control وتعمل commit وpush لفرع مرة واحدة. **محتاجة تأكيد من إنسان قبل الاعتماد عليها.**

---

## ٨) أخطاء بتوقّع الناس (كلها حصلت فعلًا)

| المشكلة | الحل |
|---|---|
| `execute-js` بيرجع `the page navigated…` بعد الكوميت | **ده نجاح مش فشل.** افتح `location.href` في نداء جديد وهتلاقي صفحة `/compare/...` |
| المحرر virtualized: `innerText` فيه أسطر قليلة | متتحققش من طول النص. `document.querySelector('.cm-scroller').scrollTop = 0`، استنى ٨٠٠ms، ودوّر على نص مميز |
| خانة اسم الفرع في الـdialog بتتجاهل | GitHub بيعمل `topy19006-patch-N`. خد اسم الفرع من URL الـcompare |
| الكوميت راح على main بدل الفرع | شوف §٢ — امسح فورًا وارجع للمحرر |
| زرار الكوميت مش بيتلاقى | اسمه بيتغيّر: `Commit changes` / `Commit changes...` / `Propose changes` |
| `git push` بيفشل | مفيش credentials. استخدم المتصفح |
| `raw.githubusercontent.com` بيرجع نسخة قديمة | الـCDN بياخد وقت. اتأكد من الـAPI: `/contents/<path>?ref=<branch>` |

---

## ٩) الترتيب الموصى به لدفعة شغل

1. عدّل الملفات في الـclone المحلي، وابنِ، وشغّل الاختبارات.
2. ارفعهم بالمحرر (§١) على فرع واحد — **ملف ملف**، ومتستخدمش صفحة الرفع للكوميت اللي بيفتح PR.
3. افتح PR (§٣)، استنى CI، دمج (§٤).
4. `git fetch` واتأكد إن الدمج نزل.
5. لو محتاج release/workflow: §٦.
