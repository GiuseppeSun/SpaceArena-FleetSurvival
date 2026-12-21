from refs import *
trace=read(out/'FS-TRACEABILITY-300.csv');cov=read(out/'FS-TEST-COVERAGE.csv');bugs=read(out/'FS-BUG-REGISTER.csv')
ids=[f'{i:02}.{j:02}' for i in range(1,11) for j in range(1,31)]
assert [r[0] for r in trace]==[r[0] for r in cov]==ids
assert len(set(b[0] for b in bugs))==len(bugs)
validation=(out/'validation.txt').read_text().strip()
for kind in ['REPORT','SUMMARY']:
 t=(out/f'FS-AUDIT-02-{kind}.md').read_text()
 assert validation in t and '@@' not in t
 for path in re.findall(r'\]\(([^)]+)\)',t):assert (out/path).exists(),path
for matrix,col in ((trace,9),(cov,1),(bugs,4),(bugs,5),(bugs,16)):
 for k,v in Counter(r[col] for r in matrix).items():assert f'{k} {v}' in validation
for r,c in zip(trace,cov):
 assert r[6]==c[2] and r[12]==c[8]
 assert set(re.findall('FS-BUG-....',r[12]))=={b[0] for b in bugs if r[0] in b[3].split(',')}
 if 'PASS' in c[3]:assert 'PASS '+c[2].split()[-1]+' ' in (out/'isolated.txt').read_text()
assert len(re.findall('^PASS ',(out/'isolated.txt').read_text(),re.M))==26
assert len(read(out/'G-checks.csv'))==31 and all(x[-1]=='NOT RUN' for x in read(out/'G-checks.csv'))
assert not any('AST ERROR' in l for l in (out/'scan.txt').read_text().splitlines())
assert len(read(out/'tests.csv'))==483
assert not git('diff','--name-only',sha,'--','.',':(exclude)Docs/Audit/FS-AUDIT-02/**')
print('OK 300 уникальных ID × 2, статусные суммы, связи дефектов, 31 сценарий G, 26 случаев .NET, ссылки отчётов, область изменений')
