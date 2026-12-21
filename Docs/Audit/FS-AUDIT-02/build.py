from refs import *
design=read('Docs/Design/FS-TRACEABILITY.csv')
ids=[f'{i:02}.{j:02}' for i in range(1,11) for j in range(1,31)]
assert [r[0] for r in design]==ids
doc=P('Docs/Design/FS-DESIGN-300.md').read_text().splitlines()
dec=(out/'decisions.txt').read_text().splitlines()
assert len(dec)==300
bugs=[];index=defaultdict(list)
def bug(i):return 'FS-BUG-%04d'%int(i)
for n,row in enumerate((out/'findings.txt').read_text().splitlines(),1):
 meta,title,steps,fact,expect,why,impact,fix,criterion=row.split('|')
 priority,proof,phase,sub,links,source,dep=meta.split()
 for id in links.split(','):
  assert id in ids
  index[id].append(bug(n))
 proof=dict(C='CONFIRMED',L='LIKELY',P='POTENTIAL',R='REQUIRES_RUNTIME_CHECK')[proof]
 evidence='isolated.txt + статический анализ' if n in [2,3,4,5,18] else 'статический анализ'
 bugs.append([bug(n),title,sub.replace('_',' '),links,'P'+priority,proof,loc(source),fact,expect,why,steps,impact,evidence,fix,criterion,bug(dep) if dep!='-' else '—','FIX-'+phase])
save('FS-BUG-REGISTER','ID|Название|Подсистема|Решения|Приоритет|Уверенность|Путь и метод|Факт|Ожидание|Причина|Воспроизведение|Последствия|Основание|Исправление|Регрессия|Зависит от|Этап',bugs)
road=['# Очерёдность исправлений','Сначала сохранить воспроизводящие примеры на копиях. Для LIKELY, POTENTIAL и REQUIRES_RUNTIME_CHECK первое действие — подтвердить расхождение. При отрицательном результате приложить протокол и закрыть гипотезу без изменения игры. Область каждой задачи ограничена указанными методами и их тестами. Изменения формата, баланса и контрактов согласовать отдельно.']
reg=['# Регрессия FS-AUDIT-02','Все сценарии ниже требуют повторной проверки после исправлений. Текущий Unity-статус каждого — **NOT RUN**. Пробы .NET до исправлений приведены в isolated.txt. В каждом случае фиксировать ревизию, входы, seed, тик, журнал, ожидаемое и измеренное значение. Использовать отдельные копии профиля.']
for phase,title in zip('ABC',['до первой играбельной сборки','после первого полного прохождения','отложенные работы']):
 road.append(f'## FIX-{phase} · {title}')
 for b in sorted(bugs,key=lambda b:b[4]):
  if b[-1][-1]!=phase:continue
  road.append(f'### {b[0]} · {b[1]} ({b[4]})\n\n{b[13]}. Зависимости — {b[15]}.\n\n{b[6]}\n\n**Приёмка** — {b[14]}.')
  reg.append(f'### {b[0]} · {b[2]} · {b[16]}\n\n{b[10]}. {b[14]}.')
(out/'FS-FIX-ROADMAP.md').write_text('\n\n'.join(road)+'\n')
(out/'FS-REGRESSION-PLAN.md').write_text('\n\n'.join(reg)+'\n\n'+(out/'unity.txt').read_text())
adds={}
def amend(labels,txt):
 for key in labels.split():adds[key]=adds.get(key,'')+' '+txt
amend('05.06 05.07 05.21 02.11 01.19','C03 — заряд в Ф.')
amend('03.18 03.27 05.11 05.12 05.13 05.20 05.30 02.13','C04 — широкая фаза по границам, точная по коллайдерам, зазор 250 м.')
amend('01.21 06.03 06.04 08.03 08.07 08.14 08.21','C05 и D1-PROVISIONAL-1 — постоянный BR до Freeze, целые Units, округление AwayFromZero.')
amend('06.28 07.09 07.14 07.15','C06 — суммировать фактические вложения один раз, сырьё отдельно.')
amend('01.23 01.25 06.10 06.14 06.15 08.20','C07 — резерв с начала, готовый ждёт на линии.')
amend('07.24 07.29 08.01 08.12 08.24 08.29','C08 — приоритет гибели базы до победы, сохранение победы после, одна выплата в конце.')
amend('04.05 04.12 04.14 04.17 02.28 02.29 10.10','C09 — политика по модели, все управляемые и отдельные состояния действий.')
amend('08.04','E1 конкретизирует допуск для обычных волн. Для боссов проверить трактовку.')
amend('10.02 10.03 10.19','C01 — P2-11 принят. C02 — эксперименты отдельно.')
amend('09.02 09.03 09.04 09.05 09.11 09.25 09.26 09.27 09.30 10.23','FS-P3-G1-G4-SPEC §G1, 20.12.2026.')
amend('09.06 09.07 09.08 09.09 09.10 04.17','FS-P3-G1-G4-SPEC §G2, 20.12.2026.')
amend('01.28 01.29 09.14 09.15 09.16 09.17 09.18','FS-P3-G1-G4-SPEC §G3, 20.12.2026.')
amend('09.12 09.13 09.28 09.29 10.17','FS-P3-G1-G4-SPEC §G4, 20.12.2026.')
statuses=dict(C='CONFORMING',P='PARTIAL',U='UNVERIFIED',M='MISSING',X='CONTRADICTORY',D='DEFERRED',S='SUPERSEDED')
trace=[];coverage=[]
isolated=(out/'isolated.txt').read_text()
direct=set('01.01 01.02 01.03 01.04 01.08 01.09 01.10 01.11 01.12 01.13 01.14 01.16 01.17 01.19 01.22 01.23 01.25 01.26 01.27 01.30 02.02 02.03 02.04 02.05 02.06 02.07 02.08 02.11 02.13 02.14 02.16 02.17 02.18 02.19 02.20 02.21 02.22 02.23 02.24 02.25 02.26 02.27 02.28 02.29 02.30 03.04 03.05 03.06 03.07 03.09 03.10 03.11 03.15 03.16 03.18 03.19 03.20 03.21 03.22 03.23 03.24 03.25 03.26 03.27 03.28 03.29 03.30 04.01 04.08 04.13 04.18 04.19 04.28 05.03 05.04 05.05 05.07 05.08 05.10 05.12 05.13 05.14 05.15 05.20 05.21 05.22 05.23 05.24 05.25 05.26 05.30 06.05 06.10 06.14 06.15 06.20 06.25 06.28 07.09 07.10 07.14 07.15 07.17 07.29 08.04 08.06 08.17 08.18 08.20 08.25 08.26 08.27 08.29 08.30 10.22'.split())
for r,l in zip(design,dec):
 id,line,title,req=r[:4]
 assert doc[int(line)-1].startswith(id) and req in doc[int(line)-1]
 s,x,t,risk=l.split(' ',3);obs,probe=risk.split('|')
 if id in ['10.16','10.25']:x='!Docs/Design/FS-DESIGN-300.md:'+line+x.split(':1',1)[1]
 link=location(t,True);code=loc(x)
 iso=link!='Не установлен' and 'PASS '+link.split()[-1]+' ' in isolated
 now='Связанный метод .NET 8 PASS' if iso else 'Только статическая сверка'
 if id in ['07.27','04.16','04.09','08.17','07.30']:now+=' + контрпример isolated.txt'
 hist='Нет адресного протокола'
 if iso:hist='FS-P3-F-SPEC.md:29, исторический набор D/E/F'
 elif t!='-':
  if t.startswith(('FleetMedia','Pilot87','Pilot115','Pilot169')):hist='G1/G2–G4/G5–G6, маршрут в Docs/Reports, результат не установлен'
  elif t.startswith(('Ai','Maneuver','Tactical','FleetGroups','Pilot')):hist='PROJECT_STATE.md:45–50, исторический набор C'
  elif t.startswith('Rating'):hist='PROJECT_STATE.md:51, D1'
  elif not t.startswith(('Outfitting','ProjectConfiguration','ObserverCamera')):hist='PROJECT_STATE.md:35–44, исторический набор B'
 band='Прямой аспект' if id in direct and t!='-' else 'Смежный' if t!='-' else 'Не установлен'
 if id.startswith('10.') and t=='-':band='Процесс / документы'
 limitation={'C':'Сквозное поведение текущей сборки не подтверждено','P':obs,'X':obs,'U':'Нужен протокол или решение владельца','M':'В проверенном пути реализации нет','D':'За текущим объёмом P3'}[s]
 if bug(7) in index[id] and id[:2] in ('01','02','05'):limitation='Механизм стенда B не доступен полностью в штатном ассортименте D'
 defect=', '.join(index[id]) or '—'
 trace.append([id,'FS-DESIGN-300.md:'+line,title+' '+req,req+adds.get(id,''),obs,code,link,hist,now,statuses[s],limitation,probe,defect,r[7]])
 target=next((v[14] for v in bugs if v[0] in index[id]),req)
 coverage.append([id,band,link,now,'NOT RUN',hist,probe,target,defect])
save('FS-TRACEABILITY-300','ID|Источник|Исходное решение|Действующее требование и уточнения|Механизм или разрыв|Свидетельство|Связанный тест|История по набору|Текущая проверка|Статус|Ограничение|Допроверка владельца или Unity|Дефекты|Старая привязка OP и задач',trace)
save('FS-TEST-COVERAGE','ID|Глубина связи|Метод и строки|Облако|Unity|Исторический контекст|Дополнительный сценарий|Ожидаемое по решению или критерию дефекта|Дефекты',coverage)
for f in out.glob('*.csv'):
 with f.open(encoding='utf-8-sig') as file:
  rows=list(csv.reader(file,strict=True));assert len(set(map(len,rows)))==1,f
for rows in [read(out/'FS-TRACEABILITY-300.csv'),read(out/'FS-TEST-COVERAGE.csv')]:
 assert [x[0] for x in rows]==ids and all(all(x) for x in rows)
assert len({b[0] for b in bugs})==len(bugs) and {b[0] for b in bugs}=={v for a in index.values() for v in a}
for b in bugs:
 assert b[-2]=='—' or b[-2] in [v[0] for v in bugs if v[0]<b[0]]
 for name in ['FS-FIX-ROADMAP','FS-REGRESSION-PLAN']:assert (out/(name+'.md')).read_text().count('### '+b[0]+' ')==1
lines=['Контроль '+sha,'Уникальные исходные решения 300/300. Обе матрицы содержат одинаковые ID.','Дефекты '+str(len(bugs))]
for rows,i,keys in [(trace,9,statuses.values()),(bugs,4,['P'+str(i) for i in range(5)]),(bugs,5,['CONFIRMED','LIKELY','POTENTIAL','REQUIRES_RUNTIME_CHECK']),(bugs,16,['FIX-A','FIX-B','FIX-C']),(coverage,1,sorted({r[1] for r in coverage}))]:
 c=Counter(r[i] for r in rows);assert sum(c[k] for k in keys)==len(rows)
 lines.append(' · '.join(f'{k} {c[k]}' for k in keys))
lines.append('Строк со связанным методом .NET '+str(sum('PASS' in r[3] for r in coverage)))
stats='\n\n'.join(lines)
print(stats)
for f in ['REPORT','SUMMARY']:
 src=out/(f+'.txt')
 if src.exists():(out/('FS-AUDIT-02-'+f+'.md')).write_text(src.read_text().replace('@@',stats))
