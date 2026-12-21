from refs import *
links="""@Battle125,PilotRun255
@Battle241,@Hud200
G1Options150,@Battle219
G1Options67,@Options8
@Command82,@Layers10
@Layers10,@Command274
@Layers10,@Command228
FleetGroups.Save70,@Saves256
@Fitting19,Outfitting76
Workshop.Refit27,Outfitting154
@Fitting223,Workshop.Recycling17
Workshop.Yard49,@Workshop213
@Waves344,@Report194
WaveRun75,Progress50
@Report154,@Report34
@Report216
@Rendering52
@Rendering52,@Fitting19
@Show261,@Rendering117
@Show320,@Show302
FleetMedia65,@Show335
@Rendering24,@Battle244
@Show157,@Rendering254
FleetSound129,@Rendering254
FleetSound129
FleetSound152
FleetSound152,@Options8
@MediaCheck11
@Saves256,@Show100
@MediaCheck11,@Show142
FleetMedia25,FleetSound30""".splitlines()
rows=[]
for f in ['FS-P3-G1-G4-SPEC','FS-P3-G5-G6-SPEC']:
 for i,l in enumerate(P('Docs/Design/'+f+'.md').read_text().splitlines(),1):
  if re.match(r'^\| G\d?-\d\d ',l):
   a=l.split('|');key=a[1].strip()
   rows.append([key,f+'.md:'+str(i),a[-2].strip(),loc(links[len(rows)]),'U09' if len(rows)<16 else 'U10','NOT RUN'])
assert len(rows)==len(links)==len({r[0] for r in rows})==31
save('G-checks','ID|Источник|Сценарий|Код|Маршрут|Unity',rows)
