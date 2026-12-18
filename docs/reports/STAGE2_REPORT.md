# Этап 2 — BepInEx, тестовый плагин, полная проверка установки и удаления

> **Авторство и права.** ULTRAKILL — игра Arsi «Hakita» Patala, New Blood Interactive и команды ULTRAKILL. Ellen Joe / Zenless Zone Zero — собственность HoYoverse. Эта сборка — некоммерческая **фанатская модификация**, созданная с помощью ИИ-ассистента; она не связана с HoYoverse, New Blood Interactive, Arsi Patala и командой ULTRAKILL и не одобрена ими. Фанат-арт используется только для личного использования.

Дата: 2026-12-15
Статус: **выполнен, ожидает проверки**. Игра возвращена в ванильное состояние.

## Цель этапа

1. Сделать резервную копию перед любыми изменениями.
2. Установить BepInEx 5.4.23.2 в `<ULTRAKILL_DIR>`, показав список файлов до установки.
3. Собрать и загрузить пустой тестовый плагин, подтвердить запуск игры и записи в логах.
4. Показать список удаляемых файлов и выполнить полное удаление.
5. Доказать, что после удаления игра запускается как ванильная, а данные не повреждены.

## Что сделано

### 1. Бэкап (до изменений)

`backup\stage2_20261215_192750\`:

| Содержимое | Размер/кол-во |
|---|---|
| `Saves\` | 35 файлов |
| `Preferences\` | 5 файлов |
| `Cybergrind\` | 110 файлов, 35,9 МБ |
| `manifest_before.json` | путь, размер и SHA-256 каждого из 150 файлов |
| `install_manifest.json` | список добавленных файлов и состояние загрузчика до установки |

BepInEx и других загрузчиков до установки не было (`winhttp.dll`, `doorstop_config.ini`, `BepInEx` отсутствовали), поэтому перезаписей не было — только добавление файлов.

### 2. Установка (список показан до запуска)

Добавлено 23 файла:

- корень игры: `.doorstop_version`, `changelog.txt`, `doorstop_config.ini`, `winhttp.dll`;
- `BepInEx\core\` — 18 файлов (BepInEx, Harmony, Mono.Cecil, MonoMod);
- `BepInEx\plugins\EllenJoe\EllenJoe.dll` — тестовый плагин.

Игра при запуске сама создала: `BepInEx\config\BepInEx.cfg`, `BepInEx\config\com.ivan.ellenjoe.stage2.cfg`, `BepInEx\cache\*.dat`, `BepInEx\LogOutput.log`, `BepInEx\plugins\EllenJoe\runtime_report.json`.

`ULTRAKILL.exe`, `ULTRAKILL_Data\*`, `Saves\*`, `Preferences\*`, `Cybergrind\*` не изменялись установкой.

### 3. Тестовый плагин

`stage2\src\Plugin.cs` + `stage2\src\Probe.cs`, сборка `tools\stage2\build_plugin.ps1` локальным .NET SDK 8.0.428 (`csc.dll`) с референсами Unity Mono 4.5 и DLL игры. Результат: `stage2\dist\EllenJoe.dll`.

Плагин ничего не меняет в игре: пишет только `runtime_report.json` (сцена, камеры, AudioSource, найденные SMR рук) и строки в лог. Есть конфиг `ProbeEnabled` (по умолчанию `true`), файл конфига создан и сохраняется между запусками.

### 4. Запуск и проверка

- Окно игры открылось, главное меню отрисовано (скриншот: `stage2\screen.png`), процесс отвечал.
- BepInEx 5.4.23.2 загрузился, плагин загрузился, `Chainloader startup complete` присутствует.
- `Probe` создан после загрузки сцены, `Start` вызван на кадре 1, отчёт записан.

Лог (полный текст: `stage2\artifacts\bepinex_log_success.txt`):

```
[Message:   BepInEx] BepInEx 5.4.23.2 - ULTRAKILL
[Info   :   BepInEx] Running under Unity v2022.3.29.9261324
[Info   :   BepInEx] Loading [EllenJoe Stage 2 Probe 0.2.0]
[Info   :EllenJoe Stage 2 Probe] EllenJoe Stage 2 Probe 0.2.0 loaded
[Info   :EllenJoe Stage 2 Probe] Unity 2022.3.29f1 / WindowsPlayer
[Info   :EllenJoe Stage 2 Probe] Probe Start: scene=Bootstrap frame=1
[Info   :EllenJoe Stage 2 Probe] Probe: scene=241a6a8c... smrs=0 arms=0
[Message:   BepInEx] Chainloader startup complete
```

Отчёт на момент меню (`stage2\artifacts\runtime_report_menu.json`): сцена-меню, 1 камера, 2 AudioSource, **0 SkinnedMeshRenderer**. Это ожидаемо: в меню V1 собран из обычных мешей, а рука с SMR появляется только в уровне. Проверка руки — задача этапа 3.

### 5. Удаление (список показан до запуска)

Dry-run перечислил: 4 файла в корне + 25 файлов внутри `BepInEx` (включая созданные игрой лог, кэш и конфиги), восстановление `Saves/Preferences/Cybergrind` из бэкапа.

После реального удаления:

```
Removed: 5 item(s)
  - BepInEx\ (whole tree)
  - winhttp.dll
  - doorstop_config.ini
  - .doorstop_version
  - changelog.txt
Verification: loader artifacts not found. Vanilla state restored.
```

### 6. Доказательство восстановления

| Проверка | Результат |
|---|---|
| Файлы `Saves/Preferences/Cybergrind` | 150 из 150, SHA-256 совпадает с `manifest_before.json`, лишних файлов нет |
| Артефакты загрузчика | отсутствуют |
| Ванильный запуск без BepInEx | окно открылось, `BepInEx\LogOutput.log` не создан |
| Данные после ванильного запуска | игра обновила только `Preferences\Prefs.json` (`lastTimePlayed.month`), файл восстановлен из бэкапа; итог — 0 расхождений из 150 |

## Проблемы и решения

1. **Сборка: `AudioSource` не найден.** Добавлен референс `UnityEngine.AudioModule.dll`. Сборка проходит.
2. **`Probe.Start`/`Update` не вызывались.** Объект, созданный в `Awake` плагина на кадре 0 (до инициализации Unity), не получал тиков. Решение: статический хук `SceneManager.sceneLoaded` + `[RuntimeInitializeOnLoadMethod(AfterSceneLoad)]`, объект создаётся после загрузки сцены. После этого `Start` вызывается, отчёт пишется.
3. **Отчёт probe на меню пуст по рукам.** Не ошибка: SMR руки есть только в игровых сценах.

## Текущее состояние

- `<ULTRAKILL_DIR>` — ванильный: BepInEx и плагин удалены, данные совпадают с бэкапом.
- Исходники и скрипты этапа сохранены в проекте: `stage2\src`, `stage2\dist`, `tools\stage2\*`, `stage2\artifacts`.
- Для следующего этапа BepInEx нужно установить заново тем же скриптом: `tools\stage2\install.ps1` (dry-run: `-DryRun`).

## Откат

- Удалить мод: `tools\stage2\uninstall.ps1` (добавить `-RestoreGameData`, чтобы вернуть сохранения из бэкапа).
- Полный ручной откат: удалить `winhttp.dll`, `doorstop_config.ini`, `.doorstop_version`, `changelog.txt`, папку `BepInEx`; при необходимости скопировать `Saves/Preferences/Cybergrind` из `backup\stage2_20261215_192750`.

## Осталось на этап 3

- Переустановить BepInEx + плагин.
- Пройти в уровень и снять probe-данные реальной руки: иерархия, SMR, материалы, шейдеры, кости — для проверки гипотезы ретаргета.
- Проверить, что плагин не влияет на геймплей и FPS (замер кадров в уровне).

**Прошу подтвердить этап 2.** После подтверждения перейду к этапу 3.
