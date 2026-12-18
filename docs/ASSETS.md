# Ассеты: что нужно моду и как собрать своё

В репозитории **только код**. Плагин при запуске читает файлы из своей папки `assets` и из `BepInEx\config\EllenJoe\music`; без них он не покажет модель, тему, VFX и музыку. Ниже — что именно ожидается и какие файлы нужно подготовить самому.

> [!WARNING]
> Не копируй в репозиторий и не публикуй ассеты из игры, модели/текстуры HoYoverse, фанарт из интернета и чужие треки. Для публичного репозитория они не подходят. Всё, что описано ниже, пользователь делает локально для личного использования.

---

## 1. Модель Эллен (`stage6/assets/`)

| Файл | Что это |
|---|---|
| `ellen_full.ellenfull` | Бинарный пакет, который парсит `FullBodyData.cs`: кости, вершины, нормали, UV, веса скиннинга, индексы и ключи атласов |
| `ellen_body.png`, `ellen_hair.png`, `ellen_face.png` | Текстуры-атласы для материалов `body`, `hair`, `face` |

Формат `.ellenfull` (little endian) описан в комментарии к `FullBodyData.cs`:

```text
magic "ELFL", u16 version, u16 boneCount, u32 vertCount, u32 triCount, u32 submeshCount,
u32 indexCount[submeshCount], (u8 len + utf8 atlasKey)[submeshCount],
bones[boneCount]: u16 nameLen + utf8 name, i16 parent, f32x3 localPos, f32x4 localRot,
                  f32x3 localScale, f32x16 bindpose (row-major),
f32x3 verts, f32x3 normals, f32x2 uvs, u16x4 boneIndices, f32x4 boneWeights,
u32 indices (все сабмеши подряд)
```

Модель — в той же системе координат и с тем же скелетом, под которые настроены константы в `EllenBody.cs`. Упаковщик `.ellenfull` в репозиторий не входит; формат описан ниже, чтобы можно было написать свой.

---

## 2. Интерфейс (`stage7/`)

Генератор: `python tools/stage7/make_ui_assets.py` → пишет PNG в `stage7/assets/ui/`.

Что нужно подготовить:

| Папка | Содержимое |
|---|---|
| `stage7/art_src/` | Свои исходники: чиби-арт для меню, сложности, плиток и т.п. (имена файлов — по вызовам `load(...)` в `make_ui_assets.py`) |
| `stage7/orig_ui/` | Белые UI-маски для перекраски с сохранением формы (извлекаются из установленной игры для личного использования) |
| `stage7/fonts/` | `BowlbyOneSC-Regular.ttf` и `VCR_OSD_MONO_1.001.ttf` (или замени пути `F_DISPLAY` / `F_MONO` на свои шрифты) |
| `stage7/rank_faces/` | `face_D.png`, `face_C.png`, `face_B.png`, `face_A.png`, `face_S.png`, `face_SS.png`, `face_SSS.png`, `face_U.png` — 128×128 RGBA |

Чиби-лица для рангов делает `python tools/stage7/make_rank_chibi.py [out_dir]`: он берёт 8 **разных** исходников из `stage7/rank_faces/src/` (имена и координаты кругов заданы в словаре `CIRCLES`) и добавляет эффекты по рангу — от спокойной улыбки `D` до золотых глаз и двойных шипов `U`. Положи туда свои картинки и поправь `CIRCLES` под них. `make_ui_assets.py` ждёт готовые `face_D.png`, `face_C.png`, `face_B.png`, `face_A.png`, `face_S.png`, `face_SS.png`, `face_SSS.png`, `face_U.png` в `stage7/rank_faces/` (128×128 RGBA) — без них генерация UI остановится.

Зависимости: Python 3.11+, `Pillow`, `numpy`.

---

## 3. VFX (`stage8/`)

Генератор: `python tools/stage8/make_vfx_assets.py` → пишет 8 PNG в `stage8/assets/vfx/`. Можно передать имена конкретных текстур аргументами, чтобы пересобрать только их.

- На входе — эталонные текстуры игры в `stage8/tex/` (`muzzleflash.png`, `muzzleflashwhite.png`, `spark.png`, `smokesprite.png`, `shockwavetex.png`, `flame.png`, `flamecolorless.png`, `blooddrop.png`).
- Генератор сохраняет альфа-силуэт и меняет только цвет: белые детали → ледяные, средние тона → холодный синий, края → тёмно-синий, горячий красный → приглушённый кримсон.
- `--check` из шапки файла не реализован: запускай без флага.

Зависимости: `Pillow`, `numpy`.

---

## 4. Музыка (`stage9/`)

Конвертер: `python tools/stage9/convert_audio.py` → пишет WAV в `stage9/audio/`.

Положи 8 своих аудиофайлов с такими именами в папку `ELLEN_MUSIC_DIR` (по умолчанию `~/Music/EllenJoeMusic`):

```text
track1.mp3
track2_frozone.mp3
track3.mp3
track4.mp3
track5.mp3
track6.mp3
track7.mp3
track8_chalice.mp3
```

(расширение может быть любым, которое декодирует PyAV или ffmpeg; имена WAV-файлов на выходе — `track1.wav`, `track2_frozone.wav`, …, `track8_chalice.wav`.)

- Выход: 44,1 кГц, 16 бит, стерео, с короткими fade-in/out по 5 мс.
- Пики выше `0.985` мягко нормализуются; исходные файлы не изменяются.
- `track2_frozone` и `track8_chalice` используются только на боссовых темах; остальные шесть распределяются по спокойным, боевым и сюжетным темам.

Зависимости: `numpy`, `soundfile`, `av`, `imageio-ffmpeg`.

---

## 5. Установка ассетов в игру

`tools/stage6/install_plugin.ps1` ожидает:

```text
stage6/dist/EllenJoe.dll
stage6/assets/ellen_full.ellenfull
stage6/assets/ellen_body.png
stage6/assets/ellen_hair.png
stage6/assets/ellen_face.png
stage7/assets/ui/*.png          (99 файлов в оригинальной сборке)
stage8/assets/vfx/*.png         (8 файлов)
stage9/audio/*.wav              (8 файлов)
```

Сначала запусти `-DryRun`, чтобы увидеть список действий, затем — без флага. Перед заменой всё сохраняется в `backup/stage6_<timestamp>/`. Игра должна быть закрыта.
