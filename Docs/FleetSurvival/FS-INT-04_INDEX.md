# FS-INT-04 — единый индекс комплекта rev.2.0

Space Arena: Fleet Survival · 26.11.2026 · READY_FOR_REVIEW. INT-03 полностью принят владельцем, INT-04 представлен на приёмку.

## Как использовать

Оперативный комплект: десять тематических спецификаций, этот индекс и реестр открытых вопросов. Сначала читать соответствующую rev.2.0, затем ссылки на смежные карточки. Исторический архив rev.1.0, G-пакетов и INT-03 предназначен для происхождения решений, а не для выбора старого правила. Приоритет поздних утверждённых поправок, затем G01–G12, затем совместимая исходная концепция. Не выбирать реализацию отложенного без владельца; не начинать INT-05, INT-06 или код по факту наличия файлов.

## Состав

| Спецификация | Область | Основных карточек |
|---|---|---:|
| [FS-BASE_rev2.0.md](FS-BASE_rev2.0.md) | База и производство флота | 9 |
| [FS-SHIPS_rev2.0.md](FS-SHIPS_rev2.0.md) | Корпуса, движение и зависимые системы | 6 |
| [FS-MODULES_rev2.0.md](FS-MODULES_rev2.0.md) | Оснащение, склад и пресеты | 7 |
| [FS-COMBAT_rev2.0.md](FS-COMBAT_rev2.0.md) | Вооружение, попадания и урон | 9 |
| [FS-AI_rev2.0.md](FS-AI_rev2.0.md) | Боевой ИИ и исполнение тактики | 7 |
| [FS-WAVES_rev2.0.md](FS-WAVES_rev2.0.md) | Сектор, генерация и жизненный цикл волн | 14 |
| [FS-ECONOMY_rev2.0.md](FS-ECONOMY_rev2.0.md) | Металлолом, операции и награды | 10 |
| [FS-CONTROL_rev2.0.md](FS-CONTROL_rev2.0.md) | Команды, камеры, карта и интерфейс | 10 |
| [FS-PROGRESSION_rev2.0.md](FS-PROGRESSION_rev2.0.md) | Забег, профиль и сохранение | 11 |
| [FS-TECH_rev2.0.md](FS-TECH_rev2.0.md) | Технические требования, представление и испытания | 9 |

[FS-OPEN_rev2.0.md](FS-OPEN_rev2.0.md) — полный реестр 129 первичных тем и смежных остатков.

## Действующие решения по пакетам

### G01

Доступ к корпусу и первое место вместе; лимит по корпусу, линии по классу; восполнение бесплатно, в бою, штраф оснащения по свойству, ускорение глобально. Предметы изготавливаются мгновенно. Дефицит постоянных соединений прежде свободного флота по циклическим пресетам. База может сражаться без флота.

Источник: FS-INT-G01_rev1.0.md §§2–4; применяются уточнения ниже.

### G02

Слияние одинаковых предметов повышает тир, платное улучшение — уровень внутри тира, редкость фиксирована. Высший тир лучше по назначению, с компромиссами. Совместимый модуль может давать функцию. Один экземпляр на позицию пресета, общий для кораблей этого пресета; гибель не уничтожает предмет. Предпросмотр отдельной операции и немедленное применение только в допустимый период: G06-03 запрещает рефит кораблей во время активной волны.

Источник: FS-INT-G02_rev1.0.md §§2–4; применяются уточнения ниже.

### G03

Первый контакт останавливает обычный снаряд; область может задеть несколько объектов. ПРО перехватывает ракеты и выбранные обычные снаряды, ближайшая угрожающая ракета приоритетна среди таких ракет. Допустимы разные модели ручного и автономного движения при близком поведении. Упрощения только после сравнительной проверки. Автоогонь проходит через малых союзников, блокируется крупными без урона им; ручной дружественный огонь разрешён кроме базы.

Источник: FS-INT-G03_rev1.0.md §§2–4; применяются уточнения ниже.

### G04

Индивидуальный приказ > соединение > флот > стандартная задача. После завершения — очередь, затем нижестоящая задача. Ведущий заменяется автоматически. На карте пилотируемый корабль сохраняет курс/скорость, нового ручного огня нет. Координата через плоскость и высоту. Враги не отступают из-за истощения оружейной энергии. G10-02 задаёт пределы информации.

Источник: FS-INT-G04_rev1.0.md §§2–4; применяются уточнения ниже.

### G05

Носитель в тылу основной группы, иначе держит дистанцию. Палубные единицы не пилотируются и не получают прямых приказов, наблюдение доступно. Их гибель без отдельного металлолома, предметов и чертежей; потенциал в награде носителя. Локальные лимиты, каскад гибели. Приоритет ремонта/отхода и безоружный враг-ремонтник отложены.

Источник: FS-INT-G05_rev1.0.md §§2–4; применяются уточнения ниже.

### G06

Итоговый целевой бюджет обычных волн строго растёт. Случайные допустимые сборки, без оптимизации противника. Авиагруппа внутри состояния носителя, не самостоятельный участник волны. Скрытые усиления отложены. G06-03: после завершения предыдущей и начисления наград до новых расходов формируется неизменный состав; вход — приобретённые лимиты по корпусам, база и номер волны, не живой флот. Сетки и вооружение видны, качество скрыто в предпросмотре.

Источник: FS-INT-G06_rev1.0.md §§2–4; применяются уточнения ниже.

### G07

Сфера, слабая постоянная сетка и предупреждение; враги уязвимы после входа, снаряды исчезают на границе. Первая волна ручная. Ручная подготовка без таймера принудительного вызова, автоматическая после завершения всех волн и подготовки. Наложение отложено G06-03, первоначально одна активная волна. Босс после завершения предыдущих, победа после уничтожения всего самостоятельного состава; гибель базы имеет приоритет. Пауза и скорость по прежним правилам.

Источник: FS-INT-G07_rev1.0.md §§2–4; применяются уточнения ниже.

### G08

Металлолом единственная валюта забега. Базовая награда по мощности противника; независимые добыча и чертёж. Особая награда гарантирует ценный предмет среди вариантов, выбор неизвестного предмета открывает чертёж; одна выбранная награда, не двойная. Платный мгновенный ремонт базы только после завершения всех вызванных волн. Бонус риска отложен вместе с наложением.

Источник: FS-INT-G08_rev1.0.md §§2–4; применяются уточнения ниже.

### G09

Постоянный профиль отдельно от активного боя; начисления на этапах и в конце только ещё не выданная часть. Корректный выход сохраняет активный бой, аварийное восстановление последнего корректного снимка при наличии с предупреждением; повторных выплат нет, обычный откат запрещён. Незабранные награды исчезают лишь при окончательном завершении. Победа независимо от стартовой конфигурации и бонусов, сохраняется после поражения в бесконечности.

Источник: FS-INT-G09_rev1.0.md §§2–4; применяются уточнения ниже.

### G10

Конкретный обнаруженный предмет раскрывается без выдачи чертежа; G06-03 скрывает качество в предпросмотре. Векторы индивидуально вблизи, агрегация/скрытие вдали с сохранением выбранных. Обычная покупка сразу, крупная с подтверждением. Внутренние модули базы невидимы, внешние могут отображаться. G10-02: ИИ знает себя, выбирает цель по классу/дистанции/задаче/простым угрозам, не анализирует вражеские сборки и ресурсы, реагирует на прибывших; единое ядро, специализированные данные, усложнение только по результатам тестов.

Источник: FS-INT-G10_rev1.0.md §§2–4; применяются уточнения ниже.

### G11

100 самостоятельных кораблей обеих сторон — испытательный ориентир, база и зависимые единицы дополнительно. Резерв восполнения приобретённых прав и учёт потенциальной авиации. Политика переполнения после испытаний. Игровой рейтинг не технический бюджет. При перегрузке замедление без пропуска критических событий.

Источник: FS-INT-G11_rev1.0.md §§2–4; применяются уточнения ниже.

### G12

Отдельные Unity-проект и приватный репозиторий; перенос First Contact только после аудита. P2 — минимальный полноценный забег: база, выпуск и восполнение, ограниченный каталог, металлолом, волны, простое командование, финальный противник и результат. Остальное после приёмки цикла. Точное распределение INT-05.

Источник: FS-INT-G12_rev1.0.md §§2–4; применяются уточнения ниже.

## Поздние поправки

| Стык | Действующая норма | Адреса и контрольная точка |
|---|---|---|
| G02/G06-03 | Рефит кораблей только между волнами; пауза и ожидание прибытий не обходят активную фазу. Восполнение продолжается. | C02-10/13, C05-09, C07-06, C08-04. Косвенные операции и рефит базы отдельно перед реализацией. |
| G06-03/G08 | После завершения и положенных наград до новых расходов фиксируется следующая волна; права выбора награды сохраняются, не требовать немедленного выбора. | C05-02, C06-04/05, C07-04; порядок одновременных операций и начальная генерация открыты. |
| G06-03/G06-02/G11 | Номинал по приобретённым лимитам корпусов, базе и номеру; строгий рост целевого бюджета обычных волн. Фактическая мощность и техническая вместимость раздельны. | C01-12, C05-01/04, C08-09/10; формула, база/мета/качество и насыщение открыты. |
| G06-03/G10-01 | Предпросмотр групп и сеток, качество скрыто; чтение не выдаёт предмет или чертёж. | C05-05, C06-03, C08-03; раскрытие итоговых характеристик и инспекция прибывших открыты. |
| G06-03/G07/G08 | Наложение и бонус риска отложены, первоначально одна активная волна; полная концепция не урезана. | C05-06/10, C06-04; INT-05 и последующее отдельное обсуждение. |
| G10-02/G04/G03 | ИИ знает своё оснащение; класс, дистанция, задача, простые угрозы; не анализирует сборку/качество/ресурсы врага; только прибывшие; единое ядро с разными задачами/риском; специализированные данные; усложнение по выявленной проблеме. | C04-05/06/07/08/14, C08-03; алгоритмы, частоты и детали угрозы/специализированных данных открыты. |
| G05/G06-04/G08/G11 | Авиация отдельный боевой объект, входит в состояние носителя, не самостоятельный участник/источник награды; отдельный учёт нагрузки. | C01-06, C04-11/12, C05-07/10, C06-02/03, C08-09; каскад и вместимость перед реализацией. |
| G07-06/G09-04 | Одновременная гибель базы и последнего врага до победы — поражение. Уже подтверждённая победа не отменяется последующим поражением в бесконечности или восстановлением. | C03-10, C05-11/12, C07-03/08/09; точный порядок последнего тика и начисления открыты. |
| G08-03/G07 | Платный ремонт базы только после завершения всех вызванных волн, включая ожидающих прибытия. | C05-07/09, C06-06; цена и атомарность позднее. |
| G09/G08 | Временные ресурсы и права выбора отделены от постоянного профиля и ранее выданной части мета-награды. | C06-05/08, C07-01/02/06/08/09; протокол записи и согласование снимков открыты. |
| G11/G03 | Резерв для приобретённых прав, 100 самостоятельных кораблей — эталон, а не предел; нет статистической замены и фиктивных смертей. | C02-05, C03-11, C08-09–12; политика после измерений, не обещание FPS. |
| G12 | FC заморожен, FS независим; минимальный полноценный забег, не вся концепция. | C08-12, C01–C07 в применимой части; точный объём INT-05, последовательность INT-06. |

## Дословные семь принципов G10-02

1. ИИ знает необходимые характеристики собственного корабля и установленных систем.
2. При выборе врага учитываются класс, расстояние, задача и простые признаки угрозы.
3. ИИ не анализирует вражеские сборки, качество модулей и остаток ресурсов противника.
4. ИИ не предсказывает будущие волны и реагирует на уже прибывших противников.
5. Союзники и противники используют единое ядро поведения с различными задачами и политиками риска.
6. Специализированные системы — турели, ПРО, ремонт и авиация — используют необходимые им данные.
7. Усложнение поведения допускается только после выявления конкретной проблемы в испытаниях.

## Указатель карточек

| ID | Назначение | Основной документ |
|---|---|---|
| [C01-01](FS-MODULES_rev2.0.md#c01-01) | Определение и изменяемый экземпляр | FS-MODULES_rev2.0.md |
| [C01-02](FS-BASE_rev2.0.md#c01-02) | Корпус, класс, право и желаемое число | FS-BASE_rev2.0.md |
| [C01-03](FS-MODULES_rev2.0.md#c01-03) | Пресет и итоговые характеристики | FS-MODULES_rev2.0.md |
| [C01-04](FS-BASE_rev2.0.md#c01-04) | Производственное задание и выпущенная единица | FS-BASE_rev2.0.md |
| [C01-05](FS-COMBAT_rev2.0.md#c01-05) | Боевой объект и фактическое состояние | FS-COMBAT_rev2.0.md |
| [C01-06](FS-SHIPS_rev2.0.md#c01-06) | Носитель и зависимая авиагруппа | FS-SHIPS_rev2.0.md |
| [C01-07](FS-CONTROL_rev2.0.md#c01-07) | Приказы, соединения и режим управления | FS-CONTROL_rev2.0.md |
| [C01-08](FS-WAVES_rev2.0.md#c01-08) | Волна и фиксированное описание | FS-WAVES_rev2.0.md |
| [C01-09](FS-ECONOMY_rev2.0.md#c01-09) | Экономические права и события | FS-ECONOMY_rev2.0.md |
| [C01-10](FS-PROGRESSION_rev2.0.md#c01-10) | Забег и постоянный профиль | FS-PROGRESSION_rev2.0.md |
| [C01-11](FS-TECH_rev2.0.md#c01-11) | Данные для потребителей | FS-TECH_rev2.0.md |
| [C01-12](FS-WAVES_rev2.0.md#c01-12) | Три разных оценки мощности и вместимости | FS-WAVES_rev2.0.md |
| [C02-01](FS-BASE_rev2.0.md#c02-01) | Разблокировка корпуса и приобретение места | FS-BASE_rev2.0.md |
| [C02-02](FS-BASE_rev2.0.md#c02-02) | Желаемый состав и права на восполнение | FS-BASE_rev2.0.md |
| [C02-03](FS-BASE_rev2.0.md#c02-03) | Линии производства и глобальная скорость | FS-BASE_rev2.0.md |
| [C02-04](FS-BASE_rev2.0.md#c02-04) | Выбор следующего задания и соединения | FS-BASE_rev2.0.md |
| [C02-05](FS-BASE_rev2.0.md#c02-05) | Ангар, выпуск и технический резерв | FS-BASE_rev2.0.md |
| [C02-06](FS-BASE_rev2.0.md#c02-06) | Потеря корабля, остановка производства | FS-BASE_rev2.0.md |
| [C02-07](FS-ECONOMY_rev2.0.md#c02-07) | Мгновенное изготовление и склад | FS-ECONOMY_rev2.0.md |
| [C02-08](FS-MODULES_rev2.0.md#c02-08) | Склад, пресет и владение предметом | FS-MODULES_rev2.0.md |
| [C02-09](FS-MODULES_rev2.0.md#c02-09) | Совместимость, сетка и расчёт характеристик | FS-MODULES_rev2.0.md |
| [C02-10](FS-MODULES_rev2.0.md#c02-10) | Предпросмотр и допустимый рефит кораблей | FS-MODULES_rev2.0.md |
| [C02-11](FS-MODULES_rev2.0.md#c02-11) | Слияние, улучшение, переработка | FS-MODULES_rev2.0.md |
| [C02-12](FS-MODULES_rev2.0.md#c02-12) | Редактор, копирование и автосборка | FS-MODULES_rev2.0.md |
| [C02-13](FS-BASE_rev2.0.md#c02-13) | Согласование с фазой волны, базой и экономикой | FS-BASE_rev2.0.md |
| [C03-01](FS-SHIPS_rev2.0.md#c03-01) | Движение и исполнительное состояние | FS-SHIPS_rev2.0.md |
| [C03-02](FS-SHIPS_rev2.0.md#c03-02) | Контакты корпусов и граница | FS-SHIPS_rev2.0.md |
| [C03-03](FS-COMBAT_rev2.0.md#c03-03) | Принятие команды огня и оружейная энергия | FS-COMBAT_rev2.0.md |
| [C03-04](FS-COMBAT_rev2.0.md#c03-04) | Обычный летящий снаряд | FS-COMBAT_rev2.0.md |
| [C03-05](FS-COMBAT_rev2.0.md#c03-05) | Ракеты и взрыватели | FS-COMBAT_rev2.0.md |
| [C03-06](FS-COMBAT_rev2.0.md#c03-06) | Непрерывный луч и дискретная очередь | FS-COMBAT_rev2.0.md |
| [C03-07](FS-COMBAT_rev2.0.md#c03-07) | Союзный огонь и действительный контакт | FS-COMBAT_rev2.0.md |
| [C03-08](FS-COMBAT_rev2.0.md#c03-08) | Перехват ПРО | FS-COMBAT_rev2.0.md |
| [C03-09](FS-COMBAT_rev2.0.md#c03-09) | Щиты, корпус и допустимый урон | FS-COMBAT_rev2.0.md |
| [C03-10](FS-COMBAT_rev2.0.md#c03-10) | Факт гибели и потребители | FS-COMBAT_rev2.0.md |
| [C03-11](FS-TECH_rev2.0.md#c03-11) | Наблюдение и проверяемые упрощения | FS-TECH_rev2.0.md |
| [C04-01](FS-CONTROL_rev2.0.md#c04-01) | Иерархия задач и очередь | FS-CONTROL_rev2.0.md |
| [C04-02](FS-CONTROL_rev2.0.md#c04-02) | Пространственные и объектные приказы | FS-CONTROL_rev2.0.md |
| [C04-03](FS-CONTROL_rev2.0.md#c04-03) | Соединение, ведущий и восполнение | FS-CONTROL_rev2.0.md |
| [C04-04](FS-CONTROL_rev2.0.md#c04-04) | Ручной режим, карта и передача управления | FS-CONTROL_rev2.0.md |
| [C04-05](FS-AI_rev2.0.md#c04-05) | Граница данных ИИ и выбор цели | FS-AI_rev2.0.md |
| [C04-06](FS-AI_rev2.0.md#c04-06) | Исполнение боевой задачи по оснащению | FS-AI_rev2.0.md |
| [C04-07](FS-AI_rev2.0.md#c04-07) | Самосохранение и политика сторон | FS-AI_rev2.0.md |
| [C04-08](FS-AI_rev2.0.md#c04-08) | Автономные орудия и исполнение огня | FS-AI_rev2.0.md |
| [C04-09](FS-AI_rev2.0.md#c04-09) | Стандартная оборона и выполнение задач врага | FS-AI_rev2.0.md |
| [C04-10](FS-AI_rev2.0.md#c04-10) | Носитель и позиция поддержки | FS-AI_rev2.0.md |
| [C04-11](FS-SHIPS_rev2.0.md#c04-11) | Локальное производство и управление авиагруппой | FS-SHIPS_rev2.0.md |
| [C04-12](FS-SHIPS_rev2.0.md#c04-12) | Каскад гибели носителя, волна и награды | FS-SHIPS_rev2.0.md |
| [C04-13](FS-SHIPS_rev2.0.md#c04-13) | Внешний ремонт и его ограничения | FS-SHIPS_rev2.0.md |
| [C04-14](FS-AI_rev2.0.md#c04-14) | Тактические обновления и исполнительный цикл | FS-AI_rev2.0.md |
| [C05-01](FS-WAVES_rev2.0.md#c05-01) | Номинальный потенциал и целевой бюджет | FS-WAVES_rev2.0.md |
| [C05-02](FS-WAVES_rev2.0.md#c05-02) | Закрытие волны и фиксация следующего манифеста | FS-WAVES_rev2.0.md |
| [C05-03](FS-WAVES_rev2.0.md#c05-03) | Генерация допустимых конфигураций | FS-WAVES_rev2.0.md |
| [C05-04](FS-WAVES_rev2.0.md#c05-04) | Фактическая оценка силы и техническая вместимость | FS-WAVES_rev2.0.md |
| [C05-05](FS-WAVES_rev2.0.md#c05-05) | Предпросмотр и граница сведений | FS-WAVES_rev2.0.md |
| [C05-06](FS-WAVES_rev2.0.md#c05-06) | Вызов, подготовка и режим времени | FS-WAVES_rev2.0.md |
| [C05-07](FS-WAVES_rev2.0.md#c05-07) | Прибытие и принадлежность волне | FS-WAVES_rev2.0.md |
| [C05-08](FS-WAVES_rev2.0.md#c05-08) | Граница арены и допуск воздействия | FS-WAVES_rev2.0.md |
| [C05-09](FS-WAVES_rev2.0.md#c05-09) | Пауза и допустимость операций | FS-WAVES_rev2.0.md |
| [C05-10](FS-WAVES_rev2.0.md#c05-10) | Завершение обычной, особой и боссовой волны | FS-WAVES_rev2.0.md |
| [C05-11](FS-WAVES_rev2.0.md#c05-11) | Терминальный исход и остановка боевых фактов | FS-WAVES_rev2.0.md |
| [C05-12](FS-WAVES_rev2.0.md#c05-12) | Обычная победа и бесконечное продолжение | FS-WAVES_rev2.0.md |
| [C06-01](FS-ECONOMY_rev2.0.md#c06-01) | Баланс металлолома и допустимые расходы | FS-ECONOMY_rev2.0.md |
| [C06-02](FS-ECONOMY_rev2.0.md#c06-02) | Награда за уничтожение самостоятельного врага | FS-ECONOMY_rev2.0.md |
| [C06-03](FS-ECONOMY_rev2.0.md#c06-03) | Обычная добыча, экземпляр и чертёж | FS-ECONOMY_rev2.0.md |
| [C06-04](FS-ECONOMY_rev2.0.md#c06-04) | Награда завершения и стык новой волны | FS-ECONOMY_rev2.0.md |
| [C06-05](FS-ECONOMY_rev2.0.md#c06-05) | Особая награда и отложенное право выбора | FS-ECONOMY_rev2.0.md |
| [C06-06](FS-ECONOMY_rev2.0.md#c06-06) | Межволновой платный ремонт базы | FS-ECONOMY_rev2.0.md |
| [C06-07](FS-ECONOMY_rev2.0.md#c06-07) | Цены, операции оснащения и жизнеспособность | FS-ECONOMY_rev2.0.md |
| [C06-08](FS-ECONOMY_rev2.0.md#c06-08) | Экономическая статистика и передача в сохранение | FS-ECONOMY_rev2.0.md |
| [C07-01](FS-PROGRESSION_rev2.0.md#c07-01) | Постоянный профиль, активный забег и старт | FS-PROGRESSION_rev2.0.md |
| [C07-02](FS-PROGRESSION_rev2.0.md#c07-02) | Право на постоянную награду и однократное начисление | FS-PROGRESSION_rev2.0.md |
| [C07-03](FS-PROGRESSION_rev2.0.md#c07-03) | Обычная победа, открытие сложности и бесконечность | FS-PROGRESSION_rev2.0.md |
| [C07-04](FS-PROGRESSION_rev2.0.md#c07-04) | Согласованный снимок: идентичность, фаза и волны | FS-PROGRESSION_rev2.0.md |
| [C07-05](FS-PROGRESSION_rev2.0.md#c07-05) | Согласованный снимок: бой, команды и зависимые объекты | FS-PROGRESSION_rev2.0.md |
| [C07-06](FS-PROGRESSION_rev2.0.md#c07-06) | Согласованный снимок: верфь, склад, награды и статистика | FS-PROGRESSION_rev2.0.md |
| [C07-07](FS-PROGRESSION_rev2.0.md#c07-07) | Корректный выход и безопасная фиксация | FS-PROGRESSION_rev2.0.md |
| [C07-08](FS-PROGRESSION_rev2.0.md#c07-08) | Аварийное восстановление и согласование с профилем | FS-PROGRESSION_rev2.0.md |
| [C07-09](FS-PROGRESSION_rev2.0.md#c07-09) | Окончательное закрытие, история и новый забег | FS-PROGRESSION_rev2.0.md |
| [C07-10](FS-PROGRESSION_rev2.0.md#c07-10) | Локальность, совместимость и границы восстановления | FS-PROGRESSION_rev2.0.md |
| [C08-01](FS-CONTROL_rev2.0.md#c08-01) | Выделение, инспекция, камера и право управления | FS-CONTROL_rev2.0.md |
| [C08-02](FS-CONTROL_rev2.0.md#c08-02) | Тактическая карта и масштаб отображения | FS-CONTROL_rev2.0.md |
| [C08-03](FS-CONTROL_rev2.0.md#c08-03) | Разрешённая информация о предмете, волне и цель ИИ | FS-CONTROL_rev2.0.md |
| [C08-04](FS-CONTROL_rev2.0.md#c08-04) | Экраны, предпросмотр, команды и подтверждение расходов | FS-CONTROL_rev2.0.md |
| [C08-05](FS-CONTROL_rev2.0.md#c08-05) | HUD, сводки и статистика | FS-CONTROL_rev2.0.md |
| [C08-06](FS-TECH_rev2.0.md#c08-06) | Модели, внешнее оснащение, значки и граница | FS-TECH_rev2.0.md |
| [C08-07](FS-TECH_rev2.0.md#c08-07) | Трассеры, эффекты, звук и камера как потребители событий | FS-TECH_rev2.0.md |
| [C08-08](FS-TECH_rev2.0.md#c08-08) | Игровое время, пауза и перегрузка | FS-TECH_rev2.0.md |
| [C08-09](FS-TECH_rev2.0.md#c08-09) | Технический бюджет и резерв игрока | FS-TECH_rev2.0.md |
| [C08-10](FS-TECH_rev2.0.md#c08-10) | Насыщение и допуск действий: явная отсрочка | FS-TECH_rev2.0.md |
| [C08-11](FS-TECH_rev2.0.md#c08-11) | Эталонные нагрузки и измеряемые упрощения | FS-TECH_rev2.0.md |
| [C08-12](FS-TECH_rev2.0.md#c08-12) | Граница технического проектирования и независимость представления | FS-TECH_rev2.0.md |

## Полная трассировка 199 записей

Исторические формулировки и статусы исходного аудита сохранены в архивном FS-DECISIONS §5. Актуальный смысл — в карточках, поздних поправках и реестре открытых вопросов; ниже нет переоткрытия согласованных концепций.

| ID | Группа / первичный блок | Тематическая спецификация | Актуальные карточки |
|---|---|---|---|
| INT-CTRL-04 | G01 / C02 | [FS-CONTROL_rev2.0.md](FS-CONTROL_rev2.0.md) | [C02-04](FS-BASE_rev2.0.md#c02-04) |
| INT-ECO-01 | G01 / C02 | [FS-ECONOMY_rev2.0.md](FS-ECONOMY_rev2.0.md) | [C02-01](FS-BASE_rev2.0.md#c02-01) |
| INT-ECO-02 | G01 / C02 | [FS-ECONOMY_rev2.0.md](FS-ECONOMY_rev2.0.md) | [C02-01](FS-BASE_rev2.0.md#c02-01), [C02-02](FS-BASE_rev2.0.md#c02-02), [C02-03](FS-BASE_rev2.0.md#c02-03) |
| INT-ECO-12 | G01 / C02 | [FS-ECONOMY_rev2.0.md](FS-ECONOMY_rev2.0.md) | [C02-03](FS-BASE_rev2.0.md#c02-03), [C02-07](FS-ECONOMY_rev2.0.md#c02-07) |
| INT-PROG-08 | G01 / C02 | [FS-PROGRESSION_rev2.0.md](FS-PROGRESSION_rev2.0.md) | [C02-06](FS-BASE_rev2.0.md#c02-06), [C02-13](FS-BASE_rev2.0.md#c02-13) |
| LEG-BASE-03 | G01 / C02 | [FS-BASE_rev2.0.md](FS-BASE_rev2.0.md) | [C02-02](FS-BASE_rev2.0.md#c02-02), [C02-05](FS-BASE_rev2.0.md#c02-05) |
| LEG-BASE-04 | G01 / C02 | [FS-BASE_rev2.0.md](FS-BASE_rev2.0.md) | [C02-03](FS-BASE_rev2.0.md#c02-03) |
| LEG-BASE-05 | G01 / C02 | [FS-BASE_rev2.0.md](FS-BASE_rev2.0.md) | [C02-05](FS-BASE_rev2.0.md#c02-05) |
| LEG-MODULES-05 | G01 / C02 | [FS-MODULES_rev2.0.md](FS-MODULES_rev2.0.md) | [C02-03](FS-BASE_rev2.0.md#c02-03) |
| LEG-SHIPS-01 | G01 / C02 | [FS-SHIPS_rev2.0.md](FS-SHIPS_rev2.0.md) | [C02-01](FS-BASE_rev2.0.md#c02-01) |
| LEG-SHIPS-11 | G01 / C02 | [FS-SHIPS_rev2.0.md](FS-SHIPS_rev2.0.md) | [C02-03](FS-BASE_rev2.0.md#c02-03) |
| INT-CTRL-14 | G02 / C02 | [FS-CONTROL_rev2.0.md](FS-CONTROL_rev2.0.md) | [C02-10](FS-MODULES_rev2.0.md#c02-10) |
| INT-ECO-03 | G02 / C02 | [FS-ECONOMY_rev2.0.md](FS-ECONOMY_rev2.0.md) | [C02-07](FS-ECONOMY_rev2.0.md#c02-07) |
| INT-ECO-04 | G02 / C02 | [FS-ECONOMY_rev2.0.md](FS-ECONOMY_rev2.0.md) | [C02-11](FS-MODULES_rev2.0.md#c02-11) |
| INT-ECO-05 | G02 / C02 | [FS-ECONOMY_rev2.0.md](FS-ECONOMY_rev2.0.md) | [C02-11](FS-MODULES_rev2.0.md#c02-11) |
| INT-PROG-07 | G02 / C02 | [FS-PROGRESSION_rev2.0.md](FS-PROGRESSION_rev2.0.md) | [C02-09](FS-MODULES_rev2.0.md#c02-09) |
| INT-PROG-10 | G02 / C02 | [FS-PROGRESSION_rev2.0.md](FS-PROGRESSION_rev2.0.md) | [C02-01](FS-BASE_rev2.0.md#c02-01), [C02-08](FS-MODULES_rev2.0.md#c02-08) |
| INT-PROG-15 | G02 / C02 | [FS-PROGRESSION_rev2.0.md](FS-PROGRESSION_rev2.0.md) | [C02-09](FS-MODULES_rev2.0.md#c02-09) |
| INT-TECH-24 | G02 / C02 | [FS-TECH_rev2.0.md](FS-TECH_rev2.0.md) | [C02-08](FS-MODULES_rev2.0.md#c02-08), [C02-09](FS-MODULES_rev2.0.md#c02-09), [C02-10](FS-MODULES_rev2.0.md#c02-10) |
| LEG-BASE-06 | G02 / C02 | [FS-BASE_rev2.0.md](FS-BASE_rev2.0.md) | [C02-04](FS-BASE_rev2.0.md#c02-04), [C02-05](FS-BASE_rev2.0.md#c02-05), [C02-12](FS-MODULES_rev2.0.md#c02-12) |
| LEG-BASE-07 | G02 / C02 | [FS-BASE_rev2.0.md](FS-BASE_rev2.0.md) | [C02-10](FS-MODULES_rev2.0.md#c02-10) |
| LEG-COMBAT-14 | G02 / C02 | [FS-COMBAT_rev2.0.md](FS-COMBAT_rev2.0.md) | [C02-09](FS-MODULES_rev2.0.md#c02-09) |
| LEG-MODULES-01 | G02 / C02 | [FS-MODULES_rev2.0.md](FS-MODULES_rev2.0.md) | [C02-09](FS-MODULES_rev2.0.md#c02-09) |
| LEG-MODULES-02 | G02 / C02 | [FS-MODULES_rev2.0.md](FS-MODULES_rev2.0.md) | [C02-09](FS-MODULES_rev2.0.md#c02-09) |
| LEG-MODULES-03 | G02 / C02 | [FS-MODULES_rev2.0.md](FS-MODULES_rev2.0.md) | [C02-09](FS-MODULES_rev2.0.md#c02-09) |
| LEG-MODULES-04 | G02 / C02 | [FS-MODULES_rev2.0.md](FS-MODULES_rev2.0.md) | [C02-09](FS-MODULES_rev2.0.md#c02-09) |
| LEG-MODULES-06 | G02 / C02 | [FS-MODULES_rev2.0.md](FS-MODULES_rev2.0.md) | [C02-09](FS-MODULES_rev2.0.md#c02-09) |
| LEG-MODULES-07 | G02 / C02 | [FS-MODULES_rev2.0.md](FS-MODULES_rev2.0.md) | [C02-11](FS-MODULES_rev2.0.md#c02-11) |
| LEG-MODULES-08 | G02 / C02 | [FS-MODULES_rev2.0.md](FS-MODULES_rev2.0.md) | [C02-11](FS-MODULES_rev2.0.md#c02-11) |
| LEG-MODULES-10 | G02 / C02 | [FS-MODULES_rev2.0.md](FS-MODULES_rev2.0.md) | [C02-12](FS-MODULES_rev2.0.md#c02-12) |
| LEG-MODULES-11 | G02 / C02 | [FS-MODULES_rev2.0.md](FS-MODULES_rev2.0.md) | [C02-08](FS-MODULES_rev2.0.md#c02-08), [C02-12](FS-MODULES_rev2.0.md#c02-12) |
| LEG-SHIPS-02 | G02 / C02 | [FS-SHIPS_rev2.0.md](FS-SHIPS_rev2.0.md) | [C02-09](FS-MODULES_rev2.0.md#c02-09) |
| LEG-SHIPS-10 | G02 / C02 | [FS-SHIPS_rev2.0.md](FS-SHIPS_rev2.0.md) | [C02-09](FS-MODULES_rev2.0.md#c02-09) |
| A-O07 | G03 / C03 | [FS-AI_rev2.0.md](FS-AI_rev2.0.md) | [C03-07](FS-COMBAT_rev2.0.md#c03-07) |
| INT-AI-03 | G03 / C03 | [FS-AI_rev2.0.md](FS-AI_rev2.0.md) | [C03-01](FS-SHIPS_rev2.0.md#c03-01), [C03-02](FS-SHIPS_rev2.0.md#c03-02) |
| INT-AI-06 | G03 / C03 | [FS-AI_rev2.0.md](FS-AI_rev2.0.md) | [C03-08](FS-COMBAT_rev2.0.md#c03-08) |
| INT-AI-07 | G03 / C03 | [FS-AI_rev2.0.md](FS-AI_rev2.0.md) | [C03-07](FS-COMBAT_rev2.0.md#c03-07) |
| INT-CTRL-09 | G03 / C03 | [FS-CONTROL_rev2.0.md](FS-CONTROL_rev2.0.md) | [C03-11](FS-TECH_rev2.0.md#c03-11) |
| INT-TECH-06 | G03 / C03 | [FS-TECH_rev2.0.md](FS-TECH_rev2.0.md) | [C03-01](FS-SHIPS_rev2.0.md#c03-01), [C03-11](FS-TECH_rev2.0.md#c03-11) |
| INT-TECH-07 | G03 / C03 | [FS-TECH_rev2.0.md](FS-TECH_rev2.0.md) | [C03-11](FS-TECH_rev2.0.md#c03-11) |
| INT-TECH-08 | G03 / C03 | [FS-TECH_rev2.0.md](FS-TECH_rev2.0.md) | [C03-04](FS-COMBAT_rev2.0.md#c03-04), [C03-05](FS-COMBAT_rev2.0.md#c03-05), [C03-08](FS-COMBAT_rev2.0.md#c03-08), [C03-10](FS-COMBAT_rev2.0.md#c03-10) |
| INT-TECH-14 | G03 / C03 | [FS-TECH_rev2.0.md](FS-TECH_rev2.0.md) | [C03-11](FS-TECH_rev2.0.md#c03-11) |
| INT-WAV-07 | G03 / C03 | [FS-WAVES_rev2.0.md](FS-WAVES_rev2.0.md) | [C03-04](FS-COMBAT_rev2.0.md#c03-04), [C03-05](FS-COMBAT_rev2.0.md#c03-05) |
| LEG-BASE-02 | G03 / C03 | [FS-BASE_rev2.0.md](FS-BASE_rev2.0.md) | [C03-02](FS-SHIPS_rev2.0.md#c03-02), [C03-07](FS-COMBAT_rev2.0.md#c03-07) |
| LEG-COMBAT-01 | G03 / C03 | [FS-COMBAT_rev2.0.md](FS-COMBAT_rev2.0.md) | [C03-04](FS-COMBAT_rev2.0.md#c03-04), [C03-09](FS-COMBAT_rev2.0.md#c03-09) |
| LEG-COMBAT-02 | G03 / C03 | [FS-COMBAT_rev2.0.md](FS-COMBAT_rev2.0.md) | [C03-08](FS-COMBAT_rev2.0.md#c03-08) |
| LEG-COMBAT-03 | G03 / C03 | [FS-COMBAT_rev2.0.md](FS-COMBAT_rev2.0.md) | [C03-08](FS-COMBAT_rev2.0.md#c03-08) |
| LEG-COMBAT-04 | G03 / C03 | [FS-COMBAT_rev2.0.md](FS-COMBAT_rev2.0.md) | [C03-08](FS-COMBAT_rev2.0.md#c03-08) |
| LEG-COMBAT-05 | G03 / C03 | [FS-COMBAT_rev2.0.md](FS-COMBAT_rev2.0.md) | [C03-03](FS-COMBAT_rev2.0.md#c03-03), [C03-05](FS-COMBAT_rev2.0.md#c03-05) |
| LEG-COMBAT-06 | G03 / C03 | [FS-COMBAT_rev2.0.md](FS-COMBAT_rev2.0.md) | [C03-04](FS-COMBAT_rev2.0.md#c03-04), [C03-05](FS-COMBAT_rev2.0.md#c03-05) |
| LEG-COMBAT-07 | G03 / C03 | [FS-COMBAT_rev2.0.md](FS-COMBAT_rev2.0.md) | [C03-06](FS-COMBAT_rev2.0.md#c03-06), [C03-10](FS-COMBAT_rev2.0.md#c03-10) |
| LEG-COMBAT-09 | G03 / C03 | [FS-COMBAT_rev2.0.md](FS-COMBAT_rev2.0.md) | [C03-03](FS-COMBAT_rev2.0.md#c03-03), [C03-06](FS-COMBAT_rev2.0.md#c03-06) |
| LEG-COMBAT-10 | G03 / C03 | [FS-COMBAT_rev2.0.md](FS-COMBAT_rev2.0.md) | [C03-09](FS-COMBAT_rev2.0.md#c03-09) |
| LEG-COMBAT-11 | G03 / C03 | [FS-COMBAT_rev2.0.md](FS-COMBAT_rev2.0.md) | [C03-07](FS-COMBAT_rev2.0.md#c03-07) |
| LEG-COMBAT-16 | G03 / C03 | [FS-COMBAT_rev2.0.md](FS-COMBAT_rev2.0.md) | [C03-03](FS-COMBAT_rev2.0.md#c03-03) |
| LEG-SHIPS-03 | G03 / C03 | [FS-SHIPS_rev2.0.md](FS-SHIPS_rev2.0.md) | [C03-01](FS-SHIPS_rev2.0.md#c03-01) |
| LEG-SHIPS-04 | G03 / C03 | [FS-SHIPS_rev2.0.md](FS-SHIPS_rev2.0.md) | [C03-02](FS-SHIPS_rev2.0.md#c03-02), [C03-09](FS-COMBAT_rev2.0.md#c03-09) |
| LEG-SHIPS-05 | G03 / C03 | [FS-SHIPS_rev2.0.md](FS-SHIPS_rev2.0.md) | [C03-09](FS-COMBAT_rev2.0.md#c03-09) |
| LEG-SHIPS-06 | G03 / C03 | [FS-SHIPS_rev2.0.md](FS-SHIPS_rev2.0.md) | [C03-01](FS-SHIPS_rev2.0.md#c03-01), [C03-03](FS-COMBAT_rev2.0.md#c03-03) |
| A-O02 | G04 / C04 | [FS-AI_rev2.0.md](FS-AI_rev2.0.md) | [C04-05](FS-AI_rev2.0.md#c04-05), [C04-06](FS-AI_rev2.0.md#c04-06) |
| A-O03 | G04 / C04 | [FS-AI_rev2.0.md](FS-AI_rev2.0.md) | [C04-05](FS-AI_rev2.0.md#c04-05) |
| A-O04 | G04 / C04 | [FS-AI_rev2.0.md](FS-AI_rev2.0.md) | [C04-01](FS-CONTROL_rev2.0.md#c04-01), [C04-05](FS-AI_rev2.0.md#c04-05) |
| A-O05 | G04 / C04 | [FS-AI_rev2.0.md](FS-AI_rev2.0.md) | [C04-06](FS-AI_rev2.0.md#c04-06) |
| A-O06 | G04 / C04 | [FS-AI_rev2.0.md](FS-AI_rev2.0.md) | [C04-06](FS-AI_rev2.0.md#c04-06) |
| A-O08 | G04 / C04 | [FS-AI_rev2.0.md](FS-AI_rev2.0.md) | [C04-07](FS-AI_rev2.0.md#c04-07) |
| A-O09 | G04 / C04 | [FS-AI_rev2.0.md](FS-AI_rev2.0.md) | [C04-03](FS-CONTROL_rev2.0.md#c04-03) |
| A-O10 | G04 / C04 | [FS-AI_rev2.0.md](FS-AI_rev2.0.md) | [C04-01](FS-CONTROL_rev2.0.md#c04-01), [C04-07](FS-AI_rev2.0.md#c04-07) |
| A-O11 | G04 / C04 | [FS-AI_rev2.0.md](FS-AI_rev2.0.md) | [C04-06](FS-AI_rev2.0.md#c04-06) |
| A-O12 | G04 / C04 | [FS-AI_rev2.0.md](FS-AI_rev2.0.md) | [C04-07](FS-AI_rev2.0.md#c04-07) |
| A-O13 | G04 / C04 | [FS-AI_rev2.0.md](FS-AI_rev2.0.md) | [C04-05](FS-AI_rev2.0.md#c04-05), [C04-14](FS-AI_rev2.0.md#c04-14) |
| A-O14 | G04 / C04 | [FS-AI_rev2.0.md](FS-AI_rev2.0.md) | [C04-13](FS-SHIPS_rev2.0.md#c04-13) |
| INT-AI-02 | G04 / C04 | [FS-AI_rev2.0.md](FS-AI_rev2.0.md) | [C04-06](FS-AI_rev2.0.md#c04-06) |
| INT-AI-05 | G04 / C04 | [FS-AI_rev2.0.md](FS-AI_rev2.0.md) | [C04-13](FS-SHIPS_rev2.0.md#c04-13) |
| INT-AI-08 | G04 / C04 | [FS-AI_rev2.0.md](FS-AI_rev2.0.md) | [C04-07](FS-AI_rev2.0.md#c04-07) |
| INT-AI-10 | G04 / C04 | [FS-AI_rev2.0.md](FS-AI_rev2.0.md) | [C04-01](FS-CONTROL_rev2.0.md#c04-01), [C04-03](FS-CONTROL_rev2.0.md#c04-03) |
| INT-AI-11 | G04 / C04 | [FS-AI_rev2.0.md](FS-AI_rev2.0.md) | [C04-01](FS-CONTROL_rev2.0.md#c04-01), [C04-08](FS-AI_rev2.0.md#c04-08) |
| INT-AI-12 | G04 / C04 | [FS-AI_rev2.0.md](FS-AI_rev2.0.md) | [C04-06](FS-AI_rev2.0.md#c04-06), [C04-07](FS-AI_rev2.0.md#c04-07), [C04-09](FS-AI_rev2.0.md#c04-09) |
| INT-AI-14 | G04 / C04 | [FS-AI_rev2.0.md](FS-AI_rev2.0.md) | [C04-09](FS-AI_rev2.0.md#c04-09) |
| INT-AI-15 | G04 / C04 | [FS-AI_rev2.0.md](FS-AI_rev2.0.md) | [C04-05](FS-AI_rev2.0.md#c04-05), [C04-14](FS-AI_rev2.0.md#c04-14) |
| INT-CTRL-01 | G04 / C04 | [FS-CONTROL_rev2.0.md](FS-CONTROL_rev2.0.md) | [C04-02](FS-CONTROL_rev2.0.md#c04-02) |
| INT-CTRL-02 | G04 / C04 | [FS-CONTROL_rev2.0.md](FS-CONTROL_rev2.0.md) | [C04-01](FS-CONTROL_rev2.0.md#c04-01) |
| INT-CTRL-03 | G04 / C04 | [FS-CONTROL_rev2.0.md](FS-CONTROL_rev2.0.md) | [C04-01](FS-CONTROL_rev2.0.md#c04-01), [C04-02](FS-CONTROL_rev2.0.md#c04-02) |
| INT-CTRL-05 | G04 / C04 | [FS-CONTROL_rev2.0.md](FS-CONTROL_rev2.0.md) | [C04-03](FS-CONTROL_rev2.0.md#c04-03) |
| INT-CTRL-08 | G04 / C04 | [FS-CONTROL_rev2.0.md](FS-CONTROL_rev2.0.md) | [C04-04](FS-CONTROL_rev2.0.md#c04-04) |
| INT-TECH-05 | G04 / C04 | [FS-TECH_rev2.0.md](FS-TECH_rev2.0.md) | [C04-14](FS-AI_rev2.0.md#c04-14) |
| INT-WAV-08 | G04 / C04 | [FS-WAVES_rev2.0.md](FS-WAVES_rev2.0.md) | [C04-13](FS-SHIPS_rev2.0.md#c04-13) |
| LEG-COMBAT-12 | G04 / C04 | [FS-COMBAT_rev2.0.md](FS-COMBAT_rev2.0.md) | [C04-04](FS-CONTROL_rev2.0.md#c04-04), [C04-08](FS-AI_rev2.0.md#c04-08) |
| LEG-COMBAT-13 | G04 / C04 | [FS-COMBAT_rev2.0.md](FS-COMBAT_rev2.0.md) | [C04-01](FS-CONTROL_rev2.0.md#c04-01), [C04-04](FS-CONTROL_rev2.0.md#c04-04), [C04-08](FS-AI_rev2.0.md#c04-08) |
| LEG-SHIPS-09 | G04 / C04 | [FS-SHIPS_rev2.0.md](FS-SHIPS_rev2.0.md) | [C04-13](FS-SHIPS_rev2.0.md#c04-13) |
| W-O05 | G04 / C04 | [FS-WAVES_rev2.0.md](FS-WAVES_rev2.0.md) | [C04-13](FS-SHIPS_rev2.0.md#c04-13) |
| INT-AI-04 | G05 / C04 | [FS-AI_rev2.0.md](FS-AI_rev2.0.md) | [C04-10](FS-AI_rev2.0.md#c04-10) |
| INT-AI-13 | G05 / C04 | [FS-AI_rev2.0.md](FS-AI_rev2.0.md) | [C04-11](FS-SHIPS_rev2.0.md#c04-11) |
| INT-CTRL-06 | G05 / C04 | [FS-CONTROL_rev2.0.md](FS-CONTROL_rev2.0.md) | [C04-11](FS-SHIPS_rev2.0.md#c04-11) |
| INT-ECO-07 | G05 / C04 | [FS-ECONOMY_rev2.0.md](FS-ECONOMY_rev2.0.md) | [C04-12](FS-SHIPS_rev2.0.md#c04-12) |
| INT-PROG-09 | G05 / C04 | [FS-PROGRESSION_rev2.0.md](FS-PROGRESSION_rev2.0.md) | [C04-10](FS-AI_rev2.0.md#c04-10) |
| INT-WAV-09 | G05 / C04 | [FS-WAVES_rev2.0.md](FS-WAVES_rev2.0.md) | [C04-11](FS-SHIPS_rev2.0.md#c04-11) |
| INT-WAV-10 | G05 / C04 | [FS-WAVES_rev2.0.md](FS-WAVES_rev2.0.md) | [C04-12](FS-SHIPS_rev2.0.md#c04-12) |
| LEG-COMBAT-15 | G05 / C04 | [FS-COMBAT_rev2.0.md](FS-COMBAT_rev2.0.md) | [C04-12](FS-SHIPS_rev2.0.md#c04-12) |
| LEG-SHIPS-07 | G05 / C04 | [FS-SHIPS_rev2.0.md](FS-SHIPS_rev2.0.md) | [C04-10](FS-AI_rev2.0.md#c04-10), [C04-11](FS-SHIPS_rev2.0.md#c04-11) |
| LEG-SHIPS-08 | G05 / C04 | [FS-SHIPS_rev2.0.md](FS-SHIPS_rev2.0.md) | [C04-11](FS-SHIPS_rev2.0.md#c04-11) |
| W-O02 | G05 / C04 | [FS-WAVES_rev2.0.md](FS-WAVES_rev2.0.md) | [C04-12](FS-SHIPS_rev2.0.md#c04-12) |
| W-O13 | G05 / C04 | [FS-WAVES_rev2.0.md](FS-WAVES_rev2.0.md) | [C04-12](FS-SHIPS_rev2.0.md#c04-12) |
| INT-PROG-06 | G06 / C05 | [FS-PROGRESSION_rev2.0.md](FS-PROGRESSION_rev2.0.md) | [C05-01](FS-WAVES_rev2.0.md#c05-01), [C05-05](FS-WAVES_rev2.0.md#c05-05) |
| INT-PROG-11 | G06 / C05 | [FS-PROGRESSION_rev2.0.md](FS-PROGRESSION_rev2.0.md) | [C05-01](FS-WAVES_rev2.0.md#c05-01) |
| INT-PROG-23 | G06 / C05 | [FS-PROGRESSION_rev2.0.md](FS-PROGRESSION_rev2.0.md) | [C05-01](FS-WAVES_rev2.0.md#c05-01) |
| INT-TECH-04 | G06 / C05 | [FS-TECH_rev2.0.md](FS-TECH_rev2.0.md) | [C05-04](FS-WAVES_rev2.0.md#c05-04) |
| INT-WAV-01 | G06 / C05 | [FS-WAVES_rev2.0.md](FS-WAVES_rev2.0.md) | [C05-03](FS-WAVES_rev2.0.md#c05-03) |
| INT-WAV-02 | G06 / C05 | [FS-WAVES_rev2.0.md](FS-WAVES_rev2.0.md) | [C05-05](FS-WAVES_rev2.0.md#c05-05) |
| INT-WAV-03 | G06 / C05 | [FS-WAVES_rev2.0.md](FS-WAVES_rev2.0.md) | [C05-01](FS-WAVES_rev2.0.md#c05-01) |
| INT-WAV-04 | G06 / C05 | [FS-WAVES_rev2.0.md](FS-WAVES_rev2.0.md) | [C05-02](FS-WAVES_rev2.0.md#c05-02) |
| INT-WAV-11 | G06 / C05 | [FS-WAVES_rev2.0.md](FS-WAVES_rev2.0.md) | [C05-04](FS-WAVES_rev2.0.md#c05-04) |
| INT-WAV-16 | G06 / C05 | [FS-WAVES_rev2.0.md](FS-WAVES_rev2.0.md) | [C05-04](FS-WAVES_rev2.0.md#c05-04) |
| LEG-MODULES-12 | G06 / C05 | [FS-MODULES_rev2.0.md](FS-MODULES_rev2.0.md) | [C05-04](FS-WAVES_rev2.0.md#c05-04) |
| LEG-MODULES-13 | G06 / C05 | [FS-MODULES_rev2.0.md](FS-MODULES_rev2.0.md) | [C05-03](FS-WAVES_rev2.0.md#c05-03) |
| W-O04 | G06 / C05 | [FS-WAVES_rev2.0.md](FS-WAVES_rev2.0.md) | [C05-07](FS-WAVES_rev2.0.md#c05-07) |
| W-O06 | G06 / C05 | [FS-WAVES_rev2.0.md](FS-WAVES_rev2.0.md) | [C05-03](FS-WAVES_rev2.0.md#c05-03) |
| W-O07 | G06 / C05 | [FS-WAVES_rev2.0.md](FS-WAVES_rev2.0.md) | [C05-02](FS-WAVES_rev2.0.md#c05-02) |
| W-O08 | G06 / C05 | [FS-WAVES_rev2.0.md](FS-WAVES_rev2.0.md) | [C05-01](FS-WAVES_rev2.0.md#c05-01) |
| W-O09 | G06 / C05 | [FS-WAVES_rev2.0.md](FS-WAVES_rev2.0.md) | [C05-03](FS-WAVES_rev2.0.md#c05-03) |
| INT-AI-09 | G07 / C05 | [FS-AI_rev2.0.md](FS-AI_rev2.0.md) | [C05-08](FS-WAVES_rev2.0.md#c05-08) |
| INT-CTRL-11 | G07 / C05 | [FS-CONTROL_rev2.0.md](FS-CONTROL_rev2.0.md) | [C05-09](FS-WAVES_rev2.0.md#c05-09) |
| INT-CTRL-12 | G07 / C05 | [FS-CONTROL_rev2.0.md](FS-CONTROL_rev2.0.md) | [C05-06](FS-WAVES_rev2.0.md#c05-06) |
| INT-CTRL-13 | G07 / C05 | [FS-CONTROL_rev2.0.md](FS-CONTROL_rev2.0.md) | [C05-11](FS-WAVES_rev2.0.md#c05-11) |
| INT-CTRL-20 | G07 / C05 | [FS-CONTROL_rev2.0.md](FS-CONTROL_rev2.0.md) | [C05-09](FS-WAVES_rev2.0.md#c05-09) |
| INT-ECO-09 | G07 / C05 | [FS-ECONOMY_rev2.0.md](FS-ECONOMY_rev2.0.md) | [C05-06](FS-WAVES_rev2.0.md#c05-06), [C05-09](FS-WAVES_rev2.0.md#c05-09), [C06-06](FS-ECONOMY_rev2.0.md#c06-06) |
| INT-PROG-03 | G07 / C05 | [FS-PROGRESSION_rev2.0.md](FS-PROGRESSION_rev2.0.md) | [C05-06](FS-WAVES_rev2.0.md#c05-06) |
| INT-PROG-04 | G07 / C05 | [FS-PROGRESSION_rev2.0.md](FS-PROGRESSION_rev2.0.md) | [C05-06](FS-WAVES_rev2.0.md#c05-06) |
| INT-PROG-16 | G07 / C05 | [FS-PROGRESSION_rev2.0.md](FS-PROGRESSION_rev2.0.md) | [C05-10](FS-WAVES_rev2.0.md#c05-10), [C05-11](FS-WAVES_rev2.0.md#c05-11), [C05-12](FS-WAVES_rev2.0.md#c05-12) |
| INT-PROG-17 | G07 / C05 | [FS-PROGRESSION_rev2.0.md](FS-PROGRESSION_rev2.0.md) | [C05-12](FS-WAVES_rev2.0.md#c05-12) |
| INT-PROG-18 | G07 / C05 | [FS-PROGRESSION_rev2.0.md](FS-PROGRESSION_rev2.0.md) | [C05-11](FS-WAVES_rev2.0.md#c05-11) |
| INT-TECH-12 | G07 / C05 | [FS-TECH_rev2.0.md](FS-TECH_rev2.0.md) | [C05-08](FS-WAVES_rev2.0.md#c05-08) |
| INT-TECH-15 | G07 / C05 | [FS-TECH_rev2.0.md](FS-TECH_rev2.0.md) | [C05-11](FS-WAVES_rev2.0.md#c05-11) |
| INT-WAV-05 | G07 / C05 | [FS-WAVES_rev2.0.md](FS-WAVES_rev2.0.md) | [C05-06](FS-WAVES_rev2.0.md#c05-06) |
| INT-WAV-06 | G07 / C05 | [FS-WAVES_rev2.0.md](FS-WAVES_rev2.0.md) | [C05-08](FS-WAVES_rev2.0.md#c05-08) |
| INT-WAV-14 | G07 / C05 | [FS-WAVES_rev2.0.md](FS-WAVES_rev2.0.md) | [C05-10](FS-WAVES_rev2.0.md#c05-10) |
| LEG-BASE-08 | G07 / C05 | [FS-BASE_rev2.0.md](FS-BASE_rev2.0.md) | [C05-09](FS-WAVES_rev2.0.md#c05-09), [C06-06](FS-ECONOMY_rev2.0.md#c06-06) |
| LEG-BASE-09 | G07 / C05 | [FS-BASE_rev2.0.md](FS-BASE_rev2.0.md) | [C05-09](FS-WAVES_rev2.0.md#c05-09) |
| LEG-BASE-10 | G07 / C05 | [FS-BASE_rev2.0.md](FS-BASE_rev2.0.md) | [C05-11](FS-WAVES_rev2.0.md#c05-11) |
| LEG-COMBAT-08 | G07 / C05 | [FS-COMBAT_rev2.0.md](FS-COMBAT_rev2.0.md) | [C05-11](FS-WAVES_rev2.0.md#c05-11) |
| W-O01 | G07 / C05 | [FS-WAVES_rev2.0.md](FS-WAVES_rev2.0.md) | [C05-06](FS-WAVES_rev2.0.md#c05-06) |
| W-O03 | G07 / C05 | [FS-WAVES_rev2.0.md](FS-WAVES_rev2.0.md) | [C05-06](FS-WAVES_rev2.0.md#c05-06) |
| W-O10 | G07 / C05 | [FS-WAVES_rev2.0.md](FS-WAVES_rev2.0.md) | [C05-10](FS-WAVES_rev2.0.md#c05-10) |
| W-O11 | G07 / C05 | [FS-WAVES_rev2.0.md](FS-WAVES_rev2.0.md) | [C05-06](FS-WAVES_rev2.0.md#c05-06) |
| W-O12 | G07 / C05 | [FS-WAVES_rev2.0.md](FS-WAVES_rev2.0.md) | [C05-10](FS-WAVES_rev2.0.md#c05-10) |
| W-O15 | G07 / C05 | [FS-WAVES_rev2.0.md](FS-WAVES_rev2.0.md) | [C05-08](FS-WAVES_rev2.0.md#c05-08) |
| INT-ECO-08 | G08 / C06 | [FS-ECONOMY_rev2.0.md](FS-ECONOMY_rev2.0.md) | [C06-02](FS-ECONOMY_rev2.0.md#c06-02) |
| INT-ECO-10 | G08 / C06 | [FS-ECONOMY_rev2.0.md](FS-ECONOMY_rev2.0.md) | [C06-01](FS-ECONOMY_rev2.0.md#c06-01), [C06-07](FS-ECONOMY_rev2.0.md#c06-07) |
| INT-ECO-13 | G08 / C06 | [FS-ECONOMY_rev2.0.md](FS-ECONOMY_rev2.0.md) | [C06-01](FS-ECONOMY_rev2.0.md#c06-01), [C06-07](FS-ECONOMY_rev2.0.md#c06-07) |
| INT-PROG-05 | G08 / C06 | [FS-PROGRESSION_rev2.0.md](FS-PROGRESSION_rev2.0.md) | [C06-07](FS-ECONOMY_rev2.0.md#c06-07) |
| INT-PROG-13 | G08 / C06 | [FS-PROGRESSION_rev2.0.md](FS-PROGRESSION_rev2.0.md) | [C06-04](FS-ECONOMY_rev2.0.md#c06-04) |
| INT-PROG-14 | G08 / C06 | [FS-PROGRESSION_rev2.0.md](FS-PROGRESSION_rev2.0.md) | [C06-05](FS-ECONOMY_rev2.0.md#c06-05) |
| INT-PROG-20 | G08 / C06 | [FS-PROGRESSION_rev2.0.md](FS-PROGRESSION_rev2.0.md) | [C06-02](FS-ECONOMY_rev2.0.md#c06-02), [C06-08](FS-ECONOMY_rev2.0.md#c06-08) |
| INT-WAV-12 | G08 / C06 | [FS-WAVES_rev2.0.md](FS-WAVES_rev2.0.md) | [C06-03](FS-ECONOMY_rev2.0.md#c06-03), [C06-05](FS-ECONOMY_rev2.0.md#c06-05) |
| INT-WAV-15 | G08 / C06 | [FS-WAVES_rev2.0.md](FS-WAVES_rev2.0.md) | [C06-04](FS-ECONOMY_rev2.0.md#c06-04) |
| LEG-MODULES-09 | G08 / C06 | [FS-MODULES_rev2.0.md](FS-MODULES_rev2.0.md) | [C06-03](FS-ECONOMY_rev2.0.md#c06-03) |
| LEG-SHIPS-12 | G08 / C06 | [FS-SHIPS_rev2.0.md](FS-SHIPS_rev2.0.md) | [C06-01](FS-ECONOMY_rev2.0.md#c06-01), [C06-07](FS-ECONOMY_rev2.0.md#c06-07) |
| W-O14 | G08 / C06 | [FS-WAVES_rev2.0.md](FS-WAVES_rev2.0.md) | [C06-04](FS-ECONOMY_rev2.0.md#c06-04), [C06-08](FS-ECONOMY_rev2.0.md#c06-08) |
| INT-ECO-11 | G09 / C07 | [FS-ECONOMY_rev2.0.md](FS-ECONOMY_rev2.0.md) | [C07-02](FS-PROGRESSION_rev2.0.md#c07-02), [C07-09](FS-PROGRESSION_rev2.0.md#c07-09) |
| INT-PROG-01 | G09 / C07 | [FS-PROGRESSION_rev2.0.md](FS-PROGRESSION_rev2.0.md) | [C07-01](FS-PROGRESSION_rev2.0.md#c07-01) |
| INT-PROG-12 | G09 / C07 | [FS-PROGRESSION_rev2.0.md](FS-PROGRESSION_rev2.0.md) | [C07-03](FS-PROGRESSION_rev2.0.md#c07-03) |
| INT-PROG-21 | G09 / C07 | [FS-PROGRESSION_rev2.0.md](FS-PROGRESSION_rev2.0.md) | [C07-02](FS-PROGRESSION_rev2.0.md#c07-02) |
| INT-PROG-22 | G09 / C07 | [FS-PROGRESSION_rev2.0.md](FS-PROGRESSION_rev2.0.md) | [C07-01](FS-PROGRESSION_rev2.0.md#c07-01) |
| INT-PROG-24 | G09 / C07 | [FS-PROGRESSION_rev2.0.md](FS-PROGRESSION_rev2.0.md) | [C07-04](FS-PROGRESSION_rev2.0.md#c07-04), [C07-05](FS-PROGRESSION_rev2.0.md#c07-05), [C07-07](FS-PROGRESSION_rev2.0.md#c07-07), [C07-08](FS-PROGRESSION_rev2.0.md#c07-08) |
| INT-PROG-25 | G09 / C07 | [FS-PROGRESSION_rev2.0.md](FS-PROGRESSION_rev2.0.md) | [C07-02](FS-PROGRESSION_rev2.0.md#c07-02), [C07-06](FS-PROGRESSION_rev2.0.md#c07-06), [C07-08](FS-PROGRESSION_rev2.0.md#c07-08) |
| INT-PROG-26 | G09 / C07 | [FS-PROGRESSION_rev2.0.md](FS-PROGRESSION_rev2.0.md) | [C07-07](FS-PROGRESSION_rev2.0.md#c07-07), [C07-08](FS-PROGRESSION_rev2.0.md#c07-08), [C07-09](FS-PROGRESSION_rev2.0.md#c07-09) |
| INT-PROG-27 | G09 / C07 | [FS-PROGRESSION_rev2.0.md](FS-PROGRESSION_rev2.0.md) | [C07-03](FS-PROGRESSION_rev2.0.md#c07-03), [C07-09](FS-PROGRESSION_rev2.0.md#c07-09) |
| INT-TECH-09 | G09 / C07 | [FS-TECH_rev2.0.md](FS-TECH_rev2.0.md) | [C07-04](FS-PROGRESSION_rev2.0.md#c07-04), [C07-05](FS-PROGRESSION_rev2.0.md#c07-05) |
| INT-TECH-18 | G09 / C07 | [FS-TECH_rev2.0.md](FS-TECH_rev2.0.md) | [C07-07](FS-PROGRESSION_rev2.0.md#c07-07), [C07-08](FS-PROGRESSION_rev2.0.md#c07-08) |
| INT-TECH-19 | G09 / C07 | [FS-TECH_rev2.0.md](FS-TECH_rev2.0.md) | [C07-04](FS-PROGRESSION_rev2.0.md#c07-04), [C07-05](FS-PROGRESSION_rev2.0.md#c07-05), [C07-07](FS-PROGRESSION_rev2.0.md#c07-07) |
| INT-TECH-20 | G09 / C07 | [FS-TECH_rev2.0.md](FS-TECH_rev2.0.md) | [C07-02](FS-PROGRESSION_rev2.0.md#c07-02), [C07-07](FS-PROGRESSION_rev2.0.md#c07-07), [C07-08](FS-PROGRESSION_rev2.0.md#c07-08) |
| INT-TECH-21 | G09 / C07 | [FS-TECH_rev2.0.md](FS-TECH_rev2.0.md) | [C07-04](FS-PROGRESSION_rev2.0.md#c07-04), [C07-06](FS-PROGRESSION_rev2.0.md#c07-06) |
| INT-TECH-22 | G09 / C07 | [FS-TECH_rev2.0.md](FS-TECH_rev2.0.md) | [C07-08](FS-PROGRESSION_rev2.0.md#c07-08), [C07-10](FS-PROGRESSION_rev2.0.md#c07-10) |
| A-O01 | G10 / C08 | [FS-AI_rev2.0.md](FS-AI_rev2.0.md) | [C04-05](FS-AI_rev2.0.md#c04-05), [C04-06](FS-AI_rev2.0.md#c04-06), [C04-14](FS-AI_rev2.0.md#c04-14), [C08-03](FS-CONTROL_rev2.0.md#c08-03) |
| INT-AI-01 | G10 / C08 | [FS-AI_rev2.0.md](FS-AI_rev2.0.md) | [C04-05](FS-AI_rev2.0.md#c04-05), [C04-06](FS-AI_rev2.0.md#c04-06), [C04-14](FS-AI_rev2.0.md#c04-14), [C08-03](FS-CONTROL_rev2.0.md#c08-03) |
| INT-CTRL-07 | G10 / C08 | [FS-CONTROL_rev2.0.md](FS-CONTROL_rev2.0.md) | [C08-01](FS-CONTROL_rev2.0.md#c08-01) |
| INT-CTRL-10 | G10 / C08 | [FS-CONTROL_rev2.0.md](FS-CONTROL_rev2.0.md) | [C08-02](FS-CONTROL_rev2.0.md#c08-02) |
| INT-CTRL-15 | G10 / C08 | [FS-CONTROL_rev2.0.md](FS-CONTROL_rev2.0.md) | [C08-04](FS-CONTROL_rev2.0.md#c08-04) |
| INT-CTRL-16 | G10 / C08 | [FS-CONTROL_rev2.0.md](FS-CONTROL_rev2.0.md) | [C08-03](FS-CONTROL_rev2.0.md#c08-03) |
| INT-CTRL-17 | G10 / C08 | [FS-CONTROL_rev2.0.md](FS-CONTROL_rev2.0.md) | [C08-05](FS-CONTROL_rev2.0.md#c08-05) |
| INT-CTRL-19 | G10 / C08 | [FS-CONTROL_rev2.0.md](FS-CONTROL_rev2.0.md) | [C08-01](FS-CONTROL_rev2.0.md#c08-01) |
| INT-ECO-06 | G10 / C08 | [FS-ECONOMY_rev2.0.md](FS-ECONOMY_rev2.0.md) | [C08-03](FS-CONTROL_rev2.0.md#c08-03) |
| INT-PROG-02 | G10 / C08 | [FS-PROGRESSION_rev2.0.md](FS-PROGRESSION_rev2.0.md) | [C08-03](FS-CONTROL_rev2.0.md#c08-03) |
| INT-PROG-19 | G10 / C08 | [FS-PROGRESSION_rev2.0.md](FS-PROGRESSION_rev2.0.md) | [C08-05](FS-CONTROL_rev2.0.md#c08-05) |
| INT-TECH-10 | G10 / C08 | [FS-TECH_rev2.0.md](FS-TECH_rev2.0.md) | [C08-06](FS-TECH_rev2.0.md#c08-06) |
| INT-TECH-11 | G10 / C08 | [FS-TECH_rev2.0.md](FS-TECH_rev2.0.md) | [C08-06](FS-TECH_rev2.0.md#c08-06) |
| INT-TECH-13 | G10 / C08 | [FS-TECH_rev2.0.md](FS-TECH_rev2.0.md) | [C08-06](FS-TECH_rev2.0.md#c08-06) |
| INT-TECH-16 | G10 / C08 | [FS-TECH_rev2.0.md](FS-TECH_rev2.0.md) | [C08-06](FS-TECH_rev2.0.md#c08-06) |
| INT-TECH-17 | G10 / C08 | [FS-TECH_rev2.0.md](FS-TECH_rev2.0.md) | [C08-07](FS-TECH_rev2.0.md#c08-07) |
| INT-WAV-13 | G10 / C08 | [FS-WAVES_rev2.0.md](FS-WAVES_rev2.0.md) | [C04-05](FS-AI_rev2.0.md#c04-05), [C04-06](FS-AI_rev2.0.md#c04-06), [C04-14](FS-AI_rev2.0.md#c04-14), [C08-03](FS-CONTROL_rev2.0.md#c08-03) |
| INT-WAV-17 | G10 / C08 | [FS-WAVES_rev2.0.md](FS-WAVES_rev2.0.md) | [C08-05](FS-CONTROL_rev2.0.md#c08-05) |
| LEG-BASE-01 | G10 / C08 | [FS-BASE_rev2.0.md](FS-BASE_rev2.0.md) | [C08-06](FS-TECH_rev2.0.md#c08-06) |
| INT-CTRL-18 | G11 / C08 | [FS-CONTROL_rev2.0.md](FS-CONTROL_rev2.0.md) | [C08-07](FS-TECH_rev2.0.md#c08-07), [C08-08](FS-TECH_rev2.0.md#c08-08) |
| INT-TECH-01 | G11 / C08 | [FS-TECH_rev2.0.md](FS-TECH_rev2.0.md) | [C08-08](FS-TECH_rev2.0.md#c08-08) |
| INT-TECH-02 | G11 / C08 | [FS-TECH_rev2.0.md](FS-TECH_rev2.0.md) | [C08-09](FS-TECH_rev2.0.md#c08-09), [C08-11](FS-TECH_rev2.0.md#c08-11) |
| INT-TECH-03 | G11 / C08 | [FS-TECH_rev2.0.md](FS-TECH_rev2.0.md) | [C08-09](FS-TECH_rev2.0.md#c08-09), [C08-10](FS-TECH_rev2.0.md#c08-10) |
| INT-TECH-26 | G11 / C08 | [FS-TECH_rev2.0.md](FS-TECH_rev2.0.md) | [C08-11](FS-TECH_rev2.0.md#c08-11) |
| INT-WAV-18 | G11 / C08 | [FS-WAVES_rev2.0.md](FS-WAVES_rev2.0.md) | [C08-09](FS-TECH_rev2.0.md#c08-09), [C08-10](FS-TECH_rev2.0.md#c08-10) |
| INT-TECH-23 | G12 / C01 | [FS-TECH_rev2.0.md](FS-TECH_rev2.0.md) | [C01-01](FS-MODULES_rev2.0.md#c01-01), [C01-05](FS-COMBAT_rev2.0.md#c01-05), [C01-11](FS-TECH_rev2.0.md#c01-11), [C08-12](FS-TECH_rev2.0.md#c08-12) |
| INT-TECH-25 | G12 / C01 | [FS-TECH_rev2.0.md](FS-TECH_rev2.0.md) | [C01-02](FS-BASE_rev2.0.md#c01-02), [C01-04](FS-BASE_rev2.0.md#c01-04), [C01-08](FS-WAVES_rev2.0.md#c01-08), [C01-09](FS-ECONOMY_rev2.0.md#c01-09), [C01-10](FS-PROGRESSION_rev2.0.md#c01-10), [C05-11](FS-WAVES_rev2.0.md#c05-11), [C07-01](FS-PROGRESSION_rev2.0.md#c07-01), [C08-12](FS-TECH_rev2.0.md#c08-12) |

## Сквозные сценарии S01–S13

PASS-DOC означает, что правило и граница прослеживаются в принятых карточках; не означает работающую функцию, выполненный тест или подтверждённую производительность. Во всех сценариях конкретные ожидаемые численные результаты и технический порядок требуют отдельного задания. Ссылки ниже точечные, не исчерпывающие.

| ID | Цепочка контрактов | Согласованный результат / документальный статус | Остаток до испытания |
|---|---|---|---|
| S01 | C02-01/02/03/04/05/06, C03-10, C06-01/07, C07-06, C08-09 | PASS-DOC: первое место с открытием; лимит, линия и готовый корабль различны; гибель не отнимает права и предметы, восполнение бесплатно. | Резервирование, насыщение, очереди, стоимость и время. |
| S02 | C02-08/09/10/11/13, C03-03/06/09, C05-09, C07-06, C08-04 | PASS-DOC: предпросмотр не изменяет состояние; рефит применяет пресет в допустимой фазе; активная волна, включая паузу, запрещает. | Ресурсные переходы, косвенные операции, рефит базы. |
| S03 | C03-03/04/05/06/07/08/09/10, C04-08, C05-08/11, C07-05 | PASS-DOC: допустимое реальное пересечение/перехват порождает воздействие, а не визуал; союзный огонь и смерть учтены. | Приоритет равных пересечений, остаточный урон и одинаково-временные события. |
| S04 | C04-01/02/03/04/05/06/07/08/14, C03-01/07, C07-05, C08-01/02/03 | PASS-DOC: иерархия, очередь, смена ведущего и ручного управления, карта и ограниченный доступ ИИ. | Точное разрешение временных задач, наследование приказа и восстановление. |
| S05 | C01-06, C04-10/11/12, C03-10, C05-07/10, C06-02/03, C07-05, C08-09 | PASS-DOC: авиагруппа зависит от носителя, не отдельный участник волны и не источник самостоятельной награды. | Время и порядок каскада, локальное производство, оценка и нагрузка. |
| S06 | C01-12, C02-01/10/13, C05-01/02/03/04/05, C06-04/05, C07-04/06 | PASS-DOC: награда → фиксация → расходы; готовность не снижает номинал; сохранение не пересоздаёт состав; новая покупка влияет на последующее формирование. | Начальная волна, формула, атомарность границы и бесконечность. |
| S07 | C05-06/07/09/10, C04-05/14, C06-06, C07-04/07, C08-08 | PASS-DOC: ожидающие враги удерживают активную фазу; ИИ не выбирает их целью; платный ремонт запрещён, пауза не меняет фазу. | Точный порядок вызова на паузе, прибытие, таймеры. |
| S08 | C03-10, C05-10/11/12, C06-04/08, C07-02/03/09, C08-05/08 | PASS-DOC: гибель базы до подтверждённой победы приоритетна, терминальная остановка; финальная визуализация не создаёт доход. | Порядок событий последнего тика и начисления; сохранённая победа в бесконечности. |
| S09 | C06-03/04/05, C07-06/09, C08-03/04 | PASS-DOC: ценный предмет есть среди вариантов, выбор не двойная выдача, неизвестный выбранный предмет открывает чертёж; право сохраняется до закрытия. | Варианты, условия выдачи/отказа, атомарность. |
| S10 | C07-01/02/03/04/05/06/07/08/09/10, C05-02, C06-08 | PASS-DOC: отдельный профиль и снимок, аварийное восстановление с предупреждением; нет повторных мета-выплат и отмены победы. | Формат, согласование разновременных данных и режим после загрузки. |
| S11 | C05-05, C04-05, C08-01/02/03/04/06/07, C02-01/10 | PASS-DOC: качество предпросмотра скрыто, нет выдачи чертежа; карта/камера производны, подтверждение не обходит валидацию. | Подробность инспекции, порог крупного расхода, жесты. |
| S12 | C01-12, C02-05, C03-11, C04-14, C05-04, C08-07/08/09/10/11/12 | PASS-DOC: отдельная вместимость, резерв, реальные боевые факты, допустимость упрощений только после сравнения. | Политика насыщения, эталонный профиль, технические лимиты, частоты/структуры/параллелизм. |
| S13 | C01-02/04/08/09/10, C02-01/03/05/07/09, C03-03/04/09/10, C04-01/09, C05-01/10/11, C06-01/02/04, C08-12 | PASS-DOC: минимальный цикл — база, флот, ограниченное оснащение, металлолом, волны, простое командование, финальный противник и результат. | INT-05 определит минимальное подмножество; INT-06 — порядок, критерии; не требовать полноту C01–C08 в P2. |

Это принятые документальные цепочки INT-03; не отчёт о запуске или тестировании игры.

## Текущая техническая основа

PRE-00–05 и CAM-001 приняты. См. FS-TECH rev.2.0. Ни одна новая игровая система в рамках INT-04 не реализовывалась.
