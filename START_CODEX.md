# Начало работы

1. Убедитесь, что открыли отдельный репозиторий `GiuseppeSun/SpaceArena-FleetSurvival`, и проверьте рабочее дерево через `git status --short --branch`.
2. Прочитайте [PROJECT_STATE.md](PROJECT_STATE.md), [BACKLOG.md](BACKLOG.md) и задание текущего этапа.
3. Откройте проект в Unity 6000.3.28f1 (8f082d2fe476). Дождитесь импорта пакетов и компиляции. Активная цель — Windows x64.
4. Для проверки камеры откройте `Assets/Scenes/CameraTestArena.unity` и запустите Play Mode. [Управление камерой](REPORTS/FS-CAM-001-controls.md)
5. Для проверки импорта на другом компьютере клонируйте приватный репозиторий с авторизацией GitHub и откройте клон в той же версии Unity. Редактор создаст собственную Library.

## Тесты и сборка Windows

Для полного локального цикла FS-P3-A3 используйте [Run-ProjectChecks](Tools/Run-ProjectChecks.md).

В Unity откройте **Window → General → Test Runner**. Выполните тесты сборки `FleetSurvival.EditMode.Tests` на вкладке **EditMode** и `FleetSurvival.PlayMode.Tests` на вкладке **PlayMode**. Для пакетного запуска закройте редактор проекта и выполните из корня проекта в PowerShell.

```powershell
$project = (Get-Location).Path
$unity = 'C:\Program Files\Unity\Hub\Editor\6000.3.28f1\Editor\Unity.exe'
$results = Join-Path $project 'TestResults\FS-CAM-001'
$logs = Join-Path $project 'Logs\FS-CAM-001'
New-Item -ItemType Directory -Force -Path $results, $logs | Out-Null

foreach ($mode in @('EditMode', 'PlayMode')) {
    & $unity -batchmode -nographics -projectPath "$project" -buildTarget Win64 -runTests -testPlatform $mode -assemblyNames "FleetSurvival.$mode.Tests" -testResults "$results\$mode.xml" -logFile "$logs\$mode.log" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "$mode failed. Exit code $LASTEXITCODE." }
}

& $unity -batchmode -nographics -quit -projectPath "$project" -buildTarget Win64 -executeMethod FleetSurvival.Editor.WindowsSmokeBuild.BuildCameraTestArena -logFile "$logs\Build.log" | Out-Null
if ($LASTEXITCODE -ne 0) { throw "Build failed. Exit code $LASTEXITCODE." }
```

Результат — `Builds/FS-CAM-001/Windows-x64/FleetSurvival.exe`. Храните EXE рядом с остальными файлами сборки. Чтобы собрать прежний пустой Smoke Player, передайте `-executeMethod FleetSurvival.Editor.WindowsSmokeBuild.Build`. Его результаты сохраняются отдельно в `Builds/FS-PRE-05/Windows-x64/`.

## Утверждённая документация Fleet Survival

Главная точка входа — [FS-START_HERE.md](Docs/FleetSurvival/FS-START_HERE.md). INT-00–07 и FS-PRE-00–05 приняты владельцем. FS-CAM-001 принят, система камер заморожена. Актуальные спецификации — rev.2.0; границы INT-05, дорожная карта INT-06 и комплект INT-07 — rev.1.0. Исторические статусы внутри комплекта сохранены побайтово.

Приоритет: явные поздние решения владельца действуют в затронутой части; принятые спецификации rev.2.0 определяют целевую концепцию, INT-05 ограничивает объём версий, INT-06 задаёт последовательность и будущие проверки. При противоречии остановите затронутую работу до решения владельца.

FS-DOCSYNC — ACCEPTED владельцем 26 ноября 2026 года. Владелец согласовал техническую карточку FS-P0-01 rev.1.0 и разрешил её реализацию. [Отчёт о синхронизации](REPORTS/FS-DOCSYNC.md). First Contact v0.1 завершён и заморожен.

FS-P0-01 принят владельцем 26 ноября 2026 года. Автоматизированные испытания 64/64 PASS, ручная приёмка 5/5 PASS. Владелец утвердил карточку FS-P0-02 rev.1.0 и разрешил её реализацию. [Результаты, пути проверки и сборка FS-P0-01](REPORTS/FS-P0-01.md).

## Стенд движения FS-P0-02

Откройте `Assets/Scenes/MovementTestArena.unity` и запустите Play Mode. В Player сцена открывается по умолчанию. Для наблюдения выберите корпус через Tab и нажмите F. Удерживайте I для основной тяги, B для торможения, Space для паузы, R для нового забега. [Полное управление, критерии ручной приёмки и измерения](REPORTS/FS-P0-02.md).

Для пакетной проверки используйте команды выше с каталогами `TestResults/FS-P0-02` и `Logs/FS-P0-02`. Для сборки стенда вызовите Unity с `-executeMethod FleetSurvival.Editor.MovementWindowsBuild.Build`. Результат — `Builds/FS-P0-02/Windows-x64/FleetSurvival.exe`.

FS-P0-02 принят владельцем. Автоматизированные испытания 85/85 PASS, ручная приёмка 9/9 PASS. Реализация FS-P0-03 по карточке rev.1.0 разрешена.

## Стенд боевых ресурсов FS-P0-03

Откройте `Assets/Scenes/CombatResourceTestArena.unity` и запустите Play Mode. Выберите живой корабль ЛКМ или Tab. Панель позволяет применить слабый, сильный или смертельный удар, списать 30 Дж и запустить сценарии тарана и корабля без щита. Space ставит стенд на паузу, R начинает новый забег. [Измерения и ручная приёмка](REPORTS/FS-P0-03.md).

Для пакетной проверки подставьте в команды выше каталоги `TestResults/FS-P0-03` и `Logs/FS-P0-03`. Для сборки вызовите `-executeMethod FleetSurvival.Editor.CombatWindowsBuild.Build`. Результат — `Builds/FS-P0-03/Windows-x64/FleetSurvival.exe`. Владелец принял FS-P0-03. Автоматизированные испытания 114/114 PASS, ручная приёмка 12/12 PASS. Разрешена реализация FS-P0-04 по карточке rev.1.0.

## Стенд FS-P0-04

Сцена — `Assets/Scenes/ProjectileStressTestArena.unity`. Для Windows x64 Mono вызовите `FleetSurvival.Editor.ProjectileWindowsBuild.Build`. Из корня проекта запустите `./Builds/FS-P0-04/Windows-x64/FleetSurvival.exe -fs-cell 128` для воспроизведения выбранной ячейки. В интерактивном режиме без параметра размер равен 64 м. Кнопки алгоритма, нагрузки, плотности и seed начинают новый забег. Space — пауза, R — новый забег, F3 — панель. Кнопка Tracers меняет представление в текущем забеге.

Для повторения измерений последовательно выполните `./Tools/FS-P0-04/RunBenchmark.ps1 -Stage calibrate`, затем тот же скрипт с `-Stage matrix`, `-Stage long` и `-Stage confirm`. При повторе калибровка определяет ячейку по свежим данным. Параметр `-Results` позволяет сохранить отдельный набор. [Отчёт и протокол](REPORTS/FS-P0-04.md)

Для поштучной сверки по дополнению владельца соберите отдельный Windows Player через `-executeMethod FleetSurvival.Editor.ProjectileWindowsBuild.BuildAccuracy`. Из корня проекта запустите `./Builds/FS-P0-04/Accuracy-Windows-x64/FleetSurvival.exe -fs-hit-audit -screen-fullscreen 0 -screen-width 1920 -screen-height 1080` после калибровки. Результат — `TestResults/FS-P0-04/HitAccuracy.csv`. Обычный запуск сверяет два тяжёлых профиля B02 при seed 41 и шесть профилей со строгой мировой скоростью. Для необязательного поштучного повтора всей матрицы добавьте `-fs-all-profiles`.

FS-P0-04 принят владельцем 28 ноября 2026 года. Для FS-P0-05 использовать сетку 128 м и шаг 20 мс.

## Ручная приёмка FS-P0-05

Статус ACCEPTED владельцем 28 ноября 2026 года. Из корня проекта запустите `./Builds/FS-P0-05/Windows-x64/FleetSurvival.exe`. В начальной сцене GunTestArena клавиша G управляет огнём. Кнопки Targets, Barrier и Miss перезапускают соответствующий сценарий. Клавиша T переключает трассеры. Для повторной сборки используйте `FleetSurvival.Editor.GunWindowsBuild.Build`. [Проверки, результаты и инструкция владельцу](REPORTS/FS-P0-05.md)

## Итоговая сборка P0

Статус FS-P0-06 — ACCEPTED владельцем 28 ноября 2026 года. Владелец подтвердил ручную приёмку, этап P0 завершён. Запустите `./Builds/FS-P0-06/Windows-x64/FleetSurvival.exe`, сохранив файлы сборки рядом с EXE. Стартовая сцена — `GunTestArena`. Для воспроизведения сборки вызовите `FleetSurvival.Editor.GunWindowsBuild.BuildP0` в Unity с целью Win64. [Результаты G0](REPORTS/FS-P0-06.md)

## Смешанная арена FS-P1-01

Статус ACCEPTED. Владелец подтвердил ручную приёмку 28 ноября 2026 года. Для воспроизведения исходного стенда откройте `Assets/Scenes/MixedFleetArena.unity` в редакторе или запустите `./Builds/FS-P1-01/Windows-x64/FleetSurvival.exe`. Player стартует в смешанной арене. Для сборки вызовите `FleetSurvival.Editor.GunWindowsBuild.BuildP1` с целью Win64. Для пакетного прогона используйте `-runTests -testPlatform EditMode` и `-runTests -testPlatform PlayMode` без фильтра сборок. [Проверки, характеристики и ручная приёмка](REPORTS/FS-P1-01.md)

## Ручное пилотирование FS-P1-02

Статус ACCEPTED. Владелец подтвердил ручную приёмку 28 ноября 2026 года. Запустите `./Builds/FS-P1-02/Windows-x64/FleetSurvival.exe` или откройте `Assets/Scenes/MixedFleetArena.unity` в редакторе. В Observer выберите живого союзника через Tab или ЛКМ и нажмите J. F4 меняет вид, Page Up / Page Down перебирают живых союзников, Space ставит симуляцию на паузу. Для сборки вызовите `FleetSurvival.Editor.GunWindowsBuild.BuildP1Pilot` в Unity с целью Win64. [Полное управление и протокол ручной приёмки](REPORTS/FS-P1-02.md)

## Автономный бой FS-P1-03

Статус ACCEPTED владельцем. Историческая сборка `./Builds/FS-P1-03/Windows-x64/FleetSurvival.exe` запускает бой 3 на 3. Актуальная сцена автономного боя обновлена в FS-QOL-01. [Тактика и результаты FS-P1-03](REPORTS/FS-P1-03.md)

## Автономный бой FS-QOL-01

Статус ACCEPTED. Владелец подтвердил ручную приёмку. Историческая сборка находится в `./Builds/FS-QOL-01/Windows-x64/FleetSurvival.exe`. [Отчёт](REPORTS/FS-QOL-01.md)

## Автономные установки и самосохранение FS-P1-04

Статус ACCEPTED. Владелец подтвердил ручную приёмку в постановке FS-P1-05. Запустите `./Builds/FS-P1-04/Windows-x64/FleetSurvival.exe` или откройте `Assets/Scenes/AutonomousFleetArena.unity` в редакторе. В Observer начинается бой 13 на 13 с 70 независимыми установками. Лёгкий корабль под ручным управлением стреляет по ЛКМ при готовности установки. Тяжёлый продолжает стрелять автоматически. Переход в Observer возвращает движение под управление ИИ. Для сборки вызовите `FleetSurvival.Editor.GunWindowsBuild.BuildP1Mounts` с целью Win64. [Проверки и порядок ручной приёмки](REPORTS/FS-P1-04.md)

## Эталон массовой симуляции FS-P1-05

Для Windows x64 вызовите `FleetSurvival.Editor.GunWindowsBuild.BuildP1Benchmark` с целью Win64. Итоговый Player находится в `Builds/FS-P1-05/Windows-x64/`. По умолчанию запускается обычный бой на 100 кораблей. Аргументы `-fleet-ships`, `-fleet-dense`, `-fleet-replenish` и `-fleet-no-view` задают диагностический профиль. **R** перезапускает текущий профиль из Observer. Для записи сырых замеров используйте `-fleet-benchmark` и `-fleet-results`. [Методика, ключи запуска и ручная приёмка](REPORTS/FS-P1-05.md)

Ручная приёмка FS-P1-05 подтверждена владельцем в постановке FS-P1-06.

## Сборка FS-P1-06

Вызовите `FleetSurvival.Editor.GunWindowsBuild.BuildP1Time` с целью Win64. Запустите `Builds/FS-P1-06/Windows-x64/FleetSurvival.exe`, сохранив весь каталог Player. В Observer **↑ / ↓** меняют заданную скорость, **Space** переключает паузу, **F6** открывает панель тестирования. Аргумент `-fleet-benchmark P1-06` с `-fleet-results <каталог>` записывает замер на 100 кораблях при запросе 1× с активным регулятором. [Результаты и порядок ручной приёмки](REPORTS/FS-P1-06.md)

## Непрерывное сражение FS-QOL-02

Запустите Player из каталога `Builds/FS-QOL-02/Windows-x64/`. По умолчанию открывается непрерывный бой B04 на 200 кораблях с немедленным восполнением потерь и Cannon на тяжёлых кораблях. Для сборки вызовите `FleetSurvival.Editor.GunWindowsBuild.BuildQol2` с целью Win64. Ключи диагностических профилей и явных замеров сохраняются. Явный замер `-fleet-benchmark B04 -fleet-results <каталог>` остаётся ограниченным по времени. [Отчёт](REPORTS/FS-QOL-02.md)


## Игровой забег FS-P2-01

В редакторе откройте `Assets/Scenes/SurvivalArena.unity`. Для Windows x64 Mono вызовите `FleetSurvival.Editor.GunWindowsBuild.BuildP2` с целью Win64. Запустите `Builds/FS-P2-01/Windows-x64/FleetSurvival.exe`, сохранив рядом остальные файлы Player. Кнопка «Начать бой» доступна в фазе подготовки. Из Observer выберите истребитель через Tab или ЛКМ и нажмите J. Escape возвращает в Observer и освобождает курсор для работы с кнопками. Space меняет тактическую паузу, ↑ и ↓ меняют скорость симуляции.

Аргумент `-fleet-b04` запускает отдельный непрерывный сценарий на 200 кораблях. К нему можно добавить `-fleet-seed 41` для воспроизводимого размещения. [Технический отчёт](REPORTS/FS-P2-01.md)

Владелец подтвердил ручную приёмку FS-P2-01 в постановке FS-P2-02.

## Экономика забега FS-P2-02

Для сборки вызовите `FleetSurvival.Editor.GunWindowsBuild.BuildP2Economy` с целью Win64. Запустите `Builds/FS-P2-02/Windows-x64/FleetSurvival.exe`, сохранив рядом весь комплект Player. Новый забег стартует в Preparation с 1 000 металлолома. HUD показывает баланс, последнюю награду за уничтожение, последний бонус боя и прочность базы.

В Preparation выберите ползунком долю повреждённого корпуса или нажмите «Весь объём». HUD показывает восстанавливаемый объём и цену. Нажмите «Оплатить ремонт» для подтверждения. F3 переключает подсказки и показ фактической и номинальной BR штатных комплектаций. Аргумент `-fleet-b04` открывает непрерывный диагностический бой отдельно от игрового забега и его экономики. [Технический отчёт FS-P2-02](REPORTS/FS-P2-02.md)

Владелец подтвердил ручную приёмку FS-P2-02 в постановке FS-P2-03.

## Права флота FS-P2-03

В Unity 6000.3.28f1 вызовите `FleetSurvival.Editor.GunWindowsBuild.BuildP2FleetRights` с целью Win64. Запустите `Builds/FS-P2-03/Windows-x64/FleetSurvival.exe`, сохранив рядом весь комплект Player.

В левой панели «Права флота» покупайте места и меняйте желаемую численность кнопками «−» и «+» в Preparation и Active. Покупки от 15 000 металлолома требуют отдельного подтверждения. Поле «Нужно» показывает, сколько кораблей требуется для достижения желаемого состава. Снижение желаемого числа сохраняет живые корабли и приобретённые места. Покупки дают права на будущий выпуск кораблей. [Технический отчёт FS-P2-03](REPORTS/FS-P2-03.md)

Владелец подтвердил ручную приёмку FS-P2-03 в постановке FS-P2-04.

## Каталог и склад FS-P2-04

В Unity 6000.3.28f1 вызовите `FleetSurvival.Editor.GunWindowsBuild.BuildP2Equipment` с целью Win64. Запустите `Builds/FS-P2-04/Windows-x64/FleetSurvival.exe`, сохранив рядом файлы Player. В левом HUD нажмите «Каталог и склад». «Изготовить» сразу помещает оплаченный предмет на склад, а строка предмета показывает его количество. Каталог доступен в Preparation и Active, включая тактическую паузу. [Технический отчёт FS-P2-04](REPORTS/FS-P2-04.md)

Владелец подтвердил ручную приёмку FS-P2-04 в постановке FS-P2-05.

## Пресеты и рефит FS-P2-05

Вызовите `FleetSurvival.Editor.GunWindowsBuild.BuildP2Loadouts` с целью Win64. Запустите `Builds/FS-P2-05/Windows-x64/FleetSurvival.exe`, сохранив рядом файлы Player.

В Observer откройте «Оснащение». Выберите доступный корпус и оружейную либо модульную ячейку. Предмет со склада заменяет содержимое выбранной ячейки в черновике. Кнопка «Переместить» позволяет затем выбрать ячейку назначения и обменять их содержимое. «Снять» освобождает ячейку, а прокрутка открывает сравнение характеристик и BR. «Применить» обновляет действующий пресет только в Preparation при живой базе. «Отменить» закрывает черновик. Изготовление доступно на вкладке «Каталог и склад», открытие фрегата — на вкладке «Права флота». [Технический отчёт FS-P2-05](REPORTS/FS-P2-05.md)

Владелец подтвердил ручную приёмку FS-P2-05 в постановке FS-P2-06.

## Верфь и игровой интерфейс FS-P2-06

Для Windows x64 Mono вызовите `FleetSurvival.Editor.GunWindowsBuild.BuildP2Shipyard` с целью Win64. Запустите `Builds/FS-P2-06/Windows-x64/FleetSurvival.exe`, сохранив рядом файлы Player. В «Флоте» покупайте места и меняйте желаемый состав. В «Верфи» проверяйте прогресс, останавливайте линии и приобретайте улучшение. «Оснащение» открывает редактор пресета, «Каталог» поддерживает изготовление партиями, «База» показывает ресурсы дредноута и ремонт. Tab и ЛКМ в наблюдателе выбирают объект, F6 открывает диагностику, F3 показывает управление. [Результаты и протокол FS-P2-06](REPORTS/FS-P2-06.md)

## Генератор и предпросмотр FS-P2-07

Владелец подтвердил приёмку FS-P2-07 в постановке FS-P2-08. Для Windows x64 Mono вызовите `FleetSurvival.Editor.GunWindowsBuild.BuildP2Waves` с целью Win64. Запустите `Builds/FS-P2-07/Windows-x64/FleetSurvival.exe` вместе с остальными файлами Player. Откройте раздел «Волна», раскройте карточку истребителей и вызовите первую волну кнопкой в разделе или основном HUD.

Для просмотра финального смешанного состава запустите тот же EXE с `-wave-preview 20`. Диагностический предпросмотр открывается сразу с seed 41. [Результаты и отчёт FS-P2-07](REPORTS/FS-P2-07.md)

## Жизненный цикл волн FS-P2-08

Вызовите `FleetSurvival.Editor.GunWindowsBuild.BuildP2Lifecycle` в Unity 6000.3.28f1 с целью Win64. Запустите `Builds/FS-P2-08/Windows-x64/FleetSurvival.exe` вместе с остальными файлами Player.

В «Волне» и нижнем HUD доступен ручной вызов. Раздел показывает ход боя и автоматически открывает следующий манифест после завершения. Через «Меню» можно завершить забег с подтверждением. В итогах доступны осмотр остановленного поля боя, новый забег и выход. [Отчёт FS-P2-08](REPORTS/FS-P2-08.md)

## Командование флотом FS-P2-09

Вызовите `FleetSurvival.Editor.GunWindowsBuild.BuildP2Command` в Unity 6000.3.28f1 с целью Win64. Запустите `Builds/FS-P2-09/Windows-x64/FleetSurvival.exe` вместе с остальными файлами Player. В режиме наблюдения выделяйте союзные корабли ЛКМ, рамкой, двойным ЛКМ по классу или Ctrl+A. Через короткий ПКМ выдавайте индивидуальные приказы и выбирайте цель наблюдения. Общие приказы доступны в разделе «Флот». Командование доступно на тактической паузе. [Отчёт FS-P2-09](REPORTS/FS-P2-09.md)

## Интерфейс и экономическая сводка FS-P2-10

Для Windows x64 Mono вызовите `FleetSurvival.Editor.GunWindowsBuild.BuildP2Interface` в Unity 6000.3.28f1 с целью Win64. Запустите `Builds/FS-P2-10/Windows-x64/FleetSurvival.exe` вместе с остальным комплектом Player.

Живые союзники доступны в разделе «Флот». В активной волне раскройте «Живые противники». Нажмите на баланс металлолома для просмотра сводки. F10 переключает HUD, F6 переключает диагностику. При скрытом HUD Esc в режиме наблюдения открывает меню забега. [Отчёт FS-P2-10](REPORTS/FS-P2-10.md). Владелец подтвердил ручную приёмку в постановке FS-P2-11.

## Испытания Fleet Survival v0.1

В Unity 6000.3.28f1 с целью Win64 вызовите `FleetSurvival.Editor.GunWindowsBuild.BuildP2Acceptance`. Player находится в `Builds/FS-P2-11/Windows-x64`. Обычный запуск открывает игровой забег.

Для воспроизводимого замера добавьте `-survival-trial A -survival-results <каталог>` либо `-fleet-benchmark Load-100 -fleet-results <каталог>`. Для других сценариев подставьте букву B, C или D либо размер Load-200, Load-500, Load-1000. Для нагрузки задайте `-force-d3d12 -screen-fullscreen 0 -screen-width 1920 -screen-height 1080`. Аргумент `-fleet-b04` запускает прежний непрерывный стенд на 200 кораблях. [Правила испытаний](REPORTS/FS-P2-11-Protocol.md). [Результаты и статус кандидата](REPORTS/FS-P2-11.md).
