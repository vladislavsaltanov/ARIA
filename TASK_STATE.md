# TASK_STATE

Обновлено: 2026-11-27. Источник: запрос пользователя (3 задачи).
Статусы: `open` → `in_progress` → `done`. Формат задачи: симптом / дефект / гипотеза / RED-GREEN / verify.

---

## T1 — При старте открывается последний открытый проект

**Статус:** done (2026-11-27). **Приоритет:** high. **Область:** app-startup / playlist-selection.

### Симптом
После запуска приложение открывает первый проект в списке, а не тот, что был открыт в конце прошлой сессии.

### Дефект (факты из кода)
- Снапшот восстанавливается вместе с `ActiveId`: `src/ARIA.App/AppHost.cs:172` (`RestoreShow(..., saved.ActiveId, ...)`).
- Но UI-выбор не берёт `ActiveId`: `src/ARIA.App/ViewModels/PlaylistsViewModel.cs:1486`
  `SelectedProject = awaited ?? Projects.FirstOrDefault(p => p.Id == selectedProjectId) ?? Projects.FirstOrDefault();`
  На холодном старте `selectedProjectId == null` → берётся `Projects.FirstOrDefault()` (первый проект).
- Признак активного проекта в VM уже считается (`project.Id == state.ActiveId`, строка 1413), но в выбор не используется.

### Гипотеза (подтверждена чтением кода; семантика согласована 2026-11-27)
На первом `ApplyOnUi` после `RestoreShow` выбор должен сидироваться из `state.ActiveId`; текущий порядок «предыдущий выбор → первый» игнорирует восстановленный ActiveId.

### План (RED-GREEN)
1. **RED:** тест «LoadShow с ActiveId=проект B, порядок [A, B] → `vm.SelectedProject == B`» (headless/VM).
   **GREEN:** в `ApplyOnUi` начальное восстановление выбора — проект с `Id == state.ActiveId`, иначе предыдущий выбор, иначе первый. Не ломать последующие ручные переключения.
   **verify:** `dotnet test tests/ARIA.App.Tests`
2. **REFACTOR:** при необходимости вынести правило выбора в один helper; новых зависимостей нет.

### Затрагивает
`PlaylistsViewModel.cs` (ApplyOnUi), тесты `tests/ARIA.App.Tests/PlaylistsViewModelTests.cs`.
Проверка полной сборки: `dotnet build` 0 предупреждений + `dotnet test` весь солюшен.

---

## T2 — Две строки подсвечены одновременно при клике

**Статус:** done (вариант A, 2026-11-27). **Приоритет:** medium. **Область:** playlist-row styling.

### Симптом
По клику на строку новую и прежнюю выбранные строки подсвечивает одновременно.

### Воспроизвод (скриншот пользователя, 2026-11-27)
Одновременно залиты две соседние строки плейлиста — «02 Deadlock…» и «03 jumpsuit (synth + vocals + drums)»;
пользователь кликнул другую строку, пока была выбрана одна. Это строки `Border.plRow`, не рельс проектов.

### Уже сделано ранее (коммиты `0e3c7c2`, `f540683`, `577bfd6`)
- Fluent-подложка hover/selected убрана: `PlaylistRowItem` — ControlTheme с пустым шаблоном, `FocusAdorner="{x:Null}"`, презентер прозрачен (`src/ARIA.App/App.axaml:35-50`).
- Hover строки вообще без заливки; выбор — `Border.plRow.selected` `#222222` (≈9% белого), переход 120 мс (`src/ARIA.App/Views/PlaylistCenter.axaml:15-28`).
- Контракт запинен тестом `tests/ARIA.App.Tests/NoteEntryHeadlessTests.cs:88` (`Rows_PaintOnlyThemselves_NotTheContainer`): hover → Transparent, selected → `#222222`, презентер контейнера → Transparent.

### RCA (подтверждено headless-пробой)
Проба: клик по строке 0, затем по строке 1, снимок цвета фона каждой строки (`Border.plRow.Background`).

| момент | строка 0 (тассортируется) | строка 1 |
|---|---|---|
| сразу после клика | `#FD2B2B2B` | `#02FEFEFE` |
| +20 мс | **`#DA6E6E6E`** (светло-серая!) | **`#25EEEEEE`** (светло-серая!) |
| +300 мс | `Transparent` | `#FF222222` |

Причина: `BrushTransition Property="Background" Duration="0:0:0.12"` на `Border.plRow` (`PlaylistCenter.axaml:17-21`)
анимирует **и появление, и исчезновение** заливки. На середине перехода обе строки непусты — старая ещё не погасла,
новая уже набрала цвет. Это и даёт кадр с двумя подсвеченными строками и «вспышку».
Постоянное состояние (после перехода) корректно: залита ровно одна строка.

### Варианты фикса (нужно решение пользователя)
- **A (рекомендую):** перенести `Transitions`/`BrushTransition` из `Border.plRow` в стиль `Border.plRow.selected`.
  Тогда при снятии `.selected` переход не применяется → старая строка гаснет мгновенно, новая набирает цвет 120 мс;
  двойной заливки нет. Минимальная правка, контраст-тест проходит.
- **B:** убрать переход совсем (мгновенный выбор) — проще, но против DESIGN.md (120–150 мс ease-out на выборе).
- **C:** оставить как есть и считать это особенностью перехода.

### План (RED-GREEN)
1. **RED:** постоянный тест в `NoteEntryHeadlessTests`: клик по строке 0 → клик по строке 1 → на каждом сэмпле перехода
   не более одной строки с непрозрачной заливкой.
   **GREEN:** вариант A выше.
   **verify:** `dotnet test tests/ARIA.App.Tests`
2. **REFACTOR:** синхронизировать контракт в DESIGN.md (если выбран A — уточнить, что снятие выбора мгновенное).

### Справка context7
Avalonia docs (`/avaloniaui/avalonia-docs`, how-to/listbox-how-to): дефолтный ховер/селект красится через
`ListBoxItem:pointerover /template/ ContentPresenter`; псевдоклассы включают `:focus` и `:focus-visible`
(отличия от `:pointerover` важны для «вспышки при клике»).

---

## T3 — Позиция вставки заметки по ПКМ

**Статус:** done (2026-11-27). **Приоритет:** high. **Область:** playlist-note-entry.

### Симптом / требование
- ПКМ по треку → «вставить заметку» должна добавлять заметку **перед** этим треком.
- ПКМ по пустому месту списка → заметка **в конец** списка.

### Дефект (факты из кода)
- `PlaylistsViewModel.AddNote` (`src/ARIA.App/ViewModels/PlaylistsViewModel.cs:1117-1125`) вставляет после выбранной записи:
  `index = SelectedEntry ... ? IndexOf(selected) + 1 : Entries.Count`.
- Индекс `null` = добавление в конец (`src/ARIA.Core/Runtime/ShowController.cs:1066`) — механика «в конец» уже есть, но VM её не использует.
- Обработчик `OnAddNoteClick` (`src/ARIA.App/Views/PlaylistCenter.axaml.cs:299`) игнорирует то, по какой строке кликнули, и смотрит только на глобальный `SelectedEntry`.
- Пункт «Добавить заметку» сейчас есть только в контекстном меню панели (`PlaylistCenter.axaml:187`), а в меню строки (`PlaylistCenter.axaml:208-221`) его нет.
- При ПКМ по пустому месту `SelectedEntry` может быть авто-первой строкой (`PlaylistsViewModel.cs:1491`) → заметка уедет после первого трека вместо конца.

### Решения пользователя (2026-11-27)
1. «Перед треком» = непосредственно **над** строкой (`IndexOf(anchor)`), а не «после» (`+1`). Подтверждено.
2. Пункт **добавить в контекстное меню строки** (сейчас его там нет), якорь — `MenuItem.DataContext`.
3. ПКМ по пустому месту панели → якоря нет → конец списка (`Index = null`).

Осталось решить при реализации: ПКМ по заметке — тоже вставлять перед ней (общий случай) или не показывать пункт.

### План (RED-GREEN)
1. **RED:** `AddNote` с явным якорем-записью вставляет заметку на `IndexOf(anchor)`; без якоря — в конец (`Index = null`).
   **GREEN:** расширить `AddNote(ProjectVm, EntryVm? anchor)`; `OnAddNoteClick` брать якорь из `MenuItem.DataContext` для меню строки, для меню панели — `null`.
   **verify:** `dotnet test tests/ARIA.App.Tests` (существует `NoteEntryViewModelTests.AddNote_InsertsAfterSelectedEntry_AndSelectsIt` — обновить под новое поведение; контракт Core `NoteEntryTests.AddNote_InsertsAtRequestedIndex` не меняется).
2. **REFACTOR:** при необходимости один тест на «ПКМ по пустому месту → конец».

### Затрагивает
`PlaylistsViewModel.cs`, `PlaylistCenter.axaml(.cs)`, тесты `NoteEntryViewModelTests.cs` / `NoteEntryHeadlessTests.cs`.

---

## T4 — Мерцание строки проекта при клике в списке проектов

**Статус:** done (2026-11-27). **Приоритет:** medium. **Область:** rail-projects / VM rebuild.

### Симптом
Клик по строке проекта в рельсе даёт несколько быстрых мерцаний подсветки.

### RCA (подтверждено пробой)
Проба (`T4ProbeTests`, удалена после снятия данных): каждое выделение проекта давало `CollectionChanged = Reset + Add + Add`
(`Projects.Clear()` + пересоздание всех `ProjectVm`), причём экземпляры проектов пересоздавались (`instances kept: False`).
Список пересоздаёт контейнеры → на них повторно срабатывают стили `:pointerover`/`:selected` с `BrushTransition`,
что и видно как мерцание.

### Фикс
В `PlaylistsViewModel` добавлен быстрый путь: если при пересборке отличается только `ActiveId`
(ключ содержимого `BuildKey(..., includeActive: false)` совпал), коллекция `Projects` не пересоздаётся —
только обновляются флаги `IsActive` (`ProjectVm.SetActive` + `INotifyPropertyChanged`) и выбор.
Прочие изменения (linked, faults, expanded, row settings) по-прежнему идут полной пересборкой.
Тест `ProjectsViewModelTests.SelectionChange_KeepsProjectInstances` (0 collection-событий, те же экземпляры, флаги переключились).

---

## T5 — Перманентная подсветка текущей записи (играет/на паузе)

**Статус:** done (2026-11-27). **Приоритет:** medium. **Область:** playlist-row styling / transport sync.

### Требование
Текущий энтри (играет или на паузе) должен быть подсвечен постоянно, независимо от того, выбран он или нет.

### Решение пользователя (2026-11-27)
Вариант «линия + фон»: фон `BrushHover` (#1A1A1A) + янтарная линия 2px слева; выбранная строка (#222222) перекрывает отметку.

### Реализация
- `TransportDelta` теперь обновляет `_currentEntryId` (Playing/Paused → `Current.EntryId`, иначе null) и перестраивает строки при смене;
  `_currentEntryId` добавлен в `BuildKey`, чтобы изменение не съедалось быстрым путём.
- `EntryVm.IsCurrent`; в `PlaylistCenter.axaml` — `Classes.current` + стиль `Border.plRow.current:not(.selected)`.
- Тест `ProjectsViewModelTests.PlayingEntry_IsMarkedCurrent_AndClearedOnStop` (Play → отмечен, Pause → остаётся, Stop → снимается).
- DESIGN.md: контракт описан в разделе States.

---

## T6 — Рельса проектов: убрать резкий hover, мягкая анимация выбора

**Статус:** done (2026-11-27). **Приоритет:** low. **Область:** rail-projects styling.

### Решение
`RailPlaylists.axaml`: `pointerover` → `Transparent` (локальный селектор перекрывает глобальный `BrushSurfaceAlt`);
выбранная строка — `BrushHover` (#1A1A1A) вместо SurfaceAlt (#1F1F1F); `BrushTransition` 0.3 с перенесён в `:selected`
(появление плавное, снятие мгновенное). DESIGN.md (States, RailProjects) обновлён.
Проверено: build 0 предупреждений; `dotnet test ARIA.slnx` — 1368 зелёных. Коммит `9831191`.

---

## T7 — Единая политика hover/анимаций для всех кнопок и списков

**Статус:** done (2026-11-27, после зелёного прогона). **Приоритет:** medium. **Область:** styling (все представления).

### Правило
Hover больше не даёт резкой заливки: везде BrushHover (#1A1A1A) вместо
SurfaceHi/SurfaceAlt; переход 300 мс ease-out на появление, уход курсора мгновенный.
Семантические цвета (PANIC, текущая строка сценария, mention) сохранены.

### Затронуто
`App.axaml` (глобальный ListBoxItem), `TransportBar` (bar, panic), `MainWindow`
(railAction, ghost — добавлен переход), `SettingsDialog` (action, SectionNav),
`RemotePanel` (action), `QueueColumn` (qRow, headerChip), `RailPlaylists` (railChip),
`PlaylistCenter` (chip, chipIcon), `ScriptPanel` (scriptLine, scriptFooter, TabsList),
`PlaybackHeader` (clockBtn). DESIGN.md — раздел Motion переписан под это правило.
Проверка: `dotnet build` 0 предупреждений; `dotnet test ARIA.slnx` — полный прогон.

---

## T8 — Текст в кнопках/навигации: выравнивание по высоте

**Статус:** done (2026-11-27). **Приоритет:** medium. **Область:** settings-nav layout.

### Симптом
Пользователь: в настройках (список разделов слева) часть текста не выровнена по высоте
внутри своих «кнопок».

### RCA (замер headless)
`SettingsDialogHeadlessTests.NavItems_TextIsVerticallyCentered` измерил центр текстового блока
относительно фона-презентеровха для всех 9 пунктов: до фикса `d = -1.5 px` у ВСЕХ пунктов,
включая выделенные (жирных): `ListBoxItem` по умолчанию имел внутренний отступ (~1.5 px),
из-за чего текст стоял выше центра подсвеченной полосы.

### Фикс
`SettingsDialog.axaml`: явный `ItemTemplate` (TextBlock); на `ListBox#SectionNav ListBoxItem`
`Padding="12,0"` (левый отступ текста) + `VerticalContentAlignment=Center`; на ContentPresenter —
только центрирование (его `Padding` приходит из template binding на Padding элемента).
Замер после фикса: по вертикали `d = -0.5 px`, слева `inset = 12 px` — одинаково у всех пунктов.

### Тест
`NavItems_TextIsVerticallyCentered` — контракт: центр текста в пределах 1 px от центра строки
и левый отступ 12 ± 1 px для каждого пункта.
Проверка всего класса: `dotnet test tests/ARIA.App.Tests --filter SettingsDialogHeadlessTests` — 6/6.

---

## Общие замечания

- Правила репозитория: без комментариев в коде, `TreatWarningsAsErrors`, коммит только после зелёного `dotnet build` + `dotnet test`.
- Полный прогон после каждой задачи: `dotnet build` → `dotnet test` (весь солюшен, 0 предупреждений).
- Итог 2026-11-27 (после T4/T5): `dotnet build` 0 предупреждений; `dotnet test ARIA.slnx` — 1368 зелёных, 0 упавших.
  Коммиты: `a5dc0b7` (T1–T3), `1a58975` (T4–T5), `9831191` (T6), T7 (`718c24e`), T8 — ждёт коммита.
- Реализация: T1 и T3 — `PlaylistsViewModel.cs`; T2 — `PlaylistCenter.axaml` (+ DESIGN.md).
  Визуальную проверку T2 в живом приложении не делали — только headless-контракт (стоит кликнуть строки глазами).

---

## T9 — Импорт папки проекта drag-and-drop молча не работает; нет кнопок в рельсе проектов

**Статус:** done (2026-12-13, коммит `544721c`). **Приоритет:** high. **Область:** rail-projects / import.

### Симптом
Перенос папки с проектом (содержит `.aria/` и `audio/`) в поле проектов — ничего не происходит. В рельсе проектов нет кнопок импорта/экспорта/сохранения.

### Факты из кода
- Drop-обработчик на Grid рельсы есть (`RailPlaylists.axaml:45`, `OnRailDropped`), путь папки ведёт в `ImportDroppedPathsAsync` → `OpenDroppedFolderAsync` → `OpenProjectFolderAsync` (аудио-импорт `<dir>/audio` с барьером шины в хосте подтверждён).
- Тихие выходы: уже известный проект той же папки → только `SetActiveProject`; `TryGetLocalPath()==null` → молчаливый return; `active` уже активен → визуально ничего.
- Команды импорта/экспорта есть только в меню центра плейлиста (`PlaylistCenter.axaml`), в рельсе — лишь «+».

### План (RED-GREEN)
1. **RED:** VM-тест drop папки-упаковки (аудио не зарегистрировано, fake audioImport регистрирует как хост) → проект создан и активен; тест уже-известной папки → статус «уже открыт», не тишина.
2. **GREEN:** извлечение путей через `file.Path.LocalPath` fallback; drop-обработчики также на ListBox; try/catch в async-void хендлерах со статусом; известные-папки — статус; новые кнопки в шапке рельсы (Импорт: файл/ZIP/папка — новая команда с folder picker; Экспорт: файл/ZIP/в папку) через flyout-меню на существующих командах.
3. **verify:** `dotnet test tests/ARIA.App.Tests` (+ полный солюшен).

---

## T10 — Текст кнопки «OK» съезжает вверх

**Статус:** done (2026-12-13, коммит `544721c`). **Приоритет:** low. **Область:** dialogs.

### Факты
OK-кнопки создаются кодом без выравнивания содержимого: `PlaylistCenter.axaml.cs` `ShowInfoDialog` (~212) и `ShowFaultDialog` (~468), `ScriptPanel.axaml.cs` (~116).

### RCA (уточнена ревью)
Fluent 12.1.3: шаблон Button биндит `VerticalContentAlignment` презентера на свойство контрола, а дефолт свойства — `Stretch` (enum 0), сеттера в теме нет; глобальный стиль (`App.axaml:104-112`) задаёт только MinHeight/Padding. Итог: TextBlock растянут на внутреннюю высоту (28px), глифы сверху (~5px вверх). Это НЕ padding-асимметрия T8 (у Button padding уже `12,0`). Утверждение фикс-репорта «дефолт уже Center» опровергнуто исходниками Fluent 12.1.3 — вероятно, проба была после фикса. Явный `Center` в коде — настоящий фикс, а не no-op.

### План
`VerticalContentAlignment = Center` на всех код-созданных кнопках диалогов (PlaylistCenter info/fault/missing/delete-confirm, ScriptPanel import-failed/delete-confirm); headless-контракт в `DialogButtonAlignmentHeadlessTests`. Follow-up (minor ревью): замер центрирования по границам в стиле T8 и покрытие fault/ScriptPanel кнопок тестом.

---

## T11 — Панель «Очередь» открыта по умолчанию

**Статус:** done (2026-12-13, коммит `544721c`). **Приоритет:** low. **Область:** main-window layout.

### Факты
`MainWindow.axaml`: `ContentGrid ColumnDefinitions="260,*,300"`, `QueueColumn` без `IsVisible=False` — закрытое состояние (`SetQueueOpen(false)`: колонка 0 + hidden) никто не выставляет при старте.

### План
Начальное состояние axaml = закрыто (`IsVisible="False"`, колонки `260,*,0`); кнопка «Очередь» открывает как раньше. Headless/VM-тест начального состояния, если есть harness окна; иначе assert на axaml-свойства через headless-сессию.

---

## T12 — Настройки проекта: вкладки вместо одной простыни

**Статус:** done (2026-12-13, коммит `544721c`). **Приоритет:** medium. **Область:** project-settings dialog.

### План
`ProjectSettingsDialog.axaml` → `TabControl`: «Переход» (EndAction + Smoothing), «Нормализация» (enabled + LUFS), «Эквалайзер» (own + 7 слайдеров), «Проект» (gain offset + нумерация заметок); Save/Cancel вне вкладок. VM и биндинги без изменений; headless-тест обновить под выбор вкладок.

---

## T13 — Обычный экспорт теряет настройки; нет Ctrl+S «сохранить в текущий файл проекта»

**Статус:** done (2026-12-13). **Приоритет:** high. **Область:** project file association / save.
**Итог:** обычный экспорт уже нёс settings (шаг 0 зелёный); добавлены карта ассоциаций `project-files.json`, `SaveProjectFileCommand` (Ctrl/Cmd+S, chooser без ассоциации), меню «Сохранить проект»; 1469 тестов солюшена зелёные (без оставленного untracked repro-теста).

### Симптом
Пользователь: настройки внутри проекта не сохраняются при обычном экспорте/импорте; ZIP не нужен — нужен обычный экспорт, и Ctrl+S: сохранить в текущий файл проекта, а если проект не сохранён — предложить варианты сохранения.

### Факты
- Экспорт от 03:32 (`Desktop/ффж/.aria/project.json`, v4) не содержит `settings` — на тот момент настройки ещё не были сохранены (сейв в 03:58 в базу попал). Сквозные тесты диалог→экспорт→импорт (папка и ZIP) зелёные; обычный файловый экспорт покрыт только форматным тестом — добавить VM-уровневый.
- Ассоциации проект↔файл нет: `_projectDirs` только in-memory и только про папки; одиночный файл запоминает лишь директорию.

### План (RED-GREEN)
1. **RED:** тест обычного экспорта (FinishExportAsync) содержит settings и round-trip через ImportDocumentAsync; тесты SaveProjectFile (ассоциация папки перезаписывает файл; без ассоциации — chooser; ассоциация переживает новый VM через файл карты).
2. **GREEN:** карта ассоциаций в VM (`project-files.json` рядом с settings.json: file/zip/folder по GUID проекта), запись при экспорте/импорте всех трёх видов, `SaveProjectFileCommand`, chooser-диалог при отсутствии ассоциации, Ctrl/Cmd+S в MainWindow (не в текстовых полях), пункт меню сохранения.
3. **verify:** полный `dotnet test ARIA.slnx`.

### Итог T9–T12 (2026-12-13, коммит `544721c`, ревью одобрено)
Все четыре пункта закрыты одним коммитом `fix(app): folder drop import, rail buttons, queue default, dialog tabs` (1460 passed). Follow-up minors ревью: замер центрирования T10 по границам; assert вкладок 1–2 в headless; статус в `OpenDroppedFolderAsync` при null-открытии (узкая ветка); визуальная проверка в живом приложении (drag из Finder, иконки рельсы, вид вкладок) — headless это не покрывает.

---

## T14 — Автосохранение ассоциированного файла проекта при изменении настроек

**Статус:** done (2026-12-13). **Приоритет:** medium. **Область:** project file association / autosave.
**Итог:** при изменении `ProjectSettings` ассоциированного проекта файл перезаписывается автоматически (debounce 500 мс на проект, успех молча, ошибка — транзиентный статус); без ассоциации — ничего; Ctrl+S без изменений. Полный солюшен: 1476 тестов зелёные, build 0 предупреждений.

### Запрос
Пользователь: если проект уже был сохранён в файл/папку/ZIP, изменения настроек должны сами попадать в этот файл — без ручного Ctrl+S.

### Факты
- Детект в `RebuildCore` до fast-path по BuildKey: предыдущее состояние (`_lastShow`) vs текущее, равенство настроек через `object.Equals` (та же ссылка у неизменённого состояния; свежий `Build()` диалога считается изменением — одна запись на Save).
- Ядро прямой записи вынесено из `SaveProjectFileAsync` в `WriteProjectFileAsync` (Folder/File/Zip, те же Task.Run/WriteAllTextAsync); Ctrl+S сохраняет прежнее поведение и статусы.
- `CommandBus` дедуплицирует (client, seq): тесту быстрых последовательных сабмитов нужны разные seq — helper `SubmitSettings` получил параметр `seq` (default 1000).

### План (RED-GREEN)
1. **RED:** 4 теста в `ProjectSaveFileTests` — Folder- и File-ассоциация переписываются по смене gain 7.5 (poll ≤5 с, chooser не вызывается, статус пуст); без ассоциации — нет ни chooser, ни файлов; две быстрые смены коалесцируются в последнюю.
2. **GREEN:** `_autosaveCts` per-project debounce в `ProjectsViewModel`; `Dispose` отменяет ожидающие автосейвы.
3. **verify:** `dotnet build` 0 предупреждений; `dotnet test ARIA.slnx` — 1476 зелёных (App.Tests 558).

---

## T15 — Переименование экземпляра трека в плейлисте (per-entry name override)

**Статус:** done (2026-12-13). **Приоритет:** medium. **Область:** playlist entry rename.
**Итог:** ПКМ по записи трека → «Переименовать» → inline-редактирование в строке; Enter/LostFocus коммитит `ProjectOverrides.Name`, Escape отменяет, пустой текст снимает override. Глобальное имя трека и другие записи не затрагиваются. Смена `Name` ассоциированного проекта триггерит T14-автосейв. Полный солюшен: 1491 тест зелёный (App.Tests 573, +12 новых), build 0 предупреждений.

### Запрос
Пользователь: переименовать конкретную запись в плейлисте из контекстного меню, не трогая имя трека глобально.

### Факты
- `ProjectOverrides.Name` уже существует и персистится везде (SQLite overrides, снапшот, экспортное поле `name`); отображение — через `DisplayName = Overrides?.Name ?? имя трека`. Менять модель не пришлось.
- Паттерн для зеркалирования — inline-правка заметки (`_editingNote`/`NoteDraft`/`BeginNoteEdit`/`CommitNoteEdit`/`CancelNoteEdit`, NoteEditor TextBox); merge override — по образцу `SetEntryEndAction`/`SetEntryBacking` (fresh из снапшота, null при возврате к пустому `ProjectOverrides`).
- Сериализатор экспорта (`PlaylistFormat.Options`) без relaxed escaping: кириллица пишется как `\uXXXX` — буквальный подстрочный assert на `"name": "Мой трек"` в JSON невозможен; проверяется экранированная форма + семантический импорт.

### План (RED-GREEN)
1. **RED:** `RenameEntryViewModelTests` (11 фактов: begin/draft, note no-op, commit с сохранением EndAction, пустой draft очищает Name, same-value без изменений, per-instance, cancel, CommitEntryRenameText, pending-commit по смене selection, export/import round-trip, autosave ассоциированной папки) + `RenameEntryHeadlessTests` (TextBox виден/TextBlock скрыт, Enter коммитит, Escape отменяет, LostFocus коммитит). Первый прогон — RED по отсутствию API.
2. **GREEN:** `_renamingEntry`/`RenameDraft`/`BeginEntryRename`/`CommitEntryRename`/`CancelEntryRename`/`CommitEntryRenameText` в `ProjectsViewModel` (pending-commit на смене selection/project, перед note-edit, в AddNote/ToggleNoteExpanded); `EntryVm.IsRenaming` trailing param + `RenameTextVisible`; детект T14 расширен на смену `Overrides.Name` записи; меню «Переименовать» и `RenameEditor` в `PlaylistCenter.axaml`; хэндлеры в code-behind (Enter через `CommitEntryRenameText(entry, box.Text)`, Escape — cancel; `OnPanelPointerPressed` расширен на rename).
3. **verify:** `dotnet build` 0 предупреждений; `dotnet test ARIA.slnx` — 1491 зелёный.
