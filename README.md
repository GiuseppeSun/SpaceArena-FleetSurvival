# Space Arena: Fleet Survival

Независимый технический проект Unity. Откройте корневую папку в Unity Hub редактором **6000.3.28f1**. Целевой профиль — **Windows x64, Mono**, графический конвейер — **URP 17.3.0**.

Стартовая [CameraTestArena](Assets/Scenes/CameraTestArena.unity) содержит свободную камеру и камеру сопровождения, восемь диагностических целей и ориентиры до 8 км. Сборка для проверки на Windows находится в `Builds/FS-CAM-001/Windows-x64/`. [Управление камерой](REPORTS/FS-CAM-001-controls.md)

Пустая [TechnicalSmoke](Assets/Scenes/TechnicalSmoke.unity) включена второй и используется инфраструктурными тестами. [Состояние проекта](PROJECT_STATE.md) · [Запуск тестов и сборка](START_CODEX.md) · [Отчёт FS-CAM-001](REPORTS/FS-CAM-001.md)

Для воспроизведения принятого этапа FS-P1-04 запустите `Builds/FS-P1-04/Windows-x64/FleetSurvival.exe`. В [автономной арене](Assets/Scenes/AutonomousFleetArena.unity) сражаются 26 кораблей с 70 установками. Из Observer можно взять живого союзника под управление. [Управление, сборка и сценарии приёмки](REPORTS/FS-P1-04.md)

Для приёмки FS-P1-05 запустите `Builds/FS-P1-05/Windows-x64/FleetSurvival.exe`. Стенд начинает автономный бой 100 кораблей и поддерживает профили до 500. [Замеры, параметры запуска и управление](REPORTS/FS-P1-05.md)
