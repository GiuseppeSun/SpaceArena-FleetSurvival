# Как повторить проверку

Ветка audit/fs-post-implementation добавляет только Docs/Audit/FS-AUDIT-02. Из корня репозитория проверить исходную точку и перейти в папку аудита.

```bash
git rev-parse main
git log -15 --oneline fa891fb83c0e6fe1ebdb54bbba9937bca5a531df
git ls-remote origin HEAD refs/heads/main refs/heads/feature/fs-vfx-overhaul
git diff --name-only fa891fb83c0e6fe1ebdb54bbba9937bca5a531df HEAD
cd Docs/Audit/FS-AUDIT-02
python -m pip install tree-sitter==0.27.0 tree-sitter-c-sharp==0.25.0
export PYTHONDONTWRITEBYTECODE=1
set -eo pipefail
python scan.py | tee scan.txt
python checks.py | tee checks.txt
```

При первом обследовании Unity, mono, dotnet, csc, pwsh отсутствовали в PATH. SDK установлен вне репозитория. Следующий блок предполагает отдельный рабочий каталог Linux x64 и доступ к официальным дистрибутивам.

```bash
export AUDIT_TMP="$(mktemp -d)"
mkdir "$AUDIT_TMP/sdk"
curl -fsSL https://builds.dotnet.microsoft.com/dotnet/Sdk/8.0.408/dotnet-sdk-8.0.408-linux-x64.tar.gz | tar xz -C "$AUDIT_TMP/sdk"
export PATH="$AUDIT_TMP/sdk:$PATH"
curl -fsSL https://api.nuget.org/v3-flatcontainer/nunit/3.14.0/nunit.3.14.0.nupkg -o "$AUDIT_TMP/n.zip"
unzip -qo "$AUDIT_TMP/n.zip" lib/netstandard2.0/nunit.framework.dll -d "$AUDIT_TMP"
export NUNIT="$AUDIT_TMP/lib/netstandard2.0/nunit.framework.dll"
bash isolated.sh | tee isolated.txt
python extra.py
python build.py | tee validation.txt
python verify.py
```

isolated.sh копирует классы в новый временный каталог, выделяет FrozenRating по строкам и использует probes.txt как точку входа. Пробные профили не размещаются в каталоге игры. Для повторной сборки матриц достаточно сохранённого isolated.txt. В decisions.txt одна строка на ID в порядке исходной матрицы. Коды C/P/M/X/U/D/S раскрыты в build.py. @ означает FleetHullArena, префикс P3 и суффикс Tests могут опускаться. В refs.py номера точек разворачиваются по AST в пути, имена типов и полные интервалы методов. В findings.txt сохраняются выводы рецензента, в unity.txt дополнительные проверки. Эти данные и тексты REPORT.txt, SUMMARY.txt задаются вручную. Генератор не выводит соответствие из количества совпадений. В scan.txt список инструментов зависит от PATH конкретного повтора.

Проверка VFX в исходной сессии — `git fetch origin ba0ea12fbdbbfbae61d789afcfb157c9fe53f799` вернула `fatal: remote error: upload-pack: not our ref ba0ea12fbdbbfbae61d789afcfb157c9fe53f799`. До создания материалов поиск `find /workspace -name '*.bundle'` не дал результатов.
