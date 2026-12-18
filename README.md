# 🦈 SHARKILL

### Ellen Joe × ULTRAKILL — V1 уволен. В окопе — акула из Zenless Zone Zero.

**Фанатская модификация ULTRAKILL для BepInEx 5**, которая заменяет Вангелиста в первом лице на **Ellen Joe** — целиком, от хвоста до ушей, — и добавляет холодную «акулью» атмосферу: лёгкую ледяную тему интерфейса, морозные VFX, свой плейлист и чиби-Эллен на иконках рангов. Геймплей, оружие, враги, уровни, хитбоксы, баланс и кампания **не тронуты** — меняется только то, как всё это выглядит и звучит.

[![License: MIT (code only)](https://img.shields.io/badge/license-MIT%20(code%20only)-2ea44f?style=for-the-badge)](LICENSE)
[![Game](https://img.shields.io/badge/game-ULTRAKILL-ff2a2a?style=for-the-badge)](https://store.steampowered.com/app/1229490/ULTRAKILL/)
[![Loader](https://img.shields.io/badge/BepInEx-5.4.23.2%20x64-5b8def?style=for-the-badge)](https://github.com/BepInEx/BepInEx)
[![Version](https://img.shields.io/badge/version-0.9.0-00bfff?style=for-the-badge)](#-что-умеет)
[![Fan-made](https://img.shields.io/badge/fan--made-AI--written-ff69b4?style=for-the-badge)](#авторство-и-права)
[![Assets](https://img.shields.io/badge/assets-not%20included-8b949e?style=for-the-badge)](#что-не-входит-в-репозиторий-и-почему)

> [!IMPORTANT]
> **Это некоммерческий фанатский мод, написанный с помощью ИИ-ассистента.** Он не связан с HoYoverse, New Blood Interactive, Arsi «Hakita» Patala и командой ULTRAKILL и не одобрен ими. В репозитории **только код и документация**: модель Эллен, текстуры, фанарт и музыка **не выложены** — у них есть свои правообладатели (подробности ниже).

---

## 📦 Что в репозитории

| Папка / файл | Что это |
|---|---|
| [`stage6/src/`](stage6/src) | Исходники плагина на C#: `Plugin`, `FovController`, `FullBodyData`, `EllenBody`, `EllenUI`, `EllenVfx`, `EllenMusic` |
| [`tools/stage6/`](tools/stage6) | Сборка DLL, установка в игру с бэкапом, полное удаление (`build_plugin.ps1`, `install_plugin.ps1`, `uninstall_plugin.ps1`) |
| [`tools/stage7/`](tools/stage7) | Генераторы ассетов интерфейса и чиби-лиц для рангов (`make_ui_assets.py`, `make_rank_chibi.py`) |
| [`tools/stage8/`](tools/stage8) | Генератор холодных VFX-текстур (`make_vfx_assets.py`) |
| [`tools/stage9/`](tools/stage9) | Конвертер своих треков в WAV для замены музыки (`convert_audio.py`) |
| [`docs/reports/`](docs/reports) | Подробные отчёты по этапам разработки: что проверено в игре, какие были ошибки и как исправлены |
| [`docs/ASSETS.md`](docs/ASSETS.md) | Что за ассеты нужны моду, почему их нет в репо и как собрать свои |
| [`NOTICE.md`](NOTICE.md) | Авторство, товарные знаки, дисклеймер |
| [`LICENSE`](LICENSE) | MIT — **только на код и документацию** |

---

## ⚡ Что умеет

| Этап | Фича | Коротко |
|:---:|---|---|
| 5 | 🎥 **FOV под Эллен** | `100°` по умолчанию вместо ванильных `105°`, синхронизация с родным слайдером игры (диапазон `45…160`). Выключил — вернулись ванильные `105°` |
| 6 | 🧍 **Полное тело от первого лица** | Модель Эллен целиком под `Player root`: видны руки, корпус, ноги, хвост. Ванильные руки V1 скрываются, оружие остаётся. Процедурные анимации состояния, наклон камеры под рост |
| 7 | 🧊 **Лёгкая тема интерфейса** | 99 PNG-ассетов: чиби-Эллен в главном меню, выбор сложности, плитки уровней, карточки, вордмарк, «цепь» фона, холодные маски и иконки рангов. Тексты, вёрстка и поведение UI не тронуты |
| 8 | ❄️ **Холодные VFX** | 8 текстур (вспышка дула, искры, дым, ударная волна, пламя, кровь) в ледяной палитре + перекраска тёплых вспышек и источников света. Визуальные «подсказки» геймплея не тронуты |
| 9 | 🎵 **Свой саундтрек** | 8 треков заменяют музыку обычной игры (спокойные, боевые, боссовые темы и не-джингловые катсцены) на лету. Отдельный режим для боссовых треков |
| 10 | 😤 **Чиби-лица на рангах** | У каждого ранга — **своя** чиби-Эллен: от умиротворённой `D` до пылающей `ULTRAKILL`. Злость растёт вместе с рангом: красные блики, алые глаза, золотое пламя и шипы |

Всё это — **обратимо**: каждый модуль можно выключить в конфиге или горячей клавишей, оригинальные спрайты, текстуры, клипы и FOV возвращаются на место. Ни один файл игры не перезаписывается.

---

## 🎮 В игре

### 🦈 Ellen Joe от первого лица

- Полная модель под корнем игрока: камера привязана к точке глаз (`EyeHeight = 1.30 м`, `ForwardOffset = 0.18 м`), ступни остаются точно на земле.
- Ванильные рендереры рук V1 скрываются, пока модель активна; оружие и его поведение не меняются.
- Процедурные позы без внешних анимационных ассетов: стойка, бег, слайд, рывок, прыжок, приземление, смерть, доставание оружия, двуручная стойка для подходящих пушек.
- При выключении (`[Model] Enabled = false` или `F7` в verbose-режиме) руки V1 возвращаются, тело Эллен выгружается.

### 🎥 Поле зрения

- `[FOV] DefaultFov = 100` при первом запуске; движение родного слайдера в настройках обновляет значение в конфиге.
- Harmony-патчи на `OptionsManager.Update` и `CameraController.Update`; диапазон `45…160`, как у ванильного слайдера.
- `[FOV] Enabled = false` — игра возвращается к `105°`.

### 🧊 Интерфейс

- Заменяются только выбранные `Image.sprite` / `RawImage.texture`; каждый оригинал запоминается и восстанавливается при выключении.
- 99 PNG: главное меню, выбор сложности, плитки уровней, ранги `D…ULTRAKILL`, закрытые карточки, вордмарк, фон-цепь, холодные маски.
- Ранги: 8 разных чиби-рисунков, а не перекраска одного. `D` — спокойная улыбка, `C` — самодовольная ухмылка, `B` — довольная с закрытыми глазами, `A` — раздражение, `S` — недовольство, `SS` — крик и красные блики, `SSS` — пылающие красные глаза, `U` — золотые глаза и двойные оранжево-красные шипы.
- Выключается через `[UI] Enabled = false` или `F6`.

### ❄️ VFX

- Замена `_MainTex` у небольшого набора ванильных материалов: `muzzleflash`, `muzzleflashwhite`, `spark`, `smokesprite`, `shockwavetex`, `flame`, `flamecolorless`, `blooddrop`.
- Палитра: лёд, белый, тёмно-синий; красный остаётся приглушённым кримсоном, чтобы враги и опасность читались.
- Перекрашиваются тёплые вспышки взрывов и источники света; тизеры спавна врагов, снаряды, зарядные лучи, чекпоинты, HUD и здоровье не трогаются.
- Выключается через `[VFX] Enabled = false` или `F5`.

### 🎵 Музыка

- Harmony-патчи на `MusicChanger.Change`, `MusicManager.StartMusic` и `MusicManager.ArenaMusicStart`: ванильная логика старта, паузы и перезапуска работает без изменений, но с твоими клипами.
- 8 WAV-файлов в `BepInEx\config\EllenJoe\music`; обычные темы получают один из 6 треков, боссовые — `track2_frozone` и `track8_chalice`.
- `[Music] Track2ModeFrozone`: `true` — `frozone` главный боссовый трек; `false` — главный `chalice of mind`, а `frozone` остаётся только для 0-E.
- Выключается через `[Music] Enabled = false` или `F4`.

---

## ⌨️ Горячие клавиши

| Клавиша | Действие | Условие |
|:---:|---|---|
| `F4` | Вкл/выкл замену музыки (сохраняется в конфиг) | всегда |
| `F5` | Вкл/выкл холодные VFX (сохраняется в конфиг) | всегда |
| `F6` | Вкл/выкл тему интерфейса (сохраняется в конфиг) | всегда |
| `F7` | Вкл/выкл модель Эллен (сохраняется в конфиг) | `[Debug] Verbose = true` |
| `F8` | Записать в лог состояние тела Эллен | `[Debug] Verbose = true` |
| `F9` | Переключить FOV `100 ↔ 110` для проверки на лету | `[Debug] Verbose = true` |
| `F10` | Записать в лог текущий FOV из Prefs и камеры | `[Debug] Verbose = true` |

---

## ⚙️ Конфиг

Файл: `BepInEx\config\com.ivan.ellenjoe.cfg` — создаётся автоматически при первом запуске.

| Секция | Ключ | По умолчанию | Что делает |
|---|---|---|---|
| `FOV` | `Enabled` | `true` | Включить FOV-модуль и синхронизацию со слайдером |
| `FOV` | `DefaultFov` | `100` | FOV при запуске (ваниль — `105`) |
| `Model` | `Enabled` | `true` | Полное тело Эллен от первого лица |
| `Model` | `EyeHeight` | `1.30` | Высота точки глаз над корнем тела, м |
| `Model` | `ForwardOffset` | `0.18` | Вынос точки глаз вперёд, м (мин. `1.48 − EyeHeight`) |
| `UI` | `Enabled` | `true` | Лёгкая тема интерфейса |
| `VFX` | `Enabled` | `true` | Холодные VFX |
| `Music` | `Enabled` | `true` | Замена музыки |
| `Music` | `Track2ModeFrozone` | `true` | Кто главный боссовый трек: `frozone` или `chalice of mind` |
| `Debug` | `Verbose` | `false` | Диагностика и `F7…F10` |

В описании `[FOV] Enabled` и в шапке исходников зашиты кредиты и дисклеймер — они видны прямо в конфиге.

---

## 🧩 Как это устроено

```mermaid
flowchart TD
    P["Plugin.cs<br/>BepInEx 5 · GUID com.ivan.ellenjoe · v0.9.0"] --> F["FovController<br/>Harmony: OptionsManager.Update,<br/>CameraController.Update"]
    P --> B["EllenBody + FullBodyData<br/>модель под Player root,<br/>скрытие рук V1, процедурные позы"]
    P --> U["EllenUI<br/>замена спрайтов UI<br/>с восстановлением оригиналов"]
    P --> V["EllenVfx<br/>замена _MainTex и перекраска<br/>ванильных VFX-материалов"]
    P --> M["EllenMusic<br/>Harmony: MusicChanger.Change,<br/>MusicManager.StartMusic / ArenaMusicStart"]
    F --> L["LogOutput.log<br/>проверка в игре"]
    U --> L
    V --> L
    M --> L
    B --> L
```

| Модуль | Строк | Роль |
|---|---:|---|
| `Plugin.cs` | 241 | Точка входа, конфиг, Harmony-патчи, загрузка модулей |
| `FovController.cs` | 206 | FOV по умолчанию, синхронизация со слайдером, `F9/F10` |
| `FullBodyData.cs` | 268 | Парсер бинарного формата `.ellenfull`, сборка `Mesh` и материалов |
| `EllenBody.cs` | 1844 | Привязка тела, скрытие рук V1, процедурные позы, диагностика |
| `EllenUI.cs` | 674 | Runtime-замена спрайтов/текстур UI и откат |
| `EllenVfx.cs` | 1065 | Runtime-замена VFX-текстур и цветов |
| `EllenMusic.cs` | 1244 | Подмена музыкальных клипов и логика боссовых тем |

**Принципы, которые соблюдались на каждом этапе:**

- 🧷 **Ничего не перезаписывается в файлах игры** — только runtime-подмены с запоминанием оригиналов.
- 🎯 **Хитбоксы, баланс, оружие, враги, уровни, кампания и основной UI не меняются.**
- ♻️ **Чистое выключение** — любой модуль возвращает ваниль без перезапуска.
- 📜 **Проверка по `LogOutput.log`** — каждый этап подтверждался строками лога, а не догадками.
- 🛡️ **Бэкапы перед установкой** — скрипты установки/удаления сначала сохраняют заменяемые файлы.

---

## 🚀 Установка

> [!NOTE]
> В репозитории нет готовой DLL и ассетов. Чтобы собрать и запустить мод, нужны установленная ULTRAKILL, BepInEx и свои ассеты (см. [`docs/ASSETS.md`](docs/ASSETS.md)).

### 1. Подготовка игры

1. Установи **BepInEx 5.4.23.2 x64** в папку ULTRAKILL (https://github.com/BepInEx/BepInEx/releases).
2. Запусти игру один раз и закрой — BepInEx создаст `BepInEx\plugins`, `BepInEx\config` и `LogOutput.log`.

### 2. Сборка плагина

Нужны:

- .NET SDK 8 (в оригинальном проекте лежал портативно в `tools\dotnet`);
- ссылки на `BepInEx.dll` и `0Harmony.dll` в `tools\bepinex_ref\BepInEx\core`;
- `Assembly-CSharp.dll` и Unity-модули из `<ULTRAKILL>\ULTRAKILL_Data\Managed`;
- `mscorlib.dll`, `System.dll`, `System.Core.dll`, `Facades\netstandard.dll` из `MonoBleedingEdge\lib\mono\4.5` (путь `$mb` в `build_plugin.ps1` под свой редактор Unity).

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\stage6\build_plugin.ps1 `
    -GameDir "E:\ULTRAKILL" -OutDir "$PWD\stage6\dist"
```

Скрипт вызывает Roslyn `csc.dll` из локального SDK и компилирует `stage6\src\*.cs` в `EllenJoe.dll`.

### 3. Ассеты

Разложи свои ассеты по путям, которые ждёт плагин и скрипты (подробно — в [`docs/ASSETS.md`](docs/ASSETS.md)):

| Что | Куда | Откуда взять |
|---|---|---|
| Модель и текстуры Эллен | `stage6\assets\ellen_full.ellenfull`, `ellen_body.png`, `ellen_hair.png`, `ellen_face.png` | Своя модель/текстуры; `.ellenfull` собирается офлайн-упаковщиком |
| UI (99 PNG) | `stage7\assets\ui\*.png` | `python tools\stage7\make_ui_assets.py` + свои исходники в `stage7\art_src`, `stage7\orig_ui`, `stage7\fonts` и готовые `stage7\rank_faces\face_*.png` |
| VFX (8 PNG) | `stage8\assets\vfx\*.png` | `python tools\stage8\make_vfx_assets.py` + эталонные текстуры в `stage8\tex` |
| Музыка (8 WAV) | `stage9\audio\*.wav` | `python tools\stage9\convert_audio.py` из своих треков |

### 4. Установка

Закрой игру и сначала посмотри план (ничего не меняет):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\stage6\install_plugin.ps1 -DryRun
```

Затем установка (с бэкапом заменяемых файлов в `backup\stage6_<дата_время>`):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\stage6\install_plugin.ps1
```

Скрипт копирует DLL в `BepInEx\plugins\EllenJoe\`, ассеты — в `plugins\EllenJoe\assets\{,ui,vfx}`, музыку — в `BepInEx\config\EllenJoe\music`. Если игра запущена, установка откажется идти.

### 5. Проверка

Запусти игру и открой `BepInEx\LogOutput.log`. В начале должно быть:

```text
[Info   :Ellen Joe Fan Mod (fan-made, AI-written; not affiliated with ULTRAKILL or HoYoverse)] Ellen Joe Fan Mod (...) 0.9.0 loaded. FOV enabled=True, default=100, native slider range=45..160; ...
```

Дальше по мере загрузки сцен:

```text
[UI] replaced RankD -> rank_D
[UI] replaced RankC -> rank_C
[UI] replaced RankB -> rank_B
[UI] replaced RankA -> rank_A
[UI] replaced RankS -> rank_S
[UI] replaced RankSSS -> rank_SSS
[UI] replaced RankSS -> rank_SS
```

Исключений и ошибок в логе быть не должно.

### 6. Удаление

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\stage6\uninstall_plugin.ps1 -DryRun
powershell -NoProfile -ExecutionPolicy Bypass -File tools\stage6\uninstall_plugin.ps1
```

Удаляет DLL, ассеты и музыку мода (с бэкапом), не трогая остальные файлы BepInEx и игры.

---

## 🚫 Что не входит в репозиторий и почему

| Не выложено | Причина |
|---|---|
| Модель Ellen Joe, её текстуры, `.ellenfull`, PNG-атласы | Производные от ассетов HoYoverse (Zenless Zone Zero) |
| Чиби-фанарт для UI и рангов (`stage7/art_src`, `stage7/rank_faces/src`) | Фанатские рисунки из веба (Pinterest / emoji.gg) — только для личного использования |
| Шрифты `BowlbyOneSC` и `VCR OSD Mono` | У шрифтов свои лицензии |
| Оригинальные текстуры и UI-маски игры (`orig_ui`, `stage8/tex`) | Извлечены из файлов ULTRAKILL |
| Музыка (`stage9/audio/*.wav`, исходные MP3) | Чужие треки |
| `EllenJoe.dll` и любые бинарники | Собраны из ассетов и не нужны в исходниках |
| `backup/`, `research/`, `tools/blender-*`, `tools/dotnet`, скриншоты | Тяжёлые локальные файлы и артефакты |

Поэтому в README нет и скриншотов: на любом кадре были бы модель из игры и фанарт. Всё, что можно показать, не задевая чужие права, — **код, скрипты и отчёты** — здесь и лежит.

---

## 📚 Отчёты по этапам

Подробные инженерные отчёты (на русском): что исследовано, какие API найдены, что проверено в игре, какие ошибки были и как исправлены.

| Этап | Отчёт | Тема |
|:---:|---|---|
| 1 | [`STAGE1_REPORT.md`](docs/reports/STAGE1_REPORT.md) | Исследование игры и архитектура |
| 2 | [`STAGE2_REPORT.md`](docs/reports/STAGE2_REPORT.md) | BepInEx, тестовый плагин, чистая установка/удаление |
| 3 | [`STAGE3_REPORT.md`](docs/reports/STAGE3_REPORT.md) | Оружие и рука V1 в рантайме |
| 4 | [`STAGE4_REPORT.md`](docs/reports/STAGE4_REPORT.md) | Руки Эллен на оружии |
| 5 | [`STAGE5_REPORT.md`](docs/reports/STAGE5_REPORT.md) · [`STAGE5_PLAN.md`](docs/reports/STAGE5_PLAN.md) | FOV 100 + синхронизация со слайдером; план этапов 5–10 |
| 6 | [`STAGE6_REPORT.md`](docs/reports/STAGE6_REPORT.md) | Полное тело Ellen Joe от первого лица |
| 7 | [`STAGE7_REPORT.md`](docs/reports/STAGE7_REPORT.md) | Лёгкая тема интерфейса |
| 8 | [`STAGE8_REPORT.md`](docs/reports/STAGE8_REPORT.md) | Холодные VFX |
| 10 | [`STAGE10_REPORT.md`](docs/reports/STAGE10_REPORT.md) | Чиби-иконки рангов |

Этап 9 (замена музыки) реализован в [`EllenMusic.cs`](stage6/src/EllenMusic.cs) и [`convert_audio.py`](tools/stage9/convert_audio.py); отдельный отчёт по нему не писался.

---

## 🧾 Авторство и права

- **ULTRAKILL** — игра студии **New Blood Interactive**, созданная Arsi «Hakita» Patala и командой ULTRAKILL. Все права на игру, её ассеты, персонажей и музыку принадлежат им.
- **Ellen Joe** и **Zenless Zone Zero** — собственность **HoYoverse** (miHoYo). Все права на персонажа, модель, дизайн и связанные материалы принадлежат им.
- **Этот мод** — некоммерческая **фанатская работа**, написанная с помощью **ИИ-ассистента**. Он не связан с HoYoverse, New Blood Interactive, Arsi Patala или командой ULTRAKILL, не спонсируется и не одобряется ими.
- **Код и документация** в этом репозитории распространяются по лицензии [MIT](LICENSE). Лицензия **не распространяется** на игру, персонажа и любые сторонние ассеты; в репозитории их нет.
- Если ты правообладатель и считаешь, что какой-то материал здесь нарушает твои права, — открой issue, и он будет убран.

---

## 📄 Лицензия

Код и документация — [MIT](LICENSE) © 2026 inalivaiko550-eng.
