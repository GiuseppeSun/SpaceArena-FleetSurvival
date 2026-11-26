# Начало работы

1. Убедитесь, что открыли отдельный репозиторий `GiuseppeSun/SpaceArena-FleetSurvival`, и проверьте рабочее дерево через `git status --short --branch`.
2. Прочитайте [PROJECT_STATE.md](PROJECT_STATE.md), [BACKLOG.md](BACKLOG.md) и задание текущего этапа.
3. Откройте проект в Unity 6000.3.28f1 (8f082d2fe476). Дождитесь импорта пакетов и компиляции. Активная цель — Windows x64.
4. Для проверки камеры откройте `Assets/Scenes/CameraTestArena.unity` и запустите Play Mode. [Управление камерой](REPORTS/FS-CAM-001-controls.md)
5. Для проверки импорта на другом компьютере клонируйте приватный репозиторий с авторизацией GitHub и откройте клон в той же версии Unity. Редактор создаст собственную Library.

## Тесты и сборка Windows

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

Утверждённые игровые спецификации пока недоступны. Выполняйте только согласованный этап.
