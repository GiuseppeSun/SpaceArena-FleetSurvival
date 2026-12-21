from scan import *
def read(p):return list(csv.reader(open(p,encoding='utf-8-sig')))[1:]
methods=read(out/'methods.csv');tests=read(out/'tests.csv')
def location(ref,test=False):
 if ref=='-':return 'Не установлен'
 if ref.startswith('!'):
  path,lines=ref[1:].split(':');assert len(P(path).read_text().splitlines())>=int(lines.split('-')[-1]),ref
  return ref[1:]
 key,line=re.fullmatch(r'(.+?)(\d+)',ref).groups();line=int(line)
 key=key.replace('@','FleetHullArena.')+('Tests' if test else '')
 rows=[r for r in (tests if test else methods) if P(r[0]).stem in [key,'P3'+key] and int(r[3])<=line<=int(r[4])]
 if not rows:
  raise ValueError(ref)
 p,cls,m,a,b,*_=min(rows,key=lambda x:int(x[4])-int(x[3]))
 return f'{p}:{a}-{b} {cls}.{m}'
def loc(s):return ' • '.join(location(x) for x in s.split(','))
if __name__=='__main__':
 for i,l in enumerate((out/'decisions.txt').read_text().splitlines()):
  s,x,t,r=l.split(' ',3);loc(x);location(t,True)
