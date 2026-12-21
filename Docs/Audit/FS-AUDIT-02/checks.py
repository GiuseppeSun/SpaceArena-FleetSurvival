from scan import *
from math import isclose
root=P('Assets/Combat')
def get(k):return json.loads((root/'Resources'/(k+'.json')).read_text())
d=P('Docs/Design/FS-DESIGN-300.md').read_text().splitlines()
table=[[a.strip().replace(' ','').replace(',','.') for a in l.split('|')[1:-1]] for l in d if l.startswith('|')]
fleet=get('FleetHulls')
offers=re.findall(r'new\((\d+), (\d+), (\d+)\)',(root/'P3Workshop.cs').read_text())
assert len(offers)==len(fleet['ships'])==7
for i,h in enumerate(fleet['ships']):
 a,b,c,m,v,w=[table[j+i] for j in (2,11,20,29,38,47)]
 r=h['resources'];inst=h['installations']
 assert a[0]==h['hullClass']+h['name']==w[0] and b[0]==c[0]==m[0]==v[0]==h['name']
 assert list(map(int,a[1:4]))==[h['forwardSpeed'],r['maxHullHP'],r['maxShieldF']]
 assert list(map(int,a[4].split('×')))==[h['size'][j] for j in [2,0,1]]
 assert list(map(int,a[5].split('×')))==[h['gridWidth'],h['gridHeight']]
 assert list(map(float,b[2:]))==[r['shieldRecoveryDelaySeconds'],r['generatorPowerMW'],r['maxWeaponEnergyMJ']]
 assert float(b[1].split('/')[1])==r['shieldRecoveryFPerSecond']==float(b[1].split('%')[0])*r['maxShieldF']/100
 assert list(map(float,[m[1],*m[3:]]))==[h['accelerationTime'],h['turnTime'],h['massKilograms']/1000,h['angularRiseTime']]
 assert [float(x.strip('%'))/(100 if '%' in x else 1) for x in v[1:]]==[h[k] for k in ['lateralSpeed','reverseSpeed','lateralRatio','reverseRatio','brakeRatio']]
 assert tuple(w[1:])==offers[i]
 assert len(inst)==len({s['id'] for s in inst}) and sum(s['barrels'] for s in inst)==int(c[3])
 for s in inst:
  g=s['kind']=='Gimbal';k=s['calibre']
  assert s['degreesPerSecond']==({'S':180,'M':120,'L':60} if g else {'M':60,'L':30,'XL':10})[k]
  assert s['barrels']==(1 if g else {'M':1,'L':2,'XL':3}[k])
  assert s['coneHalfAngle']==30 if g else [s['azimuthLimit'],s['minimumElevation'],s['maximumElevation']]==[180,-20,70]
 print(h['name'],'05-А/Б и 06-А OK',len(inst),c[3])
s=fleet['stationaryBase']
assert s['gridWidth']==s['gridHeight']==16 and sum(m['count']*m['barrelsPerInstallation'] for m in s['provisionalInstallations'])==17
mods=get('P3EquipmentModules')['modules']
fx=[e for m in mods for e in m['permanent']+m['local']]
assert all(e['targetEffect'] in {v['id'] for v in fx} for m in mods for e in m['local'])
print('Доступные модули D', [m['id'] for m in mods if m['permanent'] and not m['conditions'] and not m['local']])
for m in mods:assert len({(c['x'],c['y']) for c in m['cells']})==len(m['cells'])
weapons=[w['id'] for k in ['P3DiagnosticWeapons','P3GuidedDiagnosticWeapons','P3FireWeapons'] for w in get(k)['weapons']]
assert len(weapons)==len(set(weapons))
print('Орудия',len(weapons))
eq=get('SurvivalEquipment');layouts=get('SurvivalLoadouts')['hulls']
assert eq['starterItem'] in [v['id'] for v in eq['items']]
assert all(x['hullId'] in [v['id'] for v in get('SurvivalHulls')['hulls']] for x in layouts)
assert any(x['presetId']==eq['starterPreset'] and eq['starterPosition'] in [v['id'] for v in x['weapons']] for x in layouts)
assert all(x['weaponProfile'] in [w['id'] for w in get('SurvivalWeapons')['weapons']] for x in eq['items'] if 'weaponProfile' in x)
for path,guid in re.findall(r'path: (.+)\n\s+guid: (\w+)',P('ProjectSettings/EditorBuildSettings.asset').read_text()):assert guid in P(path+'.meta').read_text()
for p in P('Assets').rglob('*'):
 if p.is_dir() and not P(str(p)+'.meta').exists():print('Нет meta каталога',p)
code='\n'.join(p.read_text() for p in root.glob('*.cs'))
for k in sorted(set(re.findall(r'Resources\.Load<\w+>\("([^"]+)"',code))):
 matches=[p for p in root.glob('Resources/'+k+'.*') if p.suffix!='.meta'];assert len(matches)==1; print('Resources',k,matches[0])
for p in P('Assets/StreamingAssets/Languages').glob('*.txt'):
 keys=[l.split('=',1)[0] for l in p.read_text().splitlines() if '=' in l]
 print(p,len(keys),'повторы',len(keys)-len(set(keys)))
 if p.stem=='ru':print('Нет RU для литералов', sorted(set(re.findall(r'\bT\("([^"]+)"',code))-set(keys)))
for name,v in json.loads(P('Packages/manifest.json').read_text())['dependencies'].items():
 assert json.loads(P('Packages/packages-lock.json').read_text())['dependencies'][name]['version']==v
print('Пакеты OK')
ru={x.split('=',1)[0] for x in P('Assets/StreamingAssets/Languages/ru.txt').read_text().splitlines()}
required={f'{a}{i}' for a,n in [('range',7),('layer',3),('key',25)] for i in range(n)}
required.update('help.'+x+y for x in 'flight commands plans industry rating campaign reward persistence'.split() for y in ('','.text'))
print('Составные ключи RU, отсутствуют',sorted(required-ru))
assert not required-ru
for path in ['Docs/Design/FS-OPEN-PARAMETERS.md','Docs/Design/FS-DESIGN-300-AUDIT-ADDENDUM.md']:
 print(path,len(re.findall(r'^\| OP-\d\d |^### C\d\d ',P(path).read_text(),re.M)))
seq=next(w for w in get('P3FireWeapons')['weapons'] if 'sequential' in w)
assert 'sequential ? 1 : gun.Count' in (root/'P3Rating.cs').read_text() and 'cost += weapon.Stats.ShotCostMJ' in (root/'P3WeaponRun.cs').read_text()
print('Модель расчёта FS-BUG-0031, 2 ствола и синтетическая ёмкость 450. D1',seq['costMJ'],'боевой дебет',seq['costMJ']*2)
