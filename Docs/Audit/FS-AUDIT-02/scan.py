from pathlib import Path as P
from collections import Counter,defaultdict
import csv,json,re,subprocess,hashlib,shutil,os,zipfile,importlib.metadata
from tree_sitter import Language,Parser
import tree_sitter_c_sharp
out=P(__file__).resolve().parent
os.chdir(out.parents[2])
sha='fa891fb83c0e6fe1ebdb54bbba9937bca5a531df'
def git(*a):return subprocess.check_output(['git',*a],text=True).strip()
def save(name,head,rows):
 with (out/(name+'.csv')).open('w',encoding='utf-8-sig',newline='') as f:
  w=csv.writer(f,lineterminator='\n');w.writerow(head.split('|'));w.writerows(rows)
if __name__=='__main__':
 assert not git('diff','--name-only',sha,'--','Assets','Packages','ProjectSettings','Docs/Design')
 paths=list(map(P,git('ls-tree','-r','--name-only',sha).splitlines()))
 print(sha,git('show','-s','--format=%s',sha))
 print('Инструменты',[(s,shutil.which(s)) for s in 'Unity unity-editor mono dotnet csc pwsh python'.split()])
 for package in ('tree-sitter','tree-sitter-c-sharp'):print(package,importlib.metadata.version(package))
 print(P('ProjectSettings/ProjectVersion.txt').read_text(),P('Packages/manifest.json').read_text())
 print(Counter(p.suffix for p in paths))
 (out/'history.txt').write_text(git('log','--format=%h %ad %s','--date=short',sha)+'\n')
 parser=Parser(Language(tree_sitter_c_sharp.language()))
 meta=defaultdict(list);refs=defaultdict(set);asm={};docs=[];tests=[];methods=[];files=[];catalog=[]
 def walk(n,cls=''):
  if n.type in ('class_declaration','struct_declaration','record_declaration'):cls=n.child_by_field_name('name').text.decode()
  if n.type in ('method_declaration','constructor_declaration','property_declaration'):
   body=n.text.decode();name=n.child_by_field_name('name').text.decode()
   loc=[p,cls,name,n.start_point.row+1,n.end_point.row+1]
   methods.append(loc+[len(re.findall(r'\bnew\b',body)),len(re.findall(r'\.(?:Where|Select|Any|OrderBy|ToArray|ToList|FirstOrDefault|Sum|Count)\(',body))])
   if '/Tests/' in str(p) and re.search(r'\[(?:UnityTest|Test(?:Case(?:Source)?)?)\b',body):
    tests.append(loc+[body.count('Assert.'),hashlib.sha256(re.sub(r'\s+','',n.child_by_field_name("body").text.decode()).encode()).hexdigest()[:16],next((l.strip() for l in body.splitlines() if 'Assert.' in l),'—')])
   return
  for c in n.named_children:walk(c,cls)
 def unique(pairs):
  assert len(dict(pairs))==len(pairs),p
  return dict(pairs)
 for p in paths:
  b=p.read_bytes();s=b.decode('utf-8-sig','replace');ext=p.suffix
  files.append([p,len(b),len(s.splitlines()),hashlib.sha256(b).hexdigest()])
  if ext=='.md':
   for i,l in enumerate(s.splitlines(),1):
    if re.search(r'^#|утвержд|ACCEPTED|PASS|NOT RUN|отложен|не провер|ограничен|заменено|согласован',l,re.I):docs.append([p,i,l.rstrip()])
  if ext=='.zip':
   with zipfile.ZipFile(p) as z:print(p,'CRC',z.testzip(),len(z.namelist()))
  if ext=='.csv':
   rows=list(csv.reader(s.splitlines(),strict=True));print(p,len(rows),Counter(map(len,rows)))
  if ext=='.cs':
   r=parser.parse(b).root_node
   if r.has_error:print('AST ERROR',p)
   walk(r)
  if ext in ('.json','.asmdef'):
   d=json.loads(s,object_pairs_hook=unique,parse_constant=lambda x:1/0)
   if ext=='.asmdef':asm[d['name']]=(p,d.get('references',[]))
   for key,val in d.items():
    if isinstance(val,list):
     ids=[v['id'] for v in val if isinstance(v,dict) and 'id' in v]
     catalog.append([p,key,len(val),len(ids),len(set(ids)),','.join(map(str,ids))])
     if len(ids)!=len(set(ids)):print('повтор ID',p,key)
  if ext=='.meta':
   m=re.search(r'^guid: (\w+)',s,re.M);assert m and len(m[1])==32,p
   meta[m[1]].append(str(p)[:-5])
   if not P(str(p)[:-5]).exists():print('orphan',p)
  elif str(p).startswith('Assets/') and not P(str(p)+'.meta').exists():print('no meta',p)
  if ext in ('.unity','.asset','.mat','.prefab','.asmdef','.renderPipeline','.meta'):
   for g in re.findall(r'(?:guid: |GUID:)([a-f0-9]{32})',s):refs[g].add(str(p))
 assert all(len(v)==1 for v in meta.values())
 print('meta',len(meta),'GUID вне Assets',len(refs.keys()-meta.keys()))
 save('guid','GUID|Объект или внешний GUID|Файлы',[[g,meta.get(g,['?'])[0],','.join(sorted(v))] for g,v in refs.items()])
 graph={k:[meta.get(x[5:], [x])[0] if x.startswith('GUID:') else x for x in v] for k,(p,v) in asm.items()}
 print(graph)
 def check(k,stack):
  assert k not in stack,stack
  for v in graph.get(k,[]):check(v,stack+[k])
 for k in graph:check(k,[])
 for name,h,r in [('inventory','Путь|Байт|Строк|SHA256',files),('sources','Источник|Строка|Контекст',docs),('methods','Путь|Тип|Метод|От|До|new|Запросы',methods),('tests','Путь|Тип|Тест|От|До|Assert|Отпечаток|Первая проверка',tests),('catalog','Путь|Коллекция|Размер|ID|Уникальных|Состав',catalog)]:
  save(name,h,r);print(name,len(r))
 print(Counter(str(t[0].parent) for t in tests),'без прямого Assert',sum(not t[5] for t in tests),'повтор тела',[k for k,v in Counter(t[6] for t in tests).items() if v>1])
