# Локальные проверки Fleet Survival

Требуются Windows x64, PowerShell 5.1 или новее, Git и активированный Unity Editor с поддержкой сборки Windows Mono. Скрипт сверяет версию и ревизию редактора с `ProjectSettings/ProjectVersion.txt`. Перед запуском закройте редактор этой копии проекта. При первом запуске из чистого клона Unity импортирует ассеты и пакеты.

Полный цикл из корня репозитория

```powershell
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\Tools\Run-ProjectChecks.ps1
```

Полный цикл начинает с проверки каталогов. Для отдельного запуска укажите `-Mode Catalogs`, `-Mode Tests`, `-Mode EditMode`, `-Mode PlayMode` или `-Mode Build`.

```powershell
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\Tools\Run-ProjectChecks.ps1 -Mode Build -UnityPath 'D:\Unity\6000.3.28f1\Editor\Unity.exe' -OutputPath 'D:\Fleet Survival results'
```

При стандартной установке Unity Hub путь к редактору определяется автоматически. По умолчанию результаты пишутся в `TestResults/ProjectChecks`. Относительный `-OutputPath` разрешается от текущего каталога PowerShell. Каждый запуск получает отдельную папку. Таймаут каждого этапа Unity по умолчанию составляет 30 минут. При необходимости задайте `-TimeoutMinutes`.

В папке запуска находятся `Summary.md`, `Summary.json`, журналы Unity и XML выполненных наборов. Сводка содержит SHA, признак локальных изменений и отдельный список тестов с явным `Ignore`. Сборка использует Win64 Mono Release-профиль `BuildP3C5`. Запускайте `Windows-x64/FleetSurvival.exe` вместе со всем содержимым папки `Windows-x64`. Ключ `-fleet-hulls` открывает диагностику корпусов и подсистем. Сочетания `-fleet-hulls -fleet-b7-demo` и `-fleet-hulls -fleet-b7-demo surface` открывают подготовленные сценарии B7 в паузе. Параметр `-fleet-b8-demo` принимает `pulse`, `continuous`, `charged` или `mixed`, `-fleet-b9-demo` принимает `grid` или `mixed`, `-fleet-c1-demo` принимает `targeting`, `retreat`, `mixed`, `range` или `concentration`. Аргумент `-fleet-c2-demo` открывает сценарии манёвров. [Ручная проверка C2](../Docs/Reports/FS-P3-C2-REPORT.md) · [Ручная проверка B9](../Docs/Reports/FS-P3-B9-REPORT.md) · [Ручная проверка C1](../Docs/Reports/FS-P3-C1-REPORT.md)

Сценарии очередей открываются через `-fleet-hulls -fleet-c3-demo <queue|move|follow|protect|retreat|mixed>`. `Test-P3C3Player.ps1 -RunDirectory <каталог>` проверяет маркеры и ошибки Player в каталоге, содержащем `Windows-x64`. Ключ `-Screenshots` также сохраняет снимки окон 1600×900. `Measure-P3C3.ps1 -CandidatePlayer <exe> -BaselinePlayer <exe> -Results <каталог>` чередует контрольные прогоны C2/C3 и профилирует очереди. [Ручная проверка и измерения C3](../Docs/Reports/FS-P3-C3-REPORT.md)

В режиме `Catalogs` подробная диагностика находится в `Catalogs.log`. [Формат каталогов](../Docs/FleetSurvival/FS-P3-B1-CATALOGS.md).

Сценарии групп открываются через `-fleet-hulls -fleet-c4-demo <formation|orders|flagship|individual|retreat|replenishment|mixed>`. Вызовите `Test-P3C4Player.ps1 -RunDirectory <каталог>` для семи маркеров и журналов или добавьте `-Screenshots` для снимков 1600×900. `Measure-P3C4.ps1 -CandidatePlayer <exe> -BaselinePlayer <exe> -Results <каталог>` повторяет конфигурации C3 и выполняет отдельные нагрузки C4. [Стенд и сценарии приёмки](../Docs/Reports/FS-P3-C4-REPORT.md)

Для C5 используйте `-fleet-hulls -fleet-c5-demo <flight|weapons|transitions|retreat|groups|focus|mixed>`. `Test-P3C5Player.ps1 -RunDirectory <каталог>` проверяет семь сценариев, включая полный цикл `mixed` через `-fleet-c5-verify`. Для снимков добавьте `-Screenshots`. `Measure-P3C5.ps1 -CandidatePlayer <exe> -BaselinePlayer <exe C4> -Results <каталог>` повторяет четыре нагрузки и измеряет исполнитель управления и визуальный цикл. Для счётчиков памяти соберите `FleetSurvival.Editor.GunWindowsBuild.BuildP3C5Memory`, затем передайте путь к этому Player в `-MemoryPlayer`. [Сценарии приёмки C5](../Docs/Reports/FS-P3-C5-REPORT.md)

В ветке Combat Preview чистый A3 собирает Win64 Mono Release через `BuildCombatPreview`. Для проверки распакованного Player используйте `Test-CombatPreviewPlayer.ps1 -Player '<путь к FleetSurvival.exe>' -OutputPath '<каталог результатов>'`. Ключ `-Profile` выполняет четыре нагрузочных прогона. Для счётчика аллокаций укажите Player из `BuildCombatPreviewMemory` и добавьте `-Memory`. [Combat Preview](../Docs/Reports/FS-COMBAT-PREVIEW-01-REPORT.md)

Код `0` означает успех всех запрошенных этапов. При ошибке код ненулевой, сводка указывает этап, а следующие этапы не запускаются. Проверьте код через `$LASTEXITCODE`. Нагрузочные испытания запускаются отдельными командами проекта.
