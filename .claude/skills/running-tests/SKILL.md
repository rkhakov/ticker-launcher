---
name: running-tests
description: Use when running, filtering or checking Ticker Launcher tests locally ("прогони тесты", "проверь, что ничего не сломалось"), when UI screenshots of its windows are needed, or when a test run fails with "No test matches" or "is not free on this machine".
---

# Запуск тестов Ticker Launcher

Нужны Windows и .NET 10 SDK. Команды для PowerShell 5.1, из корня рабочей копии. Код выхода 0 ещё не значит, что тесты запускались: смотрите и на их число.

Тесты `App` идут около 25 секунд. Они открывают окна и временно занимают Ctrl+Alt+F11 и Ctrl+Alt+F12. Предупредите об этом до запуска. Установленную программу закрывать не нужно.

## Что запускать

| Задача | Команда |
|---|---|
| Все тесты | `dotnet test TickerLauncher.sln -c Release --logger "console;verbosity=minimal"` |
| Один проект | `dotnet test tests\TickerLauncher.Core.Tests -c Release` (или `Ib.Tests`, `App.Tests`) |
| Один класс или тест | `dotnet test tests\TickerLauncher.App.Tests -c Release --filter "FullyQualifiedName~SettingsWindowTests"` |

Сразу после каждой команды выведите код выхода: `"exit=$LASTEXITCODE"`.

`--no-build` добавляйте, только если после последней сборки Release код не менялся.

## Как в CI, со скриншотами

Это команда теста из задания `test` в `.github/workflows/ci.yml`. Папка каждый раз новая, чтобы не принять старые скриншоты за свежие.

```powershell
$shots = Join-Path $env:TEMP ("tl-shots-" + [guid]::NewGuid().ToString("N"))
$old = $env:TL_SCREENSHOT_DIR
try {
    $env:TL_SCREENSHOT_DIR = $shots
    dotnet test TickerLauncher.sln --configuration Release --logger "console;verbosity=minimal"
    "exit=$LASTEXITCODE"
} finally { $env:TL_SCREENSHOT_DIR = $old }
Get-ChildItem $shots -Filter *.png | Select-Object FullName, Length
```

Должно быть 7 файлов: `popup-dark`, `popup-light`, `settings-dark`, `settings-dark-hover`, `settings-light`, `settings-light-hover`, `tray-icon` (все `.png`). Если просили скриншоты или проверку внешнего вида, откройте каждый файл и напишите, что на нём видно. Папку не удаляйте, путь укажите в отчёте. `settings-dark` и `settings-light` показывают страницу «Основное», а `settings-*-hover` — «Подключение» с наведением. Если тест открывает строку ввода через `Show()`, а не `Open()`, она на `popup-*` сдвинута вниз на 12 px и обрезана снизу: сдвиг убирает анимация в `Open()`. Это дефект скриншота, а не программы, упомяните его в отчёте.

Скриншоты делает `StaStartupTests`, поэтому при запуске с фильтром на другой класс их не будет.

## Когда прогон успешен

- Код выхода 0, `Failed: 0`.
- Для всего решения есть три итоговые строки: `Core.Tests`, `Ib.Tests` и `App.Tests`. На Windows `Skipped: 0`.
- Для фильтра есть итоговая строка с `Total` больше 0. Если в выводе `No test matches the given testcase filter`, ничего не запускалось, хотя **код выхода тоже 0**. Исправьте фильтр.

## Если что-то упало

| Признак | Что делать |
|---|---|
| `Ctrl+Alt+F11 is not free on this machine` (или F12) | Сочетание занято другой программой. Прогон неуспешный: попросите освободить сочетание и запустите снова |
| Файл в `bin` занят | Найдите копию программы из этой папки: `Get-Process TickerLauncher \| Select-Object Id, Path`. Попросите её закрыть, сами не завершайте |
| Другая ошибка | Покажите имя теста и текст ошибки. Если запускали повторно, назовите оба результата |

## Что написать в отчёте

Код выхода, число пройденных тестов по каждому проекту, отдельно результат с фильтром, папку и число скриншотов, если их делали. Укажите, что не проверялось: тесты не проверяют смоук-тест, установщик, обновление и работу с настоящей TWS.
