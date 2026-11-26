# Начало работы

1. Убедитесь, что открыли отдельный репозиторий `GiuseppeSun/SpaceArena-FleetSurvival`, и проверьте рабочее дерево через `git status --short --branch`.
2. Прочитайте [PROJECT_STATE.md](PROJECT_STATE.md), [BACKLOG.md](BACKLOG.md) и задание текущего этапа.
3. Откройте проект в Unity 6000.3.28f1 (8f082d2fe476). Дождитесь импорта пакетов и компиляции. Активная цель — Windows x64.
4. Для запуска технической сцены откройте `Assets/Scenes/TechnicalSmoke.unity`. Сцена пуста.
5. Для проверки импорта на другом компьютере клонируйте приватный репозиторий с авторизацией GitHub и откройте клон в той же версии Unity. Редактор создаст собственную Library.

## Smoke-тесты и сборка

В Unity откройте **Window → General → Test Runner** и запустите **Run All** отдельно на вкладках **EditMode** и **PlayMode**. Для пакетного запуска закройте открытый редактор проекта и выполните из корня проекта в PowerShell.

```powershell
$project = (Get-Location).Path
$unity = 'C:\Program Files\Unity\Hub\Editor\6000.3.28f1\Editor\Unity.exe'
$results = Join-Path $project 'TestResults\FS-PRE-05'
$logs = Join-Path $project 'Logs\FS-PRE-05'
New-Item -ItemType Directory -Force -Path $results, $logs | Out-Null

foreach ($mode in @('EditMode', 'PlayMode')) {
    $arguments = "-batchmode -nographics -projectPath `"$project`" -buildTarget Win64 -runTests -testPlatform $mode -testResults `"$results\$mode.xml`" -logFile `"$logs\$mode.log`""
    $process = Start-Process -FilePath $unity -ArgumentList $arguments -WindowStyle Hidden -Wait -PassThru
    if ($process.ExitCode -ne 0) { throw "$mode failed. Exit code $($process.ExitCode)." }
}

$arguments = "-batchmode -nographics -quit -projectPath `"$project`" -buildTarget Win64 -executeMethod FleetSurvival.Editor.WindowsSmokeBuild.Build -logFile `"$logs\Build.log`""
$process = Start-Process -FilePath $unity -ArgumentList $arguments -WindowStyle Hidden -Wait -PassThru
if ($process.ExitCode -ne 0) { throw "Build failed. Exit code $($process.ExitCode)." }
```

Результат сборки — `Builds/FS-PRE-05/Windows-x64/FleetSurvival.exe`. Для проверки откройте EXE и закройте появившееся окно. Пустое окно ожидаемо для сцены без объектов. Храните EXE рядом с остальными файлами сборки.

Утверждённые игровые спецификации пока недоступны. Выполняйте только согласованный этап.
