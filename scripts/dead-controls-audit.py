#!/usr/bin/env python3
"""فحص الأزرار والحقول الميتة في كل شاشات الـWPF.

بيمشي على كل ملف XAML في src/ ويقارن كل عنصر تفاعلي بالـViewModel بتاعه:

  * زر/عنصر بلا Command ولا Click            → DEAD-BUTTON
  * Command أو خاصية مربوطة مش موجودة        → MISSING-PROP / CMD-NOT-ON-VM
  * Command مربوط على حاجة مش ICommand        → CMD-NOT-ICOMMAND
  * حقل إدخال مش مربوط ومش مقروء في الكود     → UNBOUND-FIELD
  * ربط ثنائي على خاصية من غير setter         → READONLY-BINDING (اللي بيتكتب بيضيع)
  * ComboBox بلا مصدر بيانات / TabItem فاضي   → EMPTY-COMBO / EMPTY-TAB
  * IsEnabled=False ثابت                     → ALWAYS-DISABLED
  * أمر أو معالج ضغط جسمه فاضي               → EMPTY-COMMAND / EMPTY-HANDLER
  * CanExecute بيرجع false دايمًا             → ALWAYS-FALSE-CAN
  * مفتاح تنقل مش مسجّل                      → SIDEBAR-NO-SCREEN / KEY-NO-SCREEN
  * حقل بيدخله المستخدم ومحدش بيقراه         → FIELD-NEVER-USED (تحذير، مش بيوقف البناء)

الاستثناءات المقبولة تتكتب في scripts/dead-controls-baseline.txt سطر لكل واحدة
بالصيغة:  KIND | مسار الملف | وصف  (أي جزء من الوصف بيكفي للمطابقة).
بيرجع بكود 1 لو فيه عيب مش في الاستثناءات.
"""
import json, pathlib, re, sys
from collections import Counter, defaultdict
from xml.parsers import expat

ROOT = pathlib.Path(__file__).resolve().parent.parent
SRC = ROOT / 'src'
BASELINE = ROOT / 'scripts' / 'dead-controls-baseline.txt'

class Node:
    __slots__=('tag','attrs','children','parent','line')
    def __init__(s,t,a,p,l): s.tag=t; s.attrs=a; s.children=[]; s.parent=p; s.line=l
def parse_xaml(path):
    p=expat.ParserCreate(); p.ordered_attributes=True
    holder=[]; stack=[]
    def start(name,attrs):
        a={attrs[i]:attrs[i+1] for i in range(0,len(attrs),2)}
        n=Node(name.split(':')[-1],a,stack[-1] if stack else None,p.CurrentLineNumber)
        (stack[-1].children if stack else holder).append(n); stack.append(n)
    p.StartElementHandler=start; p.EndElementHandler=lambda n: stack.pop()
    p.Parse(path.read_bytes(),True); return holder[0]
def walk(n):
    yield n
    for c in n.children: yield from walk(c)
PRIM={'ScrollBar','RepeatButton','Thumb','ComboBox','ComboBoxItem','TextBox','ScrollViewer','GridSplitter','MenuItem',
 'ContextMenu','ToolTip','Expander','TabItem','ListBoxItem','DataGridColumnHeader','ProgressBar','Slider','Track',
 'ToggleButton','RadioButton','CheckBox','Window','TreeViewItem','Calendar','DatePicker','Button','TextBlock','Label',
 'ListBox','TreeView','DataGrid','TabControl','Menu','StatusBar','ItemsControl','ListView'}
def tgt(n): return n.attrs.get('TargetType','').replace('{x:Type ','').replace('}','').strip().split(':')[-1]
def strip_comments(s):
    s=re.sub(r'//[^\n]*','',s); return re.sub(r'/\*.*?\*/','',s,flags=re.S)
def brace(text,start):
    i=text.find('{',start)
    if i<0: return None
    semi=text.find(';',start)
    if 0<=semi<i: return None
    d=0
    for j in range(i,len(text)):
        if text[j]=='{': d+=1
        elif text[j]=='}':
            d-=1
            if d==0: return text[i+1:j]
type_re=re.compile(r'\b(?:public|internal|private|protected)?\s*(?:static\s+|sealed\s+|abstract\s+|partial\s+|readonly\s+|unsafe\s+)*(class|record|struct|interface)\s+(\w+)(\s*:\s*([^{]+))?')
PROP=re.compile(r'public\s+(?:static\s+|virtual\s+|override\s+|new\s+|required\s+|sealed\s+|abstract\s+)*([^;{}()]+?)\s+(\w+)\s*(?:\{|=>)')
FIELD=re.compile(r'public\s+(?:static\s+|readonly\s+|const\s+|new\s+)*[^;{}()]+?\s+(\w+)\s*(?:=[^;]*)?;')
RELAY=re.compile(r'\[RelayCommand([^\]]*)\][^;{]*?\b(\w+)\s*\(',re.S)
TYPES=defaultdict(set); BASES={}; FILES=defaultdict(list); WRITABLE=defaultdict(set); BODY=defaultdict(str); PTYPE=defaultdict(dict)
def obs_props(body):
    out=[]
    for m in re.finditer(r'\[ObservableProperty\]',body):
        end=body.find(';',m.end()); stmt=body[m.end():end].split('=')[0]
        ids=re.findall(r'[A-Za-z_]\w*',stmt)
        if not ids: continue
        n=ids[-1]; out.append(n[1:] if n.startswith('_') else n)
    return out
for cs in SRC.rglob('*.cs'):
    try: text=cs.read_text(encoding='utf-8')
    except Exception: continue
    clean=strip_comments(text)
    for m in type_re.finditer(clean):
        name=m.group(2); body=brace(clean,m.end())
        FILES[name].append(str(cs))
        if m.group(1)=='record':
            tail=clean[m.end():]
            pm=re.match(r'\s*\(', tail)
            if pm:
                d=1; start=pm.end(); j=len(tail)
                for jj in range(start,len(tail)):
                    if tail[jj]=='(': d+=1
                    elif tail[jj]==')':
                        d-=1
                        if d==0: j=jj; break
                params=tail[start:j]
                parts=[]; d=0; cur=''
                for ch in params:
                    if ch in '(<[{': d+=1
                    if ch in ')>]}': d-=1
                    if ch==',' and d==0: parts.append(cur); cur=''
                    else: cur+=ch
                parts.append(cur)
                for part in parts:
                    decl=part.split('=')[0].strip()
                    toks=decl.split()
                    if len(toks)>=2:
                        TYPES[name].add(toks[-1]); PTYPE[name][toks[-1]]=' '.join(toks[:-1])
        if body is None: continue
        BODY[name]+='\n'+body
        if m.group(4): BASES[name]=[b.strip().split('<')[0].split('.')[-1] for b in m.group(4).split(',') if b.strip()]
        for mm in PROP.finditer(body):
            ptype=mm.group(1).strip(); pname=mm.group(2)
            TYPES[name].add(pname); PTYPE[name][pname]=ptype
            head=body[mm.end()-1:mm.end()+120]
            if re.match(r'\{[^}]*\b(set|init)\b',head): WRITABLE[name].add(pname)
        for mm in FIELD.finditer(body): TYPES[name].add(mm.group(1))
        for n in obs_props(body):
            p=n[0].upper()+n[1:]; TYPES[name].add(p); WRITABLE[name].add(p)
            PTYPE[name][p]='?'
        for mm in RELAY.finditer(body):
            n=mm.group(2); n=n[:-5] if n.endswith('Async') else n
            TYPES[name].add(n+'Command')
        for mm in re.finditer(r'public\s+(?:static\s+|virtual\s+|override\s+|async\s+|partial\s+)*[^;{}()]+?\s+(\w+)\s*[(<]',body):
            TYPES[name].add(mm.group(1))
        if m.group(1)=='record':
            tail=clean[m.end():]
            pm=re.match(r'\s*\(', tail)
            if pm:
                d=1; start=pm.end(); j=len(tail)
                for jj in range(start,len(tail)):
                    if tail[jj]=='(': d+=1
                    elif tail[jj]==')':
                        d-=1
                        if d==0: j=jj; break
                params=tail[start:j]
                parts=[]; d=0; cur=''
                for ch in params:
                    if ch in '(<[{': d+=1
                    if ch in ')>]}': d-=1
                    if ch==',' and d==0: parts.append(cur); cur=''
                    else: cur+=ch
                parts.append(cur)
                for part in parts:
                    decl=part.split('=')[0].strip()
                    toks=decl.split()
                    if len(toks)>=2:
                        TYPES[name].add(toks[-1]); PTYPE[name][toks[-1]]=' '.join(toks[:-1])
def members(t,seen=None):
    seen=seen or set()
    if t in seen: return set()
    seen.add(t); out=set(TYPES.get(t,set()))
    for b in BASES.get(t,[]): out|=members(b,seen)
    return out
def writable(t,seen=None):
    seen=seen or set()
    if t in seen: return set()
    seen.add(t); out=set(WRITABLE.get(t,set()))
    for b in BASES.get(t,[]): out|=writable(b,seen)
    return out
def ptype(t,name,seen=None):
    seen=seen or set()
    if t in seen: return None
    seen.add(t)
    if name in PTYPE.get(t,{}): return PTYPE[t][name]
    for b in BASES.get(t,[]):
        r=ptype(b,name,seen)
        if r: return r
    return None
def elem_type(raw):
    if not raw: return None
    m=re.search(r'<\s*([\w\.]+)',raw)
    return m.group(1).split('.')[-1] if m else None
def type_text(t,seen=None):
    seen=seen or set()
    if t in seen: return ''
    seen.add(t); out=BODY.get(t,'')
    for b in BASES.get(t,[]): out+=type_text(b,seen)
    return out
def vm_for(cs):
    if not cs.exists(): return None
    t=cs.read_text(encoding='utf-8')
    m=re.search(r'DataContext\s*=\s*([\w\.]+)',t)
    if m:
        e=m.group(1)
        f=re.search(r'(?:private|protected|public)?\s*(?:readonly\s+)?(\w+ViewModel)\s+'+re.escape(e)+r'\b',t)
        if f: return f.group(1)
        if e.endswith('ViewModel'): return e
    c=re.findall(r'\b(\w+ViewModel)\b',t); return c[0] if c else None
def bindings(value):
    out=[]; i=0
    while True:
        k=value.find('{Binding',i)
        if k<0: break
        d=0; j=k
        while j<len(value):
            if value[j]=='{': d+=1
            elif value[j]=='}':
                d-=1
                if d==0: break
            j+=1
        raw=value[k+1:j]; i=j+1; inner=raw[len('Binding'):].strip()
        parts=[]; d=0; cur=''
        for ch in inner:
            if ch in '{([': d+=1
            if ch in '})]': d-=1
            if ch==',' and d==0: parts.append(cur); cur=''
            else: cur+=ch
        if cur.strip(): parts.append(cur)
        path=None; src=False; mode=None
        for p in parts:
            p=p.strip()
            if p.startswith('Path='): path=p[5:].strip()
            elif p.startswith('Mode='): mode=p[5:].strip()
            elif p.split('=')[0] in ('RelativeSource','ElementName','Source','x:Reference'): src=True
        if path is None:
            first=parts[0].strip() if parts else ''
            path=None if '=' in first else first
        out.append((raw,path,src,mode))
    return out
def roots(path):
    if not path: return []
    p=path.strip()
    if p.startswith('/'): return []
    r=re.split(r'[\.\[\]\(]',p)[0]; return [r] if r else []
BUTTONS={'Button','RepeatButton','ToggleButton','Hyperlink','MenuItem'}
INPUTS={'TextBox','PasswordBox','DatePicker','ComboBox','CheckBox','RadioButton','Slider'}
INPUT_PROPS={'Text','SelectedItem','SelectedValue','IsChecked','Value','SelectedDate','SelectedIndex','SelectedKey'}
CONTAINERS={'DataGrid','ListView','ListBox','ItemsControl','TreeView','ComboBox'}
findings=[]
def add(kind,file,where,problem,sev,line=0): findings.append(dict(kind=kind,file=file,where=where,problem=problem,severity=sev,line=line))
two_way=defaultdict(set)
xamls=sorted(SRC.rglob('*.xaml'))
for f in xamls:
    rel=str(f.relative_to(ROOT))
    if '/Theme/' in rel or rel.endswith('App.xaml'): continue
    try: root=parse_xaml(f)
    except Exception as e: add('PARSE',rel,'-',str(e),'عالية'); continue
    cs=f.with_suffix('.xaml.cs'); vm=vm_for(cs) if cs.exists() else None
    mem=members(vm) if vm else set(); wri=writable(vm) if vm else set()
    cb=cs.read_text(encoding='utf-8') if cs.exists() else ''
    # containers -> element type
    cont={}
    containers=[n for n in walk(root) if n.tag in CONTAINERS and 'ItemsSource' in n.attrs]
    def scope(n):
        c=n.parent
        while c is not None:
            if id(c) in cont: return cont[id(c)]
            if any(k in c.attrs for k in ('DataContext',)): return None
            if c.tag in ('DataTemplate','HierarchicalDataTemplate','ItemTemplate','CellTemplate'): return None
            c=c.parent
        return vm
    if vm:
        for _ in range(4):
            changed=False
            for n in containers:
                if id(n) in cont: continue
                for raw,path,src,mode in bindings(n.attrs['ItemsSource']):
                    if src or not path or '.' in path: continue
                    st=scope(n)
                    if not st: continue
                    e=elem_type(ptype(st,path))
                    if e: cont[id(n)]=e; changed=True; break
            if not changed: break
    def in_prim(n):
        c=n.parent
        while c is not None:
            if c.tag=='ControlTemplate': return tgt(c) in PRIM
            c=c.parent
        return False
    def in_dt(n):
        c=n.parent
        while c is not None:
            if c.tag in ('DataTemplate','ItemTemplate','CellTemplate','DataGridTemplateColumn'): return True
            c=c.parent
        return False
    def in_style(n):
        c=n.parent
        while c is not None:
            if c.tag in ('Style','Setter','Style.Triggers'): return True
            c=c.parent
        return False
    for node in walk(root):
        tag=node.tag; a=node.attrs
        label=a.get('Content') or a.get('Header') or a.get('x:Name') or a.get('AutomationProperties.Name') or '?'
        if tag in BUTTONS and not in_prim(node):
            if tag=='MenuItem' and node.children: continue
            checkable=tag=='MenuItem' and a.get('IsCheckable','').lower()=='true' and 'IsChecked' in a
            has_cmd='Command' in a
            has_evt=any(k in a for k in ('Click','Checked','Unchecked','MouseLeftButtonUp','MouseDown','PreviewMouseDown'))
            exempt=a.get('IsCancel','').lower()=='true' or a.get('IsDefault','').lower()=='true' or checkable
            toggle_state=tag=='ToggleButton' and 'IsChecked' in a
            if not has_cmd and not has_evt and not exempt and not toggle_state:
                add('DEAD-BUTTON',rel,f'{tag} «{label}»','مفيش Command ولا Click','عالية',node.line)
            if has_cmd:
                for raw,path,src,mode in bindings(a['Command']):
                    if src or not path: continue
                    r=roots(path)[0]
                    sc=scope(node)
                    if sc and r not in members(sc):
                        add('CMD-NOT-ON-VM',rel,f'{tag} «{label}» → {path}',f'الأمر {r} مش موجود على {sc}','عالية',node.line)
                    elif sc:
                        dt=ptype(sc,r)
                        if dt and dt!='?' and not re.search(r'ICommand|RelayCommand',dt):
                            add('CMD-NOT-ICOMMAND',rel,f'{tag} «{label}» → {path}',f'«{r}» نوعه {dt} مش أمر — الزرار بيفضل معطّل','عالية',node.line)
        if tag in INPUTS and not in_prim(node):
            bound=any('{Binding' in a[k] for k in a if k in INPUT_PROPS or k in ('ItemsSource','Command'))
            has_evt=any(k in a for k in ('Click','Checked','Unchecked','TextChanged','SelectionChanged','LostFocus','Drop'))
            nm=a.get('x:Name'); used=bool(nm and re.search(r'\b'+re.escape(nm)+r'\b',cb))
            if not bound and not has_evt and not used:
                add('UNBOUND-FIELD',rel,f'{tag} «{label}»','مش مربوط بأي بيانات ومش مقروء في الكود','متوسطة',node.line)
            for k in INPUT_PROPS:
                if k in a and '{Binding' in a[k]:
                    for raw,path,src,mode in bindings(a[k]):
                        if src or not path: continue
                        r=roots(path)[0]
                        if not vm or '.' in path: continue
                        sc=scope(node)
                        if sc is None or r not in members(sc): continue
                        if sc==vm and (mode or '').lower()!='oneway':
                            if r not in wri:
                                add('READONLY-BINDING',rel,f'{tag} «{label}» {k}="{path}"',f'«{r}» مقروء بس — اللي بيتكتب مش بيتحفظ','عالية',node.line)
                            two_way[vm].add(r)
        if tag=='ComboBox' and not in_prim(node):
            has_items='ItemsSource' in a or any(c.tag=='ComboBoxItem' or c.tag.endswith('.Items') for c in node.children)
            nm=a.get('x:Name'); used=bool(nm and re.search(r'\b'+re.escape(nm)+r'\.Items',cb))
            if not has_items and not used: add('EMPTY-COMBO',rel,'ComboBox','قائمة منسدلة بلا مصدر بيانات','عالية',node.line)
        if tag=='TabItem' and not node.children and 'Content' not in a:
            add('EMPTY-TAB',rel,f'TabItem «{a.get("Header","?")}»','تبويب بيفتح على لا شيء','متوسطة',node.line)
        if a.get('IsEnabled','').lower()=='false' and not (a.get('x:Name') and re.search(r'\b'+re.escape(a['x:Name'])+r'\b',cb)):
            add('ALWAYS-DISABLED',rel,f'<{tag}> «{label}»','معطّل دايمًا (IsEnabled=False)','متوسطة',node.line)
        if vm and not in_style(node):
            for k,v in a.items():
                for raw,path,src,mode in bindings(v):
                    if not path or not path.startswith('DataContext.'): continue
                    seg=path.split('.')[1]
                    if seg in members(vm): continue
                    add('MISSING-PROP',rel,f'<{tag}> {k}="{path}"',f'«{seg}» مش موجود على {vm} (ربط عبر DataContext)','عالية',node.line)
        if vm and not in_style(node) and 'DataContext' not in a and 'd:DataContext' not in a:
            sc=scope(node)
            if sc is not None:
                for k,v in a.items():
                    if k in ('Command','Click','Style','DataContext','d:DataContext','Content','Header','ItemsSource'): continue
                    for raw,path,src,mode in bindings(v):
                        if src: continue
                        rr=roots(path)
                        if not rr: continue
                        r=rr[0]
                        if r in members(sc) or r in ('DataContext','ActualWidth','ActualHeight','Tag','Content','Name'): continue
                        add('MISSING-PROP',rel,f'<{tag}> {k}="{path}"',f'«{r}» مش موجود على {sc}','عالية',node.line)
def raw_text(t,seen=None):
    seen=seen or set()
    if t in seen: return ''
    seen.add(t)
    out=''
    for f in FILES.get(t,[]):
        try: out+=pathlib.Path(f).read_text(encoding='utf-8')
        except Exception: pass
    for b in BASES.get(t,[]): out+=raw_text(b,seen)
    return out
xaml_roots=defaultdict(Counter)
for f in xamls:
    rel=str(f.relative_to(ROOT))
    if '/Theme/' in rel or rel.endswith('App.xaml'): continue
    cs=f.with_suffix('.xaml.cs'); v=vm_for(cs) if cs.exists() else None
    if not v: continue
    try: rt=parse_xaml(f)
    except Exception: continue
    for n in walk(rt):
        for k,val in n.attrs.items():
            for raw,path,src,mode in bindings(val):
                if src or not path: continue
                xaml_roots[v][roots(path)[0] if roots(path) else '']+=1
for vmtype,props in two_way.items():
    text=raw_text(vmtype)
    for p in sorted(props):
        fld=p[0].lower()+p[1:]
        cs_uses=len(re.findall(re.escape(p),text))+len(re.findall(re.escape(fld),text))
        xaml_uses=xaml_roots[vmtype].get(p,0)
        if cs_uses<=1 and xaml_uses<=1:
            add('FIELD-NEVER-USED',','.join(FILES.get(vmtype,['?'])).replace(str(ROOT)+'/',''),f'{vmtype}.{p}','حقل بيدخله المستخدم ومفيش حاجة بتقراه: لا حفظ ولا حساب ولا أمر','عالية')
for tname in list(BODY):
    if not tname.endswith('ViewModel'): continue
    body=BODY[tname]
    for m in re.finditer(r'\[RelayCommand([^\]]*)\][^;{]*?\b(\w+)\s*\([^)]*\)\s*(?:async\s*)?\{',body,re.S):
        s=m.end()-1; d=0; e=s
        for j in range(s,len(body)):
            if body[j]=='{': d+=1
            elif body[j]=='}':
                d-=1
                if d==0: e=j; break
        inner=strip_comments(body[s+1:e]).strip()
        if inner in ('','await Task.CompletedTask;','Task.CompletedTask;','return;'):
            add('EMPTY-COMMAND',','.join(FILES.get(tname,['?'])).replace(str(ROOT)+'/',''),f'{tname}.{m.group(2)}()','أمر مربوط وجسمه فاضي','عالية')

# --- commands whose CanExecute is a hard false
for tname in list(BODY):
    if not tname.endswith('ViewModel'): continue
    body=BODY[tname]
    for m in re.finditer(r'\[RelayCommand\(([^)]*CanExecute[^)]*)\)\][^;{]*?\b(\w+)\s*\(',body,re.S):
        cm=re.search(r'CanExecute\s*=\s*nameof\((\w+)\)',m.group(1))
        if not cm: continue
        can=cm.group(1)
        pm=re.search(r'(?:public|private|protected|internal)\s+bool\s+'+re.escape(can)+r'\s*(?:\([^)]*\))?\s*(?:=>|\{)',body)
        if not pm: continue
        seg=body[pm.end():pm.end()+120]
        if re.match(r'\s*(?:=>)?\s*\{\s*return\s+false\s*;\s*\}',seg) or re.match(r'\s*false\s*;',seg):
            add('ALWAYS-FALSE-CAN',','.join(FILES.get(tname,['?'])).replace(str(ROOT)+'/',''),f'{tname}.{m.group(2)}()',f'الزرار مربوط بأمر CanExecute بتاعه ({can}) بيرجع false دايمًا','عالية')
# --- empty click handlers
for f in SRC.rglob('*.xaml.cs'):
    txt=f.read_text(encoding='utf-8',errors='ignore')
    for m in re.finditer(r'private\s+(?:async\s+)?void\s+(\w+)\s*\([^)]*\)\s*\{',txt):
        s=m.end()-1; d=0; e=s
        for j in range(s,len(txt)):
            if txt[j]=='{': d+=1
            elif txt[j]=='}':
                d-=1
                if d==0: e=j; break
        inner=strip_comments(txt[s+1:e]).strip()
        if inner in ('','e.Handled = true;','e.Handled=true;'):
            add('EMPTY-HANDLER',str(f.relative_to(ROOT)),f'{m.group(1)}()','معالج ضغط فاضي — الزرار بيدوس ومفيش حاجة بتحصل','عالية')

reg_keys=set()
for f in (SRC/'AllamErp.Wpf/Navigation/Registrations').glob('*.cs'):
    m=re.search(r'Key\s*=>\s*"([^"]+)"',f.read_text(encoding='utf-8'))
    if m: reg_keys.add(m.group(1))
sb=(SRC/'AllamErp.Wpf/ViewModels/ShellViewModel.cs').read_text(encoding='utf-8')
side_keys=set(re.findall(r'(?<![A-Za-z])Screen\("([^"]+)"',sb))
for k in sorted(side_keys-reg_keys):
    add('SIDEBAR-NO-SCREEN','src/AllamErp.Wpf/ViewModels/ShellViewModel.cs',f'بند القائمة "{k}"','مفتاح في القائمة الجانبية مش مسجّل','عالية')
used=set()
for cs in SRC.rglob('*.cs'):
    t=cs.read_text(encoding='utf-8',errors='ignore')
    used|=set(re.findall(r'ScreenRequest\.(?:Set|Take|Peek)\("([^"]+)"',t))
    used|=set(re.findall(r'ShowScreen\("([^"]+)"',t))
    used|=set(re.findall(r'OpenScreenKey\s*=\s*"([^"]+)"',t))
    used|=set(re.findall(r'SectionShortcut\("([^"]+)"',t))
    used|=set(re.findall(r'SectionShortcut\(\s*"([^"]+)"',t))

used={k for k in used if '.' not in k}
for k in sorted(used-reg_keys):
    add('KEY-NO-SCREEN','src/AllamErp.Wpf',f'مفتاح "{k}"','كود بيطلب فتح شاشة بمفتاح مش مسجّل','عالية')

ERROR_KINDS = {
    'PARSE', 'DEAD-BUTTON', 'MISSING-PROP', 'CMD-NOT-ON-VM', 'CMD-NOT-ICOMMAND',
    'UNBOUND-FIELD', 'READONLY-BINDING', 'EMPTY-COMBO', 'EMPTY-TAB', 'ALWAYS-DISABLED',
    'EMPTY-COMMAND', 'EMPTY-HANDLER', 'ALWAYS-FALSE-CAN', 'SIDEBAR-NO-SCREEN', 'KEY-NO-SCREEN',
}
WARN_KINDS = {'FIELD-NEVER-USED'}

def load_baseline():
    rows = []
    if not BASELINE.exists():
        return rows
    for line in BASELINE.read_text(encoding='utf-8').splitlines():
        line = line.strip()
        if not line or line.startswith('#'):
            continue
        parts = [p.strip() for p in line.split('|')]
        if len(parts) >= 2:
            rows.append((parts[0], parts[1], parts[2] if len(parts) > 2 else ''))
    return rows

def excused(finding, baseline):
    for kind, path, where in baseline:
        if kind != finding['kind']:
            continue
        if path and path not in finding['file']:
            continue
        if where and where not in finding['where']:
            continue
        return True
    return False

def main():
    try:
        sys.stdout.reconfigure(encoding='utf-8', errors='replace')
    except Exception:
        pass
    baseline = load_baseline()
    errors = [f for f in findings if f['kind'] in ERROR_KINDS and not excused(f, baseline)]
    warnings = [f for f in findings if f['kind'] in WARN_KINDS and not excused(f, baseline)]

    print(f'xaml files: {len(xamls)} · registered screens: {len(reg_keys)}')
    print('counts:', dict(Counter(f['kind'] for f in findings)))
    for f in warnings:
        print(f"  تحذير {f['kind']}: {f['file']} · {f['where']} · {f['problem']}")
    for f in errors:
        loc = f"{f['file']}:{f['line']}" if f['line'] else f['file']
        print(f"  عيب {f['kind']}: {loc} · {f['where']} · {f['problem']} · {f['severity']}")
    print(f'errors: {len(errors)} · warnings: {len(warnings)} · baseline entries: {len(baseline)}')
    return 1 if errors else 0

if __name__ == '__main__':
    sys.exit(main())
