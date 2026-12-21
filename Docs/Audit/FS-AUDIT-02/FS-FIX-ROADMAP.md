# Очерёдность исправлений

Сначала сохранить воспроизводящие примеры на копиях. Для LIKELY, POTENTIAL и REQUIRES_RUNTIME_CHECK первое действие — подтвердить расхождение. При отрицательном результате приложить протокол и закрыть гипотезу без изменения игры. Область каждой задачи ограничена указанными методами и их тестами. Изменения формата, баланса и контрактов согласовать отдельно.

## FIX-A · до первой играбельной сборки

### FS-BUG-0001 · Нет боевого поражения базы (P0)

Связать стационарную базу, ресурсы и завершение шага. Зависимости — —.

Assets/Combat/FleetHullArena.Waves.cs:94-140 FleetHullArena.VerifyWaves • Assets/Combat/FleetHullArena.Waves.cs:208-217 FleetHullArena.RecordWaveLoss • Assets/Combat/P3Workshop.Economy.cs:28-34 P3Workshop.HitBase • Assets/Combat/P3WaveRun.cs:75-95 P3WaveRun.CloseStep

**Приёмка** — В Player реальный последний удар даёт Finished и Defeated один раз, при одновременной гибели последнего врага новой победы нет.

### FS-BUG-0002 · Возврат метабонуса при открытом слоте (P1)

Согласовать активный ID профиля с журналом слотов до открытия магазина. Зависимости — —.

Assets/Combat/P3Progress.cs:90-97 P3Progress.Reset • Assets/Combat/FleetHullArena.Waves.cs:365-406 FleetHullArena.DrawProfile • Assets/Combat/P3SaveRun.cs:90-112 P3WaveRun.Restore

**Приёмка** — После перезапуска Reset и покупка отклонены без изменения валюты, после завершения возврат ровно один.

### FS-BUG-0003 · Устаревший снимок перезаписывает новый (P1)

Добавить проверку ревизии слота под замком с учётом commit. Зависимости — —.

Assets/Combat/P3SaveRun.cs:44-80 P3WaveRun.SaveRun • Assets/Combat/P3SaveFile.cs:81-119 P3SaveFile.Write

**Приёмка** — Устаревшая запись отклонена, основная и резервная копии содержат два права.

### FS-BUG-0004 · Восстанавливается неизвестный предмет (P1)

Сверять предметы, рецепты и геометрию планов с каталогом в staged-состоянии. Зависимости — —.

Assets/Combat/P3SaveWorkshop.cs:58-126 P3Workshop.P3Workshop • Assets/Combat/P3Workshop.cs:60-60 P3Workshop.UpgradeQuote • Assets/Combat/P3Outfitting.cs:76-116 P3Outfitting.Preview

**Приёмка** — Неизвестный тип и пересечение масок отклонены, старый бой неизменён.

### FS-BUG-0005 · Занятая точка удерживает очередь (P1)

Добавить диагностику застоя и детерминированный выбор свободного места в рамках профиля. Зависимости — —.

Assets/Combat/P3WaveRun.cs:50-64 P3WaveRun.Release • Assets/Combat/FleetHullArena.Waves.cs:181-206 FleetHullArena.SpawnWaveEntry

**Приёмка** — Воспроизвести блокировку, освободить допустимую позицию, все ID выпущены по одному разу, сумма BR прежняя.

### FS-BUG-0006 · Платные улучшения без боевого потребителя (P1)

Применять уровни и оснащение к той же базе, сохранять абсолютные ресурсы. Зависимости — FS-BUG-0001.

Assets/Combat/P3Workshop.Economy.cs:20-26 P3Workshop.Improve • Assets/Combat/FleetHullArena.Workshop.cs:140-211 FleetHullArena.DrawWorkshop • Assets/Combat/FleetHullCatalog.cs:250-267 FleetHullCatalog.LoadBase

**Приёмка** — Проверить все пять покупок по 06-Б, один дебет, изменение нужного максимума или скорости, без лечения.

### FS-BUG-0007 · B7 и часть B9 доступны лишь в стендах (P1)

Согласованно открыть категории в D, BR и F3 без переноса диагностических цен в баланс. Зависимости — FS-BUG-0004.

Assets/Combat/P3Outfitting.cs:23-44 P3Outfitting.P3Outfitting • Assets/Combat/FleetHullArena.BridgeCheck.cs:16-51 FleetHullArena.CheckLoadout • Assets/Combat/FleetHullArena.Saves.cs:422-439 FleetHullArena.RestoreModules

**Приёмка** — Установить по представителю каждой категории штатно, после F3 сохранить ID, заряды, эффекты и таймеры.

### FS-BUG-0008 · Место выпуска зависит от числа всех прошлых появлений (P1)

Определять позицию по актуальному состоянию и проверять геометрию до создания. Зависимости — —.

Assets/Combat/FleetHullArena.Workshop.cs:107-122 FleetHullArena.LaunchWorkshopShip • Assets/Combat/FleetHullArena.cs:226-233 FleetHullArena.SpawnDiagnosticHull • Assets/Combat/FleetHullArena.Saves.cs:183-200 FleetHullArena.CaptureLiveBattle

**Приёмка** — Два запуска с одинаковыми живыми и разной историей дают допустимые позиции без пересечения, блокировка не расходует заказ.

### FS-BUG-0015 · Резерв не охватывает проверку сцены (P2)

Разделить выбор кандидата, полную валидацию и публикацию, сохранить отказ для будущей версии. Зависимости — FS-BUG-0004.

Assets/Combat/P3SaveFile.cs:56-78 P3SaveFile.Read • Assets/Combat/FleetHullArena.Saves.cs:224-239 FleetHullArena.FindResumePath • Assets/Combat/FleetHullArena.Saves.cs:256-420 FleetHullArena.LoadLiveBattle

**Приёмка** — Ошибочная сцена не активируется, предложен исправный резерв, неизвестная версия не перезаписана.

### FS-BUG-0016 · Нет политики сохранения обычных моделей C09 (P2)

Добавить проверяемое поле с совместимым поведением до итоговой классификации. Зависимости — —.

Assets/Ballistics/ProjectileRun.cs:61-128 ProjectileRun.CaptureActive • Assets/Combat/P3GuidedWeaponCatalog.cs:28-89 P3GuidedWeaponCatalog.P3GuidedWeaponCatalog

**Приёмка** — Для каждой модели сравнить число и состояние после загрузки с политикой, все управляемые сохранены.

### FS-BUG-0017 · Ручное действие отменяется при восстановлении (P2)

Уточнить правило передачи управления, разделить обработку фаз. Зависимости — —.

Assets/Combat/P3Mount.FirePatterns.cs:134-187 P3Mount.RestoreFromSave • Assets/Combat/P3Mount.FirePatterns.cs:319-375 P3Mount.ContinueAction

**Приёмка** — Для каждой доступной фазы сравнить тики, энергию и число выстрелов с согласованным эталоном без повторной оплаты.

### FS-BUG-0019 · FS-TECH-03 остаётся открытой (P2)

Сначала профилировать, затем сокращать повторную работу по неизменным данным. Зависимости — —.

Assets/Combat/P3ManeuverThreats.cs:293-337 P3ManeuverThreats.OtherFuse • Assets/Combat/P3ManeuverThreats.cs:339-401 P3ManeuverThreats.Measure • Assets/Combat/P3ManeuverNavigation.cs:133-196 P3ManeuverNavigation.Resolve • Assets/Combat/P3AiRun.cs:613-642 P3AiRun.ChooseLocal

**Приёмка** — Парные замеры, события совпадают с перебором, отдельно показать P95 относительно 20 мс и максимумы.

### FS-BUG-0020 · История погибших растит активные обходы (P2)

Выводить погибших после публикации, хранить ID для летящих снарядов и статистики. Зависимости — —.

Assets/Combat/FleetHullArena.cs:226-233 FleetHullArena.SpawnDiagnosticHull • Assets/Combat/FleetHullArena.Workshop.cs:124-138 FleetHullArena.UpdateWorkshop • Assets/Combat/P3WeaponRun.cs:505-511 P3WeaponRun.Attach • Assets/Combat/P3WeaponRun.cs:588-638 P3WeaponRun.Advance • Assets/Combat/CombatRun.cs:518-545 CombatRun.ResolveStep

**Приёмка** — При постоянной живой численности число обходимых батарей стабилизируется, посмертный выстрел учтён один раз.

### FS-BUG-0021 · Демо потенциально закрывает предоставленный профиль (P2)

Запретить запись результатов из демо в общем пути. Зависимости — —.

Assets/Combat/FleetHullArena.MassView.cs:13-34 FleetHullArena.MassView • Assets/Combat/FleetHullArena.Waves.cs:344-363 FleetHullArena.DrawWaveActions • Assets/Combat/FleetHullArena.Waves.cs:251-273 FleetHullArena.FinishWaveDemo • Assets/Combat/FleetHullArena.Waves.cs:318-328 FleetHullArena.SaveBeforeExit

**Приёмка** — До и после всех способов выхода из демо профиль и слот побайтно одинаковы.

## FIX-B · после первого полного прохождения

### FS-BUG-0009 · Пресет не управляет ИИ (P2)

Провести настройки из Plan через выпуск, рефит и F3. Зависимости — —.

Assets/Combat/FleetHullArena.Waves.cs:142-146 FleetHullArena.ConfigureWaveAi • Assets/Combat/P3Progress.cs:162-172 P3Template.Capture • Assets/Combat/FleetHullArena.Waves.cs:251-273 FleetHullArena.FinishWaveDemo

**Приёмка** — Два U сохраняют разные допустимые профили, дальности и пороги после загрузки.

### FS-BUG-0010 · Пополнение C4 не связано с верфью (P2)

Связать спрос C4 и фактический ID пресета D. Зависимости — —.

Assets/Combat/P3FleetGroups.cs:485-512 P3FleetGroups.AcceptReady • Assets/Combat/FleetHullArena.Workshop.cs:107-122 FleetHullArena.LaunchWorkshopShip

**Приёмка** — Чужой пресет не принят, свой занимает один слот даже после загрузки.

### FS-BUG-0011 · Недоступно списание (P2)

Подключить удаление с согласованием плана и группы. Зависимости — —.

Assets/Combat/P3Workshop.Yard.cs:74-81 P3Workshop.Retire • Assets/Combat/FleetHullArena.Command.cs:82-223 FleetHullArena.DrawRoster

**Приёмка** — Численность и желание уменьшены, изменение прав и МЛ равно нулю, в бою отказ.

### FS-BUG-0012 · Единая предпосылка и тариф (P2)

Вынести зависимости и параметры в проверяемые данные после согласования. Зависимости — —.

Assets/Combat/P3Outfitting.cs:23-44 P3Outfitting.P3Outfitting • Assets/Combat/P3Workshop.cs:60-60 P3Workshop.UpgradeQuote • Assets/Combat/P3Workshop.Research.cs:36-41 P3Workshop.Research

**Приёмка** — В тестовом каталоге пропуск родителя отклонён, другая ветвь не нужна, цены соответствуют строкам каталога и удваиваются.

### FS-BUG-0013 · Нет независимых профилей усиления и оснащения (P2)

Подать варианты данных в генератор и спавн до Freeze. Зависимости — —.

Assets/Combat/FleetHullArena.Waves.cs:148-157 FleetHullArena.EnemyInput • Assets/Combat/FleetHullArena.Waves.cs:159-179 FleetHullArena.MakePreview • Assets/Combat/P3WaveLoot.cs:11-29 P3WaveLoot.Roll

**Приёмка** — Изменение только одного стата не меняет другой и мобильность, BR совпадает после спавна, покрыты оба источника лута.

### FS-BUG-0014 · Отсутствуют постоянные открытия контента (P2)

После решения о каталоге расширить профиль с миграцией. Зависимости — —.

Assets/Combat/P3Progress.cs:74-80 P3Progress.BuyEconomy • Assets/Combat/P3Progress.cs:82-88 P3Progress.BuyIndustry

**Приёмка** — Переносится открытие, нет переноса МЛ и физических ID, старые покупки сохранены.

### FS-BUG-0018 · Разные шаблоны с одинаковым номером заменяются (P2)

Определить устойчивую идентичность шаблона и явную замену. Зависимости — —.

Assets/Combat/P3Progress.cs:99-104 P3Progress.Remember • Assets/Combat/FleetHullArena.Waves.cs:251-273 FleetHullArena.FinishWaveDemo

**Приёмка** — Два разных шаблона доступны после перезапуска, смена языка не создаёт дубликат.

### FS-BUG-0022 · Разрывы непрерывного луча (P2)

Синхронизировать длительный луч с фазой и завершением. Зависимости — —.

Assets/Combat/FleetHullArena.Show.cs:261-283 FleetShow.Beam • Assets/Combat/FleetHullArena.Rendering.cs:254-308 FleetShow.Frame • Assets/Combat/P3Mount.FirePatterns.cs:319-375 P3Mount.ContinueAction • Assets/Combat/P3WeaponRun.cs:588-638 P3WeaponRun.Advance

**Приёмка** — При свободном бюджете ноль кадров без линии в активной фазе, после окончания линия снята.

### FS-BUG-0031 · BR проверяет только один ствол последовательного залпа (P2)

Согласовать проверку первой оплаты с боевой, сохранив интервал стволов. Зависимости — —.

Assets/Combat/P3Rating.cs:131-196 P3Rating.Components • Assets/Combat/P3WeaponRun.cs:171-201 P3Mount.Validate • Assets/Combat/P3Mount.FirePatterns.cs:222-277 P3Mount.TickPattern

**Приёмка** — На 450 вклад огня нулевой и старт отклонён, при 600 один дебет и два последовательных запуска.

### FS-BUG-0023 · Двигатель пилота пропадает в FP (P3)

Считывать собственный двигатель до фильтра видимости. Зависимости — —.

Assets/Combat/FleetHullArena.Battle.cs:244-260 FleetHullArena.LateUpdate • Assets/Combat/FleetHullArena.Rendering.cs:254-308 FleetShow.Frame • Assets/Combat/FleetSound.cs:152-200 FleetSound.Frame

**Приёмка** — FP и TP при одной тяге передают одинаковый источник, в обзоре петля снимается.

### FS-BUG-0024 · Нет сопровождения длительного звука (P3)

Привязать отобранные бюджетом голоса к ID и завершению. Зависимости — —.

Assets/Combat/FleetHullArena.Show.cs:211-259 FleetShow.Flight • Assets/Combat/FleetHullArena.Show.cs:261-283 FleetShow.Beam • Assets/Combat/FleetSound.cs:117-127 FleetSound.Play

**Приёмка** — Положение отслеживает объект, после завершения нет голоса ID, лимит не превышен.

### FS-BUG-0025 · Сводный дефицит скрывает нехватку пресета (P3)

Показывать агрегат из отдельных дефицитов или явно разделять показатели. Зависимости — —.

Assets/Combat/FleetHullArena.Workshop.cs:213-235 FleetHullArena.DrawLines • Assets/Combat/P3Workshop.Yard.cs:38-47 P3Workshop.NextOrder

**Приёмка** — Сценарий A/B показывает одну незакрытую потребность и реальное число прав.

### FS-BUG-0026 · Нет массового объединения нескольких троек (P3)

Планировать пакет независимых троек с повторной проверкой ID. Зависимости — —.

Assets/Combat/FleetHullArena.Fitting.cs:172-219 FleetHullArena.DrawInventory • Assets/Combat/FleetHullArena.Fitting.cs:223-248 FleetHullArena.QueueTrade

**Приёмка** — Шесть подходящих дают два результата, сумма вложений сохраняется, занятые ID исключены.

### FS-BUG-0027 · Неполное сравнение эффектов (P3)

Отображать разницу источников обеих схем. Зависимости — FS-BUG-0007.

Assets/Combat/FleetHullArena.Fitting.cs:140-170 FleetHullArena.CompareBuild

**Приёмка** — Снятый эффект виден как удалённый, добавленный как новый, итог сверяется с Preview.

### FS-BUG-0028 · Попадания AoE теряют калибр и семейство (P3)

Передать метаданные взрыва по ID. Зависимости — —.

Assets/Combat/FleetHullArena.Show.cs:302-303 FleetShow.Splash • Assets/Combat/FleetHullArena.Show.cs:305-318 FleetShow.Impact

**Приёмка** — Зарегистрированный калибр и семейство каждого попадания совпадают с Launch.

## FIX-C · отложенные работы

### FS-BUG-0029 · Сводка состояния отстаёт (P4)

Синхронизировать по решениям владельца без присвоения новых статусов. Зависимости — —.

PROJECT_STATE.md:34-51 • Docs/Design/FS-P3-G1-G4-SPEC.md:3

**Приёмка** — Все блоки имеют дату, SHA или явную отметку неизвестности.

### FS-BUG-0030 · Ключи звука луча копятся (P4)

Удалять устаревшие ключи без изменения частоты сигналов. Зависимости — —.

Assets/Combat/FleetHullArena.Show.cs:261-283 FleetShow.Beam

**Приёмка** — После завершения всех лучей и окна подавления нет записей погибших стволов.
