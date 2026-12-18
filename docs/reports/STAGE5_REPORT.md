# Этап 5 — FOV 100 + слайдер «Field of View» (отчёт)

> **Авторство и права.** ULTRAKILL — игра Arsi «Hakita» Patala, New Blood Interactive и команды ULTRAKILL. Ellen Joe / Zenless Zone Zero — собственность HoYoverse. Эта сборка — некоммерческая **фанатская модификация**, созданная с помощью ИИ-ассистента; она не связана с HoYoverse, New Blood Interactive, Arsi Patala и командой ULTRAKILL и не одобрена ими. Фанат-арт используется только для личного использования.

Дата: 2026-12-16. Статус: **выполнено, ждёт визуальной проверки пользователем в игре.**

## Главное открытие

В игре **уже есть** штатный слайдер «Field of View» в новой системе настроек:
- ассет `SettingsItem` (в `other_assets_all.bundle`): `label="Field of View"`, `itemType=Slider`,
  `valueType=Float`, `preferenceKey={key:"fieldOfView", isLocal:false}`,
  диапазон **45–160**, `wholeNumbers=true`, без группы и платформенных ограничений;
- в рантайме страница `Graphics` (билдер `Graphics`, `OptionsMenu`) содержит пункт
  `Field of View(Slider/Float/fieldOfView)` в категории `General` (между VSync и Gamma).

Поэтому **инжектить второй слайдер не нужно** (дубль только ломал бы меню). Плагин использует
штатный слайдер и штатный преф `fieldOfView`, а сам только задаёт значение по умолчанию 100 и
синхронизирует его с конфигом.

## Что сделано

- Новый базовый плагин BepInEx `EllenJoe` (GUID `com.ivan.ellenjoe`, версия `0.5.0`), заменяет DLL
  этапа 4 (замороженный ArmReplacer в сборку не входит).
- Конфиг `<ULTRAKILL_DIR>\BepInEx\config\com.ivan.ellenjoe.cfg`:
  - `[FOV] Enabled = true` — включён ли модуль FOV; при `false` возвращается ванильный FOV 105;
  - `[FOV] DefaultFov = 100` — FOV, применяемый при старте; при движении штатного слайдера
    значение автоматически сохраняется сюда;
  - `[Debug] Verbose = false` — диагностика: F10 пишет в лог текущие преф/камеру/FOV, F9
    переключает 100↔110 (имитация движения слайдера, только при Verbose=true).
- При старте (когда появляется `PrefsManager`) плагин вызывает
  `PrefsManager.SetFloat("fieldOfView", DefaultFov)`; игра сама применяет преф к камере
  (`CameraController.OnPrefChanged` обновляет `defaultFov` и `cam.fieldOfView` на лету).
- При изменении `fieldOfView` в игре (штатный слайдер) значение сохраняется в `DefaultFov`
  конфига, чтобы выбор пользователя сохранялся между запусками.
- Техническая находка: в этой связке BepInEx 5.4.23.2 + ULTRAKILL компонент плагина
  уничтожается сразу после `Chainloader startup complete` (ещё до загрузки первой сцены),
  поэтому `Update()`/`Start()` на `BaseUnityPlugin` и на объектах, созданных в `Awake`, не
  вызываются. Логика перенесена в Harmony-постфиксы `OptionsManager.Update` и
  `CameraController.Update` (выполняется один раз за кадр через защиту по `Time.frameCount`).
  Это же объясняет, почему компоненты этапа 4, созданные в `Awake`, не работали.

## Файлы

- Исходники: `ultrakill_ellen\stage5\src\Plugin.cs`, `ultrakill_ellen\stage5\src\FovController.cs`.
- Сборка: `ultrakill_ellen\tools\stage5\build_plugin.ps1` → `ultrakill_ellen\stage5\dist\EllenJoe.dll`
  (11264 байт).
- Установка/удаление: `ultrakill_ellen\tools\stage5\install_plugin.ps1` (бэкап предыдущего DLL в
  `ultrakill_ellen\backup\stage5_<время>\EllenJoe_previous.dll`; для текущей установки бэкапы
  прошлых итераций лежат в `backup\stage5_20261216_135256\`, `..._135622\`, `..._135739\`,
  `..._135918\`, `..._140334\`, `..._140600\`, `..._140713\`), `uninstall_plugin.ps1`
  (удаляет DLL с бэкапом и сбрасывает `fieldOfView` в `<ULTRAKILL_DIR>\Preferences\Prefs.json` на 105).
- Установлено: `<ULTRAKILL_DIR>\BepInEx\plugins\EllenJoe\EllenJoe.dll` (11264 байт).
- Игра обновила: `<ULTRAKILL_DIR>\Preferences\Prefs.json` — добавлена запись `"fieldOfView": 100.0`.
- План этапов: `ultrakill_ellen\STAGE5_PLAN.md` (дополнен примечанием про штатный слайдер).
- Старый DLL этапа 4 сохранён в `ultrakill_ellen\backup\stage4_20261216_131744\EllenJoe_stage3.dll`
  и в бэкапах stage5; `assets\` и дампы `stage3_*.json` не тронуты.

## Проверки (фактические результаты)

- Запуск: лог `<ULTRAKILL_DIR>\BepInEx\LogOutput.log`:
  - `Harmony patched OptionsManager.Update (OptionsUpdatePostfix)`,
    `Harmony patched CameraController.Update (CameraUpdatePostfix)`;
  - `PrefsManager ready ... stored fieldOfView=100` → `Applied pref fieldOfView=100 (Ellen mod)`;
  - `Prefs.json`: `"fieldOfView": 100.0`.
- Живое обновление (Verbose=true, F9 — тот же вызов `PrefsManager.SetFloat`, что делает слайдер):
  - F9 → `fieldOfView changed in game to 110; saved to config as 110`,
    `pref=110, Camera.main=Main Camera, camera.fieldOfView=110,00, config DefaultFov=110`,
    `Prefs.json=110.0`;
  - F9 → обратно `camera.fieldOfView=100,00`, `Prefs.json=100.0`, `DefaultFov=100`.
- Отключение модуля (`Enabled = false` + перезапуск):
  - `Applied pref fieldOfView=105 (vanilla restore, FOV module disabled)`, `Prefs.json=105.0`.
- Возврат `Enabled = true` + перезапуск: снова `Applied pref fieldOfView=100`, `Prefs.json=100.0`.
- Ошибок/исключений в `BepInEx\LogOutput.log` и `Player.log` — 0.
- Игра сейчас запущена (PID 14744) в главном меню с FOV 100.

## Что НЕ проверено (нужна проверка пользователем)

- Визуально в меню: `Settings → Graphics → General` — слайдер `Field of View` должен показывать
  **100**; подвигать его (например, 110) — картинка меняется сразу, после перезапуска игры
  значение сохраняется (и в `Prefs.json`, и в `DefaultFov` конфига).
- В уровне: FOV камеры 100 (в главном меню лог подтвердил `camera.fieldOfView=100,00`;
  в уровне тот же `CameraController`).

## Ошибки в ходе этапа и исправления

1. Компонент-раннер, созданный в `Plugin.Awake`, не получал `Start/Update` — выяснено, что
   BepInEx уничтожает объект плагина сразу после старта; исправлено Harmony-постфиксами.
2. Попытка инжекта слайдера оказалась не нужна — слайдер уже есть в игре; `SettingsInjector.cs`
   удалён из исходников и сборки.
3. Двойное срабатывание F9/F10 за кадр (два постфикса) — исправлено защитой по `Time.frameCount`.
4. Случайно перезаписанный пустым `tools\stage5\build_plugin.ps1` восстановлен.

## Осталось

- Подтверждение пользователя по FOV и слайдеру.
- Далее — этап 6 (полная модель Ellen в первом лице без физики) по плану `STAGE5_PLAN.md`.
