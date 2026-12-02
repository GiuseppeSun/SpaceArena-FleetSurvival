# FS-P3-B1 — Каталоги игровых данных

Статус **ACCEPTED** · Ручная приёмка подтверждена владельцем 2 декабря 2026 г.

- Исходная ревизия `da1ba3dfa20eac79455822b39399bd54d5df69d5`.
- Проверенная ревизия кандидата B1 `bb76eeaeca158bb68f20eea90f3194c6784f08c5`. Отчёт и уточнение документации находятся в следующем коммите ветки `feature/p3-b1-catalogs`.
- Контракты сверены по шести файлам из `FS-P3-Design.zip`. Требования 04.03, 04.22, 10.08, 10.09 и 10.21 определяют границы B1. OP-33 сверён с форматом репозитория и инструментом A3. В OP-02 конкретные параметры будущих модулей открыты.

## Интеграция в main

Ветка `feature/p3-b1-catalogs` (`c357f1e`) объединена с `main` в коммите `586b6e02e719c023e77b2c13dcd0072cb4a2c905`. Полный цикл A3 выполнен из чистого клона этого коммита. Валидация каталогов прошла, EditMode — 99/99, PlayMode — 205/205, сборка Windows x64 Mono завершилась с кодом 0. Два теста пакета Input System имеют штатный `Ignore`. Проверенные исходники и игровые данные совпадают с веткой B1.

## Аудит существующих данных

| Источник в исходной ревизии | Что обнаружено | Решение B1 |
| --- | --- | --- |
| `SurvivalEquipment.json`, `SurvivalLoadouts.json` | Предметы и пресеты уже описывались в JSON. Ссылка `weaponProfile` разрешалась C#-переключателем, а установки и параметры корпуса брались из программных профилей. Загрузчики валидировали данные по отдельности. | Сохранены формат и ID. Ссылки разрешаются по словарю моделей, проверяются категория, установка и стартовый предмет. |
| `MixedShipProfile.cs`, `WeaponMount.cs`, `SurvivalRun.cs` | Игровые корпуса, база, параметры оружия и геометрия установок находились в C#. Диагностические стенды использовали общие типы. | Действующие модели P2 перенесены в `SurvivalHulls.json` и `SurvivalWeapons.json`. Унаследованные диагностические профили вне Survival сохранены. |
| `SurvivalBattleRating.json`, `SurvivalWaves.json` | BR содержал отдельный эталон калибровки. Волны связывали корпуса и оборудование через пресеты. Часть ошибок проявлялась при создании волны. | Эталон BR сохранён как самостоятельная калибровка. Текущие коэффициенты, профили, порядок выбора и ссылки сохранены. |
| `SurvivalFleetRights.json`, `SurvivalShipyard.json`, `SurvivalEconomy.json` | Правами, линиями и экономикой управляли отдельные JSON-настройки. Некоторые ссылки проверялись при создании экземпляров забега. | Форматы и значения сохранены. Ссылки и числовые требования проверяются до публикации каталога. |
| Ресурсы, исследования и идентификаторы | JSON загружались как Unity TextAsset. Идентификаторы кораблей и снарядов были числовыми, идентификаторы предметов использовали GUID, графа исследований в P2 не было. | Единая таблица ссылок на ресурсы и граф проверяются на фикстурах. Предметы включены в общую числовую последовательность объектов забега. |

## Контракт и проверка

[Структура каталогов, единицы и добавление моделей](../FleetSurvival/FS-P3-B1-CATALOGS.md). `SurvivalCatalog` публикует только полный проверенный снимок. Определения и базовые параметры общие. Размещение и ресурсы экземпляров хранятся отдельно, эффективные характеристики и BR вычисляются из оснащения. JSON пресетов и профилей имеет стабильные строковые ID. Числовые `InstanceId` кораблей, предметов и снарядов выдаются из последовательности забега. Для возобновления последовательности предусмотрен `LastReserved`. Межзабеговые сравнения оборудования сохраняют прежний GUID.

Проверяются синтаксис JSON, обязательные поля, типы и повторяющиеся поля, уникальность и формат ID, ссылки между файлами, числовое представление и вычисляемые пределы, размеры и маски, совместимость предметов и установок, зависимости и циклы исследований, наличие обязательных TextAsset и зарегистрированных ресурсов. Формат ошибки содержит имя каталога, ID или путь записи, поле и причину. При синтаксической ошибке до объявления ID позицию обозначает путь JSON и смещение.

Корректный предмет P2

```json
{"id":"equipment.weapon.laser","name":"Laser","price":1000,"weaponProfile":"laser"}
```

Запись с отсутствующей моделью

```json
{"id":"equipment.weapon.laser","name":"Laser","price":1000,"weaponProfile":"missing"}
```

Ожидаемая диагностика — `SurvivalEquipment [equipment.weapon.laser] weaponProfile: missing weapon 'missing'`.

B1-T12 загружает отдельную модель `b1-fixture` существующего типа снаряда, добавляет предмет `equipment.weapon.b1-fixture` и связывает его с позицией пресета волны. Тест проверяет, что пресет разрешается в тот же объект определения и использует интервал, рассчитанный из JSON. Для проверки меняется входной JSON в памяти. В игровых каталогах фикстуры нет.

## Автоматические испытания и запуск

| Проверка | Результат |
| --- | --- |
| A3 `Catalogs` | PASS, код Unity и A3 0. |
| EditMode | 99/99 проектных тестов, 0 ошибок. |
| PlayMode | 205/205 проектных тестов, 0 ошибок. Два дополнительных теста пакетов прошли, два теста Input System имеют штатный `Ignore` (1252825). |
| B1-T01–B1-T13 | 18/18 сценариев PASS. Всего 304/304 проектных теста. |
| B1-T14 | PASS. Штатный набор вернул 0. Фикстура с отсутствующей зависимостью дала адресную ошибку, Unity и A3 вернули 1. |
| A3 `Build` | PASS, Unity 6000.3.28f1 (8f082d2fe476), Windows x64 Mono Release, код 0. |
| Player | PASS. Survival запустил 2 корабля, 25 установок и 49 орудий и закрылся через игровое меню. B04 запустил 200 кораблей, 360 установок и 480 орудий и закрылся кнопкой окна. Оба запуска подтвердили физику 50 Гц и завершились кодом 0. |

Команда полного цикла — `pwsh -NoProfile -File Tools/Run-ProjectChecks.ps1`. Проверка каталогов отдельно — `pwsh -NoProfile -File Tools/Run-ProjectChecks.ps1 -Mode Catalogs`. Отрицательная проверка B1-T14 выполняется на изолированной копии, где `SurvivalResearch.json` временно заменяется следующей фикстурой. После проверки файл восстанавливается.

```json
{"research":[{"id":"b1-fixture","prerequisites":["missing"],"resourceIds":[]}],"resources":[]}
```

Тестовая сборка — `FS-P3-B1-Windows-x64.zip`. Запускаемый файл внутри архива — `Windows-x64/FleetSurvival.exe`. Весь каталог Player должен быть распакован вместе с EXE.

SHA-256 архива — `3d68e93e7b2edddcbc0f1818b902952efcd39cf540ed38d3276f37c4d429e735`.

## Изменённые файлы

- `Assets/Combat/AssemblyInfo.cs`
- `Assets/Combat/BattleRating.cs`
- `Assets/Combat/CatalogDocument.cs`
- `Assets/Combat/CatalogDocument.cs.meta`
- `Assets/Combat/CombatTargeting.cs`
- `Assets/Combat/EquipmentLoadouts.cs`
- `Assets/Combat/EquipmentStock.cs`
- `Assets/Combat/FleetCombatAi.cs`
- `Assets/Combat/FleetRights.cs`
- `Assets/Combat/MixedRun.cs`
- `Assets/Combat/MixedShipProfile.cs`
- `Assets/Combat/Resources/SurvivalHulls.json`
- `Assets/Combat/Resources/SurvivalHulls.json.meta`
- `Assets/Combat/Resources/SurvivalResearch.json`
- `Assets/Combat/Resources/SurvivalResearch.json.meta`
- `Assets/Combat/Resources/SurvivalWeapons.json`
- `Assets/Combat/Resources/SurvivalWeapons.json.meta`
- `Assets/Combat/RunEconomy.cs`
- `Assets/Combat/Shipyard.cs`
- `Assets/Combat/SurvivalCatalog.cs`
- `Assets/Combat/SurvivalCatalog.cs.meta`
- `Assets/Combat/SurvivalRun.cs`
- `Assets/Combat/WaveGenerator.cs`
- `Assets/Combat/WaveManifest.cs`
- `Assets/Combat/WeaponMount.cs`
- `Assets/Editor/GunWindowsBuild.cs`
- `Assets/Tests/EditMode/FleetSurvival.EditMode.Tests.asmdef`
- `Assets/Tests/EditMode/SurvivalCatalogTests.cs`
- `Assets/Tests/EditMode/SurvivalCatalogTests.cs.meta`
- `Assets/Tests/PlayMode/CatalogInstanceTests.cs`
- `Assets/Tests/PlayMode/CatalogInstanceTests.cs.meta`
- `Assets/Tests/PlayMode/FleetCommandTests.cs`
- `Docs/FleetSurvival/FS-P3-B1-CATALOGS.md`
- `Docs/Reports/FS-P3-B1-REPORT.md`
- `Tools/Run-ProjectChecks.md`
- `Tools/Run-ProjectChecks.ps1`

## Ограничения и вопросы для B2–B9

- **B2** — новые корпуса, набор карт установок и коллайдеров, геометрия базы и допуски кинематики по OP-14/16.
- **B3** — отдельный переход на контракт C03. Каталоги B1 хранят щит P2 в МДж и его регенерацию в МДж/с. Числового пересчёта в фарады нет.
- **B4** — калибры, установка и правила залпов. Поле `tier` хранит существующий диагностический приоритет P2.
- **B5** — матрицы блокирования и допуски точности, раздельные параметры выстрела по OP-05/08/14.
- **B6** — данные управления ракетами и торпедами, взрыватели и площади действия по OP-06.
- **B7** — модели ПРО и внешнего ремонта, согласованные носители, размеры и ограничения по OP-02/07.
- **B8** — лучевые режимы, серии и согласованные модели остальных семейств по OP-05/20.
- **B9** — размещение произвольных масок, соседство, постоянные и условные эффекты по OP-01/02/18. Действующая установка P2 поддерживает модули 1×1.
- Исследовательский граф и ресурсные ссылки проверяются как контракт данных. Дерево и сохранения относятся к отдельным этапам.
