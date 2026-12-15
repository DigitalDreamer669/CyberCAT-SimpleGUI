# CyberCAT-SimpleGUI CLI: руководство

Инструмент для редактирования сохранений Cyberpunk 2077 **без GUI** — полностью через командную
строку. Ядро — тот же код, что у редактора: логика сейвов взята из `CP2077SaveEditor` (WinForms-оболочка
не нужна), формат файлов читает/пишет `WolvenKit.RED4` с нативным kraken-декомпрессором.

- **Проект:** `CyberCAT.Cli/` (исполняемый файл `cp7save`, net11.0)
- **Собрано и протестировано:** macOS, Apple Silicon (arm64), .NET 11
- **Поддерживаемые версии игры:** сейвы 2.0+; редактор знает форматы до патча 2.5 (сейвы новее — read-only, если не указать `--force`)

---

## 1. Как это устроено (архитектура)

```
CP2077SaveEditor/   GUI-оболочка (WinForms, только Windows, net10.0-windows)
  Utils/SaveFileHelper.cs      — вся логика чтения/правки/записи сейва (без WinForms-зависимостей)
  Utils/OptimizedStatsHelper.cs, PerkHelper.cs, CyberwareHelper.cs, StashHelper.cs,
  ResourceHelper.cs            — чистые хелперы (статы 2.5+, перки, киберWARE, склад, игровые данные)
  Resources/*.json             — игровые данные: классы предметов, имена, перки, факты...
WolvenKit/         сабмодуль (WolvenKit 10.0.0-beta.2, коммит 65ea74b0) + patches/WolvenKit.patch
  WolvenKit.RED4    — формат CSAV/RED4: CyberpunkSaveReader/CyberpunkSaveWriter, типы
  WolvenKit.Core    — сжатие (kraken), сервисы
  WolvenKit.Common  — HashService и пр.
CyberCAT.Cli/      — НОВЫЙ CLI-проект (net11.0, кроссплатформенный)
tools/kraken-arm64/libkraken.dylib — нативный kraken, собранный под arm64 из исходников WolvenKit/kraken
```

**Как CLI отделён от GUI.** В `CyberCAT.Cli.csproj` файлы с логикой сейвов **линкуются прямо из
GUI-проекта** (`<Compile Include="..\CP2077SaveEditor\Utils\..." />`) — это те же самые файлы, что
использует WinForms-редактор, поэтому поведение идентичное, а дублирования кода нет. Из GUI
подтягиваются только файлы без WinForms-зависимостей; двух связанных типов, которых в CLI нет, заменены
шимом `CyberCAT.Cli/Shims.cs`:

- `CP2077SaveEditor.Properties.Resources` — вместо resx из GUI-проекта читает те же JSON из
  встроенных в сборку ресурсов (`resources/` в манифесте assembly);
- `AppearanceHelper2` — пустая заглушка (GUI-версия нужна для диалогов WinForms; через CLI внешность
  не меняется).

GUI-проект при этом **не тронут** — он собирается как раньше (только на Windows, в CI).

**Почему arm64-kraken.** В `WolvenKit/WolvenKit.Core/lib/` лежит `libkraken.dylib` только для x86_64;
arm64-процесс его не загружает. Исходники kraken (`github.com/WolvenKit/kraken`, GPL-3.0) клонируются
в `tools/kraken`, там же сабмодуль `simde`, и из них собирается arm64-версия:

**Готовая arm64-библиотека уже закоммичена в репозиторий**: `tools/kraken-arm64/libkraken.dylib`
(коммит «Add arm64 libkraken.dylib for the CLI»). Для обычной сборки её не пересобирают — CLI
встраивает её в себя при компиляции. Пересборка ниже нужна только для другой архитектуры
(x86_64-Mac, Linux `.so`, Windows `kraken.dll`) или после обновления исходников kraken:

```bash
git clone --depth 1 https://github.com/WolvenKit/kraken.git tools/kraken
cd tools/kraken && git submodule update --init
# в CMakeLists.txt уже стоит FORCE на arm64 (иначе собирается universal x86_64+arm64)
mkdir build && cd build && cmake -DCMAKE_BUILD_TYPE=Release .. && make kraken -j8
cp bin/CMake/libkraken.dylib ../../kraken-arm64/libkraken.dylib
```

arm64-библиотека встраивается в сборку CLI как ресурс (`resources/kraken-arm64.dylib`), а
`KrakenBootstrap` в `Program.Main` ставит `NativeLibrary.SetDllImportResolver`: при первом обращении
к kraken библиотека распаковывается в `$TMPDIR/cp7save/kraken/` и загружается оттуда. Поэтому
опубликованный single-file остаётся одним файлом, а x86_64-dylib из WolvenKit.Core просто игнорируется.

**Важно про Platform.** Не собирайте CLI с `-p:Platform=x64`: сборка помечает managed-сборки как
x64-specific, и arm64-рантайм их не загрузит. Дефолтная сборка (AnyCPU IL) выполняется нативно на
arm64; единственный архитектурно-зависимый компонент — нативный kraken (см. выше).

## 2. Сборка

Требования: .NET SDK 11 (или 10) и git. cmake/clang нужны только если пересобираешь kraken сам —
обычно это не нужно: готовая arm64-библиотека лежит в репозитории (`tools/kraken-arm64/libkraken.dylib`).

```bash
# 1. Сабмодуль WolvenKit (если папка пуста):
git submodule update --init
# или вручную (если .git/config недоступен для записи):
# git init WolvenKit && cd WolvenKit && git remote add origin https://github.com/WolvenKit/WolvenKit.git
# git fetch --depth 1 origin 65ea74b014e11bb41659c65401e43d5ebe4d8d75 && git checkout FETCH_HEAD

# 2. Собрать CLI (патч WolvenKit применяется автоматически при сборке WolvenKit.Core):
dotnet build CyberCAT.Cli/CyberCAT.Cli.csproj -c Release

# Бинарник: CyberCAT.Cli/bin/Release/net11.0/cp7save
```

Release-публикация — **один файл** под arm64 (framework-dependent: на целевой машине нужен
.NET 11 runtime, например `brew install dotnet` или runtime с Microsoft):

```bash
dotnet publish CyberCAT.Cli/CyberCAT.Cli.csproj -c Release -r osx-arm64 --self-contained false \
  -o dist -p:DebugSymbols=false -p:DebugType=none
./dist/cp7save --version
```

В `dist/` остаётся единственный `cp7save` (~36 МБ): внутри уже все managed-сборки, игровые данные
(JSON) и arm64-kraken. Рядом с ним не нужно ничего. Если нужен вариант вообще без установленного
runtime — уберите `--self-contained false` (получится ~116 МБ, но запустится где угодно).

## 3. Безопасность записи

CLI повторяет порядок работы GUI-редактора:

1. сериализация в `sav.dat.tmp`;
2. **проверка** — tmp-файл перечитывается `CyberpunkSaveReader`;
3. копия оригинала в `sav.old` (один раз);
4. резервная копия `sav.<дата-время>.bak`, хранится **последние 5**;
5. подмена `sav.dat`.

Если сейв из версии игры **новее** поддерживаемой (знается по заголовку файла), запись запрещена без
`--force` — как read-only режим в GUI.

Всегда держите копию сейва. Правки квест-фактов и флагов предметов могут сломать прохождение спустя
часы игры — так же предупреждает и README репозитория.

## 4. Команды

Общие опции (можно в любом месте):

| Опция | Значение |
|---|---|
| `-s, --save <путь>` | путь к `sav.dat` (или переменная окружения `CP7_SAVE`) |
| `--output <папка>` | записать `sav.dat` в другую папку (save as), оригинал не трогается |
| `--json` | машинно-читаемый JSON-вывод |
| `--dry-run` | посчитать изменение, но ничего не записывать |
| `--force` | писать даже для неподдерживаемых (более новых) версий игры |

### Информация

```bash
cp7save -s data/ManualSave-592/sav.dat info     # версия, уровень, деньги, инвентарь, факты, хэш
cp7save -s ... verify                            # перечитать файл, проверить round-trip
cp7save -s ... dump                              # дерево нод сейва (имена и типы)
```

### Инвентарь и деньги

```bash
cp7save -s ... inventory [--container player|stash|car-stash] [--search ТЕКСТ] [--json]
cp7save -s ... money set|add|remove <сумма>
cp7save -s ... add-item <tweakdbid> [количество] [--stash]   # id числом (0x...) или именем записи
cp7save -s ... remove-item <tweakdbid> [количество]
cp7save -s ... set-qty <tweakdbid> <количество>
cp7save -s ... to-stash <tweakdbid>           # перенести в тайник (как в GUI: только оружие/одежда)
cp7save -s ... to-inventory <tweakdbid>       # вернуть из тайника
```

### Прокачка персонажа

```bash
cp7save -s ... level set <1..60>
cp7save -s ... xp set <опыт к следующему уровню>
cp7save -s ... attribute set <Strength|Reflexes|TechnicalAbility|Intelligence|Cool> <1..20>
cp7save -s ... skill set <StreetCred|CoolSkill|IntelligenceSkill|ReflexesSkill|StrengthSkill|TechnicalAbilitySkill> <1..60>
cp7save -s ... perk-points set|add <n> [--relic|--attribute]   # очки перков/реликвии/атрибутов
cp7save -s ... perk list [--all] [--json]
cp7save -s ... perk set <тип> <уровень> [--charge]   # --charge списывает/возвращает очки как в игре
cp7save -s ... cyberware get|set <n>               # доп. ёмкость киберwares (модификатор Humanity)
```

### Квест-факты

```bash
cp7save -s ... facts list
cp7save -s ... facts set <имя> <значение>
```

### Перенос между сейвами (transfer)

Копирует «конечное состояние» одного сейва в другой: уровень, атрибуты, навыки, очки перков/реликвии/
атрибутов, выученные перки, ёмкость киберware, деньги и **все** предметы инвентаря и тайника вместе
со статами (tier, моды — клонируются как копирование/вставка в GUI). Квесты и факты остаются у
целевого сейва, то есть сюжетный прогресс не меняется.

```bash
# -s — целевой сейв (его сюжет сохраняем), аргумент — источник
cp7save -s data/ManualSave-592/sav.dat transfer data/AutoSave-18/sav.dat --dry-run
cp7save -s data/ManualSave-592/sav.dat transfer data/AutoSave-18/sav.dat --output ./merged
```

Нюансы: деньги целевого сейва выставляются суммой из источника (его стек денег не клонируется);
предметы получают новые seed/counter и свои копии статов; экипировка на персонаже не переносится
(предметы приходят в инвентарь/тайник); контейнеры других сущностей (торговцы и т.п.) пропускаются;
внешность/пол не трогаются.

### Примеры

```bash
cp7save -s data/ManualSave-592/sav.dat info
cp7save -s data/ManualSave-592/sav.dat money add 50000
cp7save -s data/ManualSave-592/sav.dat level set 40
cp7save -s data/ManualSave-592/sav.dat add-item 0x1E5E61D6 5 --stash
cp7save -s data/ManualSave-592/sav.dat level set 40 --output ./edited   # save as в другую папку
CP7_SAVE=data/ManualSave-592/sav.dat cp7save info                       # через переменную окружения
```

Код возврата: `0` — успех, `1` — ошибка, `2` — ошибка использования.

## 5. Игровые данные (resources/)

Игровые данные **встроены в сборку** (из `CP2077SaveEditor/Resources/`):
`ItemClasses.json`, `DisplayNames.json`, `Perks.json`, `Facts.json`, `Cyberware.json`,
`ModifierGroups.json`, `FastTravel.json` и др. Из них берутся имена предметов, классы (для `add-item`),
перки и известные факты. Ресурсы лежат в манифесте assembly под именами `resources/<файл>.json`
(читает `Shims.cs`). После патча игры их можно перегенерировать утилитой ResourceGenerator
(см. README репозитория), заменить файлы в `CP2077SaveEditor/Resources/` и пересобрать CLI.

## 6. Тестирование

Smoke-тесты против копии реального сейва (`data/ManualSave-592`): проверка записи денег/уровня/перков,
добавления предметов, ротации бэкапов, неизменности оригинала, error-путей. Скрипт:
`CyberCAT.Cli/tests/smoke.sh` (аргумент — папка с сейвом; по умолчанию `data/ManualSave-592`).
Round-trip-тесты WolvenKit
(`CP2077SaveEditor.Tests`) требуют `CP2077_TEST_SAVE` и запускаются на Windows.

## 7. Известные ограничения

- Целевая машина (framework-dependent single-file): нужен [.NET 11 runtime](https://dotnet.microsoft.com/download/dotnet/11.0) (arm64). Без него — published с `--self-contained` (большой, но автономный).
- При первом чтении/записи сейва arm64-kraken распаковывается в `$TMPDIR/cp7save/kraken/` (один файл, ~320 КБ; имя содержит хэш, старое не мешает новому).
- `add-item` работает только с записями, известными из `ItemClasses.json` (имя или hash); для
  «неизвестных» предметов из модов нужен ручной TweakDBID.
- После `remove-item` записи статов предмета могут остаться в StatsSystem (игра их игнорирует; GUI
  делает то же самое).
- Внешность (appearance) через CLI не меняется — только через GUI.
- Сейвы новее 2.5: только чтение (или `--force` на свой риск).
- CLI не имеет undo/redo — бэкапы `sav.old`/`sav.*.bak` и есть «откат».

## 8. Лицензия

CLI собирает компоненты GPL-3.0 (WolvenKit, kraken), поэтому и он распространяется под GPL-3.0 —
так же, как релизы репозитория (см. LICENSE и THIRD-PARTY-NOTICES.md).
