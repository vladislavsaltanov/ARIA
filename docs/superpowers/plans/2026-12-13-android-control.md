# Вкладка «Управление» в ARIA Monitor — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Нативная вкладка «Управление» в Android ARIA Monitor — полный паритет с веб-пультом (32 команды), без WebView, хост не изменяется.

**Architecture:** Новый control-канал в чистом Kotlin-core (`ControlProtocol` DTO+кодек, `ControlSession`) по паттернам мониторной сессии; в app — OkHttp-транспорт, ViewModel, Compose-экран с двумя вкладками верхнего уровня и пятью подвкладками. Сессия управления — отдельная, мониторный аудио-путь не затрагивается.

**Tech Stack:** Kotlin, kotlinx-coroutines/serialization (как монитор), OkHttp 5, Jetpack Compose (M3), DataStore Preferences; хост-тесты — xUnit (.NET), только fixture.

**Spec:** `docs/superpowers/specs/2026-12-13-android-control-design.md`

## Global Constraints

- Хост: продуктовый код и протокол не меняются. Разрешается только тестовый проект `tests/ARIA.Remote.Tests` (fixture + контрактный тест).
- Команды — ровно набор веба, 32 типа: `play`, `pause`, `stop`, `next`, `replay`, `panic`, `seek_to`, `set_track_grid`, `set_default_end_action`, `remove_from_queue`, `clear_queue`, `move_queue_item`, `create_project`, `rename_project`, `delete_project`, `set_active_project`, `add_entry`, `move_entry`, `remove_entry`, `jump_to`, `play_track`, `set_entry_overrides`, `create_script`, `rename_script`, `delete_script`, `add_script_line`, `update_script_line`, `remove_script_line`, `set_master_gain`, `set_muted`, `set_preview_gain`, `set_preview_muted`. Обёртка кадра: `{client, seq, command:{type, ...}}`, snake_case ключи как у веба.
- Никаких комментариев в коде. Ноль предупреждений: Kotlin `allWarningsAsErrors`, C# `TreatWarningsAsErrors`. Интерфейс на русском (`strings.xml`), идентификаторы кода английские.
- Тесты только через интерфейсы (`Authenticator`, `ControlTransport`, `SettingsStore`); core-тесты на фейках, без телефона и сети.
- Мишени ≥ 44px (существующий `StageButton` — 56dp), контраст по `StageColors`, состояние не только цветом.
- Идентификаторы сущностей хоста (guid) в Kotlin — непрозрачные `String`, не парсятся.
- Неизвестные поля JSON игнорируются; отсутствующие необязательные поля DTO не роняют декодирование кадра.
- Длительности хоста — строки `"hh:mm:ss.fffffff"`; парсинг в мс повторяет `parseIsoTicks` веба (секунды с дробью × 1000, округление).
- Gain-конверсии повторяют веб: `pctToGainDb(pct)`: pct ≤ 0 → −80; иначе clamp(40·log10(pct/100), −80…12) с округлением до 0.1. `gainDbToPct(db)`: db ≤ −80 → 0; иначе clamp(100·10^(db/40), 0…125).
- Реконнект: outline как у веба и монитора — `LinkPolicy` 500 → 5000 мс удвоением, сброс после успешного открытия.
- Термины — CONTEXT.md: вкладки «Мониторинг»/«Управление», Queue, Playlist (проект), Script, Mention.

## Review Focus

- Кадр delta приходит, пока открыта форма редактора (проект/строка сценария): черновик формы не сбрасывается снапшотом — только при повторном открытии редактора. Тест — в Task 11 (draft) и Task 12 (script editor draft).
- Хост молчит по position, когда воспроизведение на стопе (кадров нет): это не обрыв — состояние Online сохраняется, время показывает последнее/«--:--». Тест — Task 7.
- Команда отклонена хостом (rejected; например locked-шоу): состояние не двигается оптимистично, UI показывает подсказку и иную вибрацию. Тест — Task 7.
- Сохранённая роль Control, а живой `/auth` ответил Listen (или наоборот): живая роль перекрывает сохранённую; смена пары сбрасывает сохранённую. Тест — Task 8.
- Apply overrides на вхождении с маркерами и фейдами из снапшота: outgoing JSON несёт `position_ticks`/`action:int`, `in_ticks`/`in_curve` — ровно формы `CommandCodec.ParseMarker`/`ParseOverrides` хоста. Тест — Task 6.

## File Structure

Создаются:

- `tests/fixtures/control/*.json` — кадры хоста (snapshot, delta×4, position, lufs), генерируются настоящим хостом.
- `tests/ARIA.Remote.Tests/ControlContractTests.cs` — валидация fixture против живых кадров (прецедент: `MonitorContractTests`).
- `android/core/src/main/kotlin/aria/monitor/core/ControlProtocol.kt` — DTO частиц и `ControlCodec` (decode кадров, encode команд, перевод overrides).
- `android/core/src/main/kotlin/aria/monitor/core/ControlSession.kt` — сессия: auth+роль, сокет, реконнект, seq/ack, применение кадров, push предпрослушки.
- `android/app/src/main/kotlin/aria/monitor/app/OkHttpControlTransport.kt` — `ControlTransport` на OkHttp (паттерн `OkHttpTransport.Bridge`, переиспользует `forMonitorSocket`).
- `android/app/src/main/kotlin/aria/monitor/app/ui/ControlViewModel.kt` — состояние экрана: сессия, effectiveRole, preview-настройки, действия для вкладок.
- `android/app/src/main/kotlin/aria/monitor/app/ui/ControlScreen.kt` — оболочка «Управления»: подвкладки, чип соединения, закреплённый PANIC, диалоги.
- `.../ui/ControlNow.kt`, `ControlQueue.kt`, `ControlSound.kt`, `ControlProjects.kt`, `ControlScript.kt` — пять подвкладок.

Изменяются: `core/LinkPolicy.kt` (RemoteRole, role в Ok), `core/Settings.kt` (PreviewSettings, SettingsStore += role/preview), `core/Transport.kt` (ControlTransport), `core/PairingLink.kt`, `core/UiFormat.kt` (parse/format/gain хелперы), `app/HttpAuthenticator.kt`, `app/DataStoreSettings.kt`, `app/AppStores.kt`, `app/ui/AppFlowViewModel.kt` (`onPairingChanged`), `app/MainActivity.kt` (переключатель вкладок, StoppedDialog только над «Мониторингом»), `app/ui/PairingScreen.kt` (текст scan_foreign), `res/values/strings.xml`, `tests/ARIA.Remote.Tests.csproj` (линк fixture).

Тесты: `android/core/src/test/.../ControlCodecTest.kt`, `ControlSessionTest.kt`, `PairingLinkTest.kt` (правка), `UiFormatTest.kt` (дополнение); `android/app/src/test/.../HttpAuthenticatorTest.kt` (дополнение), `DataStoreSettingsTest.kt` (дополнение), `AppFlowViewModelTest.kt` + `ControlViewModelTest.kt`.

Команды проверки (префикс Android: `. scripts/android-env.sh` из корня, далее `cd android`):

- Core: `./gradlew :core:test --tests "aria.monitor.core.<TestClass>"`
- App unit: `./gradlew :app:testDebugUnitTest --tests "aria.monitor.app.<TestClass>"`
- Lint: `./gradlew :app:lintDebug`
- Хост: `dotnet test tests/ARIA.Remote.Tests --filter <Name>` (loopback флаки допустимы — перезапуск, см. AGENTS.md)

---

### Task 1: Fixtures control + контрактный тест хоста

**Files:**
- Create: `tests/fixtures/control/snapshot.json`, `delta-show.json`, `delta-transport.json`, `delta-queue.json`, `delta-mixer.json`, `position.json`, `lufs.json`
- Create: `tests/ARIA.Remote.Tests/ControlContractTests.cs`
- Modify: `tests/ARIA.Remote.Tests/ARIA.Remote.Tests.csproj` (линк `fixtures\control\*.json` по образцу monitor)

**Interfaces:**
- Consumes: `RemoteHost` + фейковый `ICommandBus` тест-проекта, `TestClient.ConnectAsync(Uri, string)` / `WaitForAsync(Func<JsonElement,bool>, TimeSpan)` (`tests/ARIA.Remote.Tests/TestClient.cs`), сравнение форм из `MonitorContractTests.ShapeDifferences` (скопировать подход, не файл).
- Produces: fixture expectations для Task 5 (`ControlCodecTest` читает те же JSON).

- [ ] **Step 1: Сгенерировать fixture из настоящего хоста**

Поднять `RemoteHost` с фейковым bus, чей `Snapshot()` возвращает богатое состояние: проект с TrackEntry (overrides со всеми полями: name, color, note, gainDb, endAction, in/out Fade, cueIn/cueOut, markers[{name, position, action}], backing) и NoteEntry; DeckContent current/next с grid, markers, color; несколько Script со строками по 0/1/2 Mention; faulted треки. Захватить кадры: snapshot при connect к `/ws` с control-токеном, delta каждого типа (поднять событие из фейка), position/lufs (через `PlaybackMonitor`/`MeterMonitor` в `RemoteOptions`-хост, как в `RemoteHostTests`), сохранить в `tests/fixtures/control/`.

- [ ] **Step 2: Написать `ControlContractTests`**

Тесты `Snapshot_MatchesFixture`, `Delta_<partition>_MatchesFixture`, `Position_MatchesFixture`, `Lufs_MatchesFixture`: сравнить форму (ключи, типы, enum-строки) живого кадра с fixture тем же сравнением, что `MonitorContractTests` (путь первого различия в сообщении).

- [ ] **Step 3: Run**

Run: `dotnet test tests/ARIA.Remote.Tests --filter ControlContractTests`
Expected: PASS. Fixture скрипт-проверкой не трогаем (`scripts/test-js.sh` их не читает).

- [ ] **Step 4: Commit**

```bash
git add tests/fixtures/control tests/ARIA.Remote.Tests/ControlContractTests.cs tests/ARIA.Remote.Tests/ARIA.Remote.Tests.csproj
git commit -m "test(remote): fixture и контракт кадров /ws для control-клиента" -m "Богатые формы хоста, сгенерированные из живого RemoteHost; продуктовый код хоста не тронут."
```

---

### Task 2: Роль в цепочке авторизации

**Files:**
- Modify: `android/core/src/main/kotlin/aria/monitor/core/LinkPolicy.kt`
- Modify: `android/app/src/main/kotlin/aria/monitor/app/HttpAuthenticator.kt`
- Test: `android/app/src/test/kotlin/aria/monitor/app/HttpAuthenticatorTest.kt`

**Interfaces:**
- Produces: `enum class RemoteRole { Listen, Control }`; `AuthResult.Ok(val token: String, val role: RemoteRole)`; `SignInOutcome.Ok(val token: String, val role: RemoteRole)`. `HttpAuthenticator` парсит поле `role`: `"control"` → Control, всё прочее (включая отсутствие поля и не-JSON тело без token) — существующее поведение, роль Listen.

- [ ] **Step 1: Failing tests**

В `HttpAuthenticatorTest` добавить: тело `{"token":"t","role":"control"}` → Ok с ролью Control; существующие тела только с token (строки 55, 150) → Ok с ролью Listen (тесты уже есть — только расширить assert).

- [ ] **Step 2: Run (fail)**

Run: `:app:testDebugUnitTest --tests "aria.monitor.app.HttpAuthenticatorTest"`
Expected: FAIL (нет поля role).

- [ ] **Step 3: Implement**

В `LinkPolicy.kt` добавить `RemoteRole` и поле `role` в оба `Ok` (мониторная `Session` роль игнорирует — вызовы `signIn` компилируются без изменений логики). В `HttpAuthenticator.token()` рядом с token читать `role` тем же `peekBody` JSON; `AuthResult.Ok(token, roleOrListen)`. `ActiveHost` публикуется как раньше при любом Ok.

- [ ] **Step 4: Run (pass) + полный app unit**

Run: `:app:testDebugUnitTest`
Expected: PASS, существующие тесты монитора не изменены по смыслу.

- [ ] **Step 5: Commit**

```bash
git add android/core/src/main/kotlin/aria/monitor/core/LinkPolicy.kt android/app/src/main/kotlin/aria/monitor/app/HttpAuthenticator.kt android/app/src/test/kotlin/aria/monitor/app/HttpAuthenticatorTest.kt android/core/src/main/kotlin/aria/monitor/core/Session.kt
git commit -m "feat(monitor): роль из /auth в AuthResult, отсутствующая роль = Listen" -m "Fail-closed для будущего пульта; монитор на старых хостах с token-only ответом работает как раньше."
```

---

### Task 3: Хранение роли пары и настроек предпрослушки

**Files:**
- Modify: `android/core/src/main/kotlin/aria/monitor/core/Settings.kt`
- Modify: `android/app/src/main/kotlin/aria/monitor/app/DataStoreSettings.kt`
- Test: `android/app/src/test/kotlin/aria/monitor/app/DataStoreSettingsTest.kt`

**Interfaces:**
- Produces: `data class PreviewSettings(val muted: Boolean = false, val gainPct: Double = 100.0)`; `SettingsStore` += `suspend fun loadPairingRole(): RemoteRole?`, `suspend fun savePairingRole(role: RemoteRole?)`, `suspend fun loadPreviewSettings(): PreviewSettings`, `suspend fun savePreviewSettings(settings: PreviewSettings)`. `savePairing(...)` (любой аргумент) всегда сбрасывает `pairing_role`. Все фейки `SettingsStore` в тестах core/app дополнить этими методами (дефолты: null / PreviewSettings()).

- [ ] **Step 1: Failing tests**

Roundtrip: savePairingRole(Control) → load = Control; savePairing(newPairing) → loadPairingRole = null; savePairing(null) → null; preview roundtrip включая clamp gainPct в 0..125 при load.

- [ ] **Step 2: Run (fail); Step 3: Implement в DataStoreSettings**

Ключи: `pairing_role` (string "listen"/"control"), `preview_muted` (bool), `preview_gain_pct` (double). `savePairing` удаляет `pairing_role` в той же транзакции edit.

- [ ] **Step 4: Run**

Run: `:app:testDebugUnitTest --tests "aria.monitor.app.DataStoreSettingsTest"` + `:core:test`
Expected: PASS (фейки обновлены).

- [ ] **Step 5: Commit**

```bash
git add android/core/src/main/kotlin/aria/monitor/core/Settings.kt android/app/src/main/kotlin/aria/monitor/app/DataStoreSettings.kt android/app/src/test
git commit -m "feat(monitor): сохранённая роль пары и настройки предпрослушки в DataStore" -m "savePairing сбрасывает роль; preview gain/muted персистятся как localStorage у веба."
```

---

### Task 4: QR пульта в сканнере

**Files:**
- Modify: `android/core/src/main/kotlin/aria/monitor/core/PairingLink.kt`
- Test: `android/core/src/test/kotlin/aria/monitor/core/PairingLinkTest.kt`

**Interfaces:**
- Produces: `PairingLink.parse` принимает путь `/` и пустой путь? Нет — только `/` ровно (как `BuildUrl` десктопа: `http://host:port/?id=&key=`), с теми же требованиями непустых id/key. `/monitor` — как раньше. Остальные пути — null.

- [ ] **Step 1: Перевернуть тест**

`parseRejectsControlQr` → `parseAcceptsControlQr`: `http://192.168.1.10:5000/?id=abc&key=xyz` → Pairing(host, 5000, abc, xyz). Добавить: `.../?id=abc` → null.

- [ ] **Step 2: Run (fail); Step 3: Implement**

В `parse`: условие пути — `uri.rawPath == "/monitor" || uri.rawPath == "/"`. `pairingFromScan` не меняется.

- [ ] **Step 4: Run**

Run: `:core:test --tests "aria.monitor.core.PairingLinkTest"`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add android/core/src/main/kotlin/aria/monitor/core/PairingLink.kt android/core/src/test/kotlin/aria/monitor/core/PairingLinkTest.kt
git commit -m "feat(monitor): QR пульта (корень) принимается сканнером наравне с QR монитора"
```

---

### Task 5: DTO и декодирование кадров /ws

**Files:**
- Create: `android/core/src/main/kotlin/aria/monitor/core/ControlProtocol.kt`
- Modify: `android/core/src/main/kotlin/aria/monitor/core/UiFormat.kt` (+ `parseDurationMs`, `formatClockMs`, `parseClockInputMs`)
- Test: `android/core/src/test/kotlin/aria/monitor/core/ControlCodecTest.kt` (decode часть), `UiFormatTest.kt` (дополнение)

**Interfaces:**
- Produces DTO (длительности — `Long?` мс, id — `String`): `BeatGridDto(bpm: Double, beatsPerBar: Int, firstBeatMs: Long?)`, `MarkerDto(name: String, positionMs: Long, action: String)`, `FadeDto(durationMs: Long, curve: String)`, `DeckContent(entryId: String?, trackId: String, displayName: String, color: String?, endAction: String, durationMs: Long?, cueInMs: Long?, cueOutMs: Long?, grid: BeatGridDto?, markers: List<MarkerDto>, backingTrackId: String?)`, `TransportState(status: String, current: DeckContent?, next: DeckContent?, faulted: List<String>)`, `QueueItem(entryId: String?, trackId: String, displayName: String, color: String?)`, `QueueState(items: List<QueueItem>)`, `ShowClockState(elapsedMs: Long, running: Boolean)`, `ProjectEntry(id: String, content: EntryContent)`, sealed `EntryContent { data class Track(val trackId: String, val overrides: ProjectOverrides?) ; data class Note(val text: String) }` (по `kind`), `ProjectOverrides(name: String?, color: String?, note: String?, gainDb: Double?, endAction: String?, fadeIn: FadeDto?, fadeOut: FadeDto?, cueInMs: Long?, cueOutMs: Long?, markers: List<MarkerDto>?, backingTrackId: String?)` (снапшотные имена полей camelCase; `audio` не моделируем), `Project(id: String, name: String, entries: List<ProjectEntry>)`, `ScriptLine(id: String, atElapsedMs: Long, text: String, mentions: List<String>)`, `Script(id: String, name: String, lines: List<ScriptLine>)`, `TrackDigestEntry(trackId: String, displayName: String, grid: BeatGridDto?)`, `ShowState(projects: List<Project>, activeId: String?, locked: Boolean, clock: ShowClockState, scripts: List<Script>, trackDigest: List<TrackDigestEntry>, defaultEndAction: String)`, `MixerState(masterGainDb: Double, muted: Boolean)`.
- Produces кадры: sealed `ControlFrame { Snapshot(val show: ShowState, val transport: TransportState, val queue: QueueState, val mixer: MixerState); data class TransportUpdated(val state: TransportState); data class QueueUpdated(val state: QueueState); data class ShowUpdated(val state: ShowState); data class MixerUpdated(val state: MixerState); data class Position(val filePositionMs: Long?, val remainingMs: Long?); data class Lufs(val momentary: Double?); data class Ack(val seq: Long); data class Rejected(val seq: Long, val reason: String?) }`; `ControlCodec.decode(text: String): ControlFrame?` — неизвестный/битый кадр → null (паттерн `ProtocolCodec.decode`), ручной разбор `JsonObject` с толерантностью к отсутствующим полям.
- `parseDurationMs("00:01:23.4567890") == 83457` (округление как веб: float-секунды ×1000 round — уточнить тестом на fixture-значениях; битая строка → null). `formatClockMs(3723000) == "1:02:03"`, `formatClockMs(83000) == "1:23"`, `formatClockMs(null) == "--:--"`. `parseClockInputMs("12:34") == 754000`, `parseClockInputMs("1:02:03") == 3723000`, `"12:75"` → null (правило веба).

- [ ] **Step 1: Failing tests**

Decode каждого fixture из Task 1: snapshot → поля ( track entry с overrides целиком, note entry, grid, multi-mention); delta каждой частицы; position/lufs; ack/rejected по ручным JSON. Плюс `garbage → null`, кадр без `event` → null.

- [ ] **Step 2: Run (fail); Step 3: Implement**

DTO + decode-хелперы (`obj.str("name")` и т.п. приватные в файле). `UiFormat` += три функции выше + `gainDbToPct`/`pctToGainDb` из Global Constraints с тестами-векторами там же.

- [ ] **Step 4: Run**

Run: `:core:test --tests "aria.monitor.core.ControlCodecTest" --tests "aria.monitor.core.UiFormatTest"`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add android/core/src/main/kotlin/aria/monitor/core/ControlProtocol.kt android/core/src/main/kotlin/aria/monitor/core/UiFormat.kt android/core/src/test/kotlin/aria/monitor/core/ControlCodecTest.kt android/core/src/test/kotlin/aria/monitor/core/UiFormatTest.kt
git commit -m "feat(monitor): DTO частиц /ws и декодирование кадров control" -m "Ручной толерантный разбор JSON; длительности в мс по семантике parseIsoTicks веба."
```

---

### Task 6: Кодирование 32 команд, включая перевод overrides

**Files:**
- Modify: `android/core/src/main/kotlin/aria/monitor/core/ControlProtocol.kt`
- Test: `android/core/src/test/kotlin/aria/monitor/core/ControlCodecTest.kt` (encode часть)

**Interfaces:**
- Produces: sealed `RemoteCommand` — objects `Play, Pause, Stop, Next, Replay, Panic, ClearQueue`; data classes `SeekTo(positionMs: Long)`, `JumpTo(entryId: String)`, `PlayTrack(trackId: String)`, `RemoveFromQueue(index: Int)`, `MoveQueueItem(from: Int, to: Int)`, `CreateProject(name: String)`, `RenameProject(id: String, name: String)`, `DeleteProject(id: String)`, `SetActiveProject(id: String)`, `AddEntry(projectId: String, trackId: String)`, `MoveEntry(entryId: String, newIndex: Int)`, `RemoveEntry(entryId: String)`, `SetEntryOverrides(entryId: String, overrides: ProjectOverrides?)`, `SetMasterGain(gainDb: Double)`, `SetMuted(muted: Boolean)`, `SetPreviewGain(gainDb: Double)`, `SetPreviewMuted(muted: Boolean)`, `SetTrackGrid(trackId: String, grid: BeatGridDto?)` (null → `{track, bpm: null}`), `SetDefaultEndAction(endAction: String)`, `CreateScript(name: String)`, `RenameScript(id: String, name: String)`, `DeleteScript(id: String)`, `AddScriptLine(scriptId: String, atMs: Long, text: String, mentions: List<String>)`, `UpdateScriptLine(scriptId: String, lineId: String, atMs: Long, text: String, mentions: List<String>)`, `RemoveScriptLine(scriptId: String, lineId: String)`.
- `ControlCodec.encode(client: String, seq: Long, command: RemoteCommand): String` — объект `{client, seq, command:{type, ...}}` ровно с ключами Global Constraints.
- Overrides encode: только не-null поля; `markers[]` → `{name, position_ticks: positionMs*10000, action: ordinal}` (Pause=0, None=1, RepeatFromPrevious=2, Restart=3 — порядок `MarkerAction` хоста); `fadeIn` → `in_ticks`/`in_curve` (Linear=0, Logarithmic=1, Exponential=2, SCurve=3), `fadeOut` → `out_ticks`/`out_curve`; `cueInMs` → `cue_in_ticks`, `cueOutMs` → `cue_out_ticks`; `gainDb` → `gain_db`; `endAction` → `end_action`; `backingTrackId` → `backing`. `SetEntryOverrides` с `overrides == null` → ключ `overrides` отсутствует.

- [ ] **Step 1: Failing tests**

Каждый тип команды: точный ожидаемый JSON-строка или распарсенный `JsonObject` equality на ключи/значения (32 кейса, часть — параметризованно). Отдельные кейсы: overrides с marker+fade (Review Focus #5: `{"name":"гром","position_ticks":300000000,"action":0}` на входе 30_000 мс/Pause — как в `EntryOverridesMarkersTests` хоста); сброс overrides без ключа; `SetTrackGrid(null)` → `bpm: null`.

- [ ] **Step 2: Run (fail); Step 3: Implement**

`encode` через `buildJsonObject`; приватный `encodeOverrides(ProjectOverrides): JsonObject`, таблицы ordinal-ов константами в файле.

- [ ] **Step 4: Run**

Run: `:core:test --tests "aria.monitor.core.ControlCodecTest"`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add android/core/src/main/kotlin/aria/monitor/core/ControlProtocol.kt android/core/src/test/kotlin/aria/monitor/core/ControlCodecTest.kt
git commit -m "feat(monitor): кодирование 32 команд пульта с переводом overrides в формы хоста" -m "Маркеры/фейды: тики и int-ординалы как ждёт CommandCodec; велосипед веба с копированием снапшота не повторяем."
```

---

### Task 7: ControlSession (core)

**Files:**
- Create: `android/core/src/main/kotlin/aria/monitor/core/ControlSession.kt`
- Modify: `android/core/src/main/kotlin/aria/monitor/core/Transport.kt` (+ `ControlTransport`)
- Test: `android/core/src/test/kotlin/aria/monitor/core/ControlSessionTest.kt`

**Interfaces:**
- Produces: `interface ControlTransport { fun open(pairing: Pairing, token: String, listener: SocketListener): MonitorSocket }`; `enum class ControlLink { Idle, Connecting, Online, Offline, ListenOnly, Denied }`; `data class ControlState(link: ControlLink, role: RemoteRole?, show: ShowState?, transport: TransportState?, queue: List<QueueItem>, mixer: MixerState?, positionMs: Long?, remainingMs: Long?, lufs: Double?, rejectedSignal: Long = 0)`; `class ControlSession(scope: CoroutineScope, authenticator: Authenticator, transport: ControlTransport, store: SettingsStore, previewSettings: suspend () -> PreviewSettings)` с `val state: StateFlow<ControlState>`, `fun start(pairing: Pairing?)`, `fun stop()`, `fun send(command: RemoteCommand): Boolean`.
- Поведение: start → authenticate; Denied → состояние Denied, цикл не крутится; Offline-ошибка auth → Offline + реконнект по LinkPolicy; Ok(role != Control) → `store.savePairingRole(role)`, состояние ListenOnly, сокет не открывается; Ok(Control) → savePairingRole(Control), открыть `/ws`-транспорт. На onOpen: Online, delay сброшен, snapshot применения → после первого Snapshot отправить `SetPreviewGain`/`SetPreviewMuted` из `previewSettings()`. Кадры: Snapshot/Delta обновляют частицы; Position/Lufs — поля; Ack — снять pending; Rejected — `rejectedSignal++`. `send`: сокет закрыт → false без инкремента seq (паритет с вебом); иначе seq++ (старт 1), encode(clientId, seq, cmd), transport.send, pending пометить. clientId — `"pult-"` + 6 случайных [a-z0-9] на конструктор сессии. onClosed(unauthorized=true) → переавторизация со сбросом задержки; обычный close/failure → реконнект с бэкоффом (переавторизация перед каждым connect, как веб). stop() → закрыть сокет, джобы отменить, состояние Idle (частицы сохранить).

- [ ] **Step 1: Failing tests**

Фейки по образцу тестов `Session` в core (fake transport с захватом listener и отправленного; fake authenticator с очередью результатов). Кейсы: listen-роль → ListenOnly и transport.open не вызван, роль сохранена; control → open вызван с токеном; snapshot применён + preview push из провайдера; delta transport меняет состояние; position молчит после Online → link остаётся Online (Review Focus #2); send offline → false и seq не потрачен; rejected → rejectedSignal вырос, transport-состояние без изменений (Review Focus #3); close → повторная авторизация и reconnect; denied auth → Denied без reconnect.

- [ ] **Step 2: Run (fail); Step 3: Implement**

Serial-скоуп как `Session.control` (`CoroutineScope(scope + SupervisorJob + serial)` — тот же хелпер, что у Session, если доступен package-private; иначе свой такой же). Все мутации state на control-потоке.

- [ ] **Step 4: Run**

Run: `:core:test --tests "aria.monitor.core.ControlSessionTest"`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add android/core/src/main/kotlin/aria/monitor/core/ControlSession.kt android/core/src/main/kotlin/aria/monitor/core/Transport.kt android/core/src/test/kotlin/aria/monitor/core/ControlSessionTest.kt
git commit -m "feat(monitor): ControlSession — auth по роли, реконнект, seq/ack, применение кадров" -m "ListenOnly при роли слушателя; preview-настройки пушатся после snapshot; offline-send = no-op как у веба."
```

---

### Task 8: Транспорт, проводка сессии, ViewModel-каркас

**Files:**
- Create: `android/app/src/main/kotlin/aria/monitor/app/OkHttpControlTransport.kt`
- Create: `android/app/src/main/kotlin/aria/monitor/app/ui/ControlViewModel.kt`
- Modify: `android/app/src/main/kotlin/aria/monitor/app/AppStores.kt` (+ `control(context)`)
- Modify: `android/app/src/main/kotlin/aria/monitor/app/ui/AppFlowViewModel.kt` (+ `onPairingChanged`)
- Modify: `android/app/src/main/kotlin/aria/monitor/app/MainActivity.kt` (фабрика ControlViewModel)
- Test: `android/app/src/test/kotlin/aria/monitor/app/ui/AppFlowViewModelTest.kt`, `ControlViewModelTest.kt` (новый)

**Interfaces:**
- Produces: `OkHttpControlTransport(client: OkHttpClient) : ControlTransport` — URL `pairing.url("ws")` + query token, клиент через существующий `forMonitorSocket`, `Bridge` зеркально `OkHttpTransport` (onFailure → unauthorized при 401).
- `AppStores.control(context): ControlSession` — synchronized lazy, как `sessions(...)`: `ControlSession(AppStores.scope, HttpAuthenticator(client, ActiveHost()), OkHttpControlTransport(client), settings(context)) { settings.loadPreviewSettings() }`, где client — свой `OkHttpClient()`.
- `AppFlowViewModel(..., onPairingChanged: (Pairing?) -> Unit = {})` — вызовы: `paired()` → `onPairingChanged(pairing)` после `savePairing`; `forgetHost()` → `onPairingChanged(null)`; `afterOnboarding()` при не-null паре → `onPairingChanged(pair)` (рядом с `arm(null)`). MainActivity передаёт `{ p -> AppStores.control(applicationContext).start(p) }`.
- `ControlViewModel(session: ControlSession, store: SettingsStore, scope: CoroutineScope)` — по образцу `MonitorViewModel` (конструктор принимает готовые зависимости, фабрика в MainActivity): `val state: StateFlow<ControlUiState>`, где `data class ControlUiState(val control: ControlState, val effectiveRole: RemoteRole?)`; effectiveRole = живая роль сессии ?: сохранённая (`loadPairingRole()` в init, обновление при смене живой); `fun send(command: RemoteCommand): Boolean = session.send(command)`; `fun savePreview(settings: PreviewSettings)` — persist + send `SetPreviewGain(pctToGainDb(gainPct))` и `SetPreviewMuted(muted)`.
- Review Focus #4 тест: живая ListenOnly поверх сохранённой Control → effectiveRole Listen; start с сохранённой Control до первого auth → effectiveRole Control.

- [ ] **Step 1: Failing tests**

`AppFlowViewModelTest`: paired → callback с парой; forget → callback null (существующие тесты дополнить, конструктор с дефолтом старые вызовы не ломает). `ControlViewModelTest` с фейковой сессией не нужен — сессия класс; тестировать через настоящий `ControlSession` с фейковыми authenticator/transport (как Task 7) + фейковый `SettingsStore` из core-тестов переиспользовать нельзя (другой модуль) — минимальный fake в тесте app. Кейсы: effectiveRole из сохранённой; живая роль перекрывает; savePreview пишет store и шлёт две команды (транспорт захвачен).

- [ ] **Step 2: Run (fail); Step 3: Implement**

По интерфейсам выше. `MainActivity`: второй `by viewModels` для ControlViewModel рядом с monitor.

- [ ] **Step 4: Run**

Run: `:app:testDebugUnitTest`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add android/app/src/main/kotlin/aria/monitor/app/OkHttpControlTransport.kt android/app/src/main/kotlin/aria/monitor/app/ui/ControlViewModel.kt android/app/src/main/kotlin/aria/monitor/app/AppStores.kt android/app/src/main/kotlin/aria/monitor/app/ui/AppFlowViewModel.kt android/app/src/main/kotlin/aria/monitor/app/MainActivity.kt android/app/src/test
git commit -m "feat(monitor): проводка ControlSession в приложение и ControlViewModel" -m "Пара приходит в сессию из AppFlow (paired/forget/onboarding), effectiveRole: живая перекрывает сохранённую."
```

---

### Task 9: Две вкладки, оболочка «Управления», подвкладка «Сейчас»

**Files:**
- Modify: `android/app/src/main/kotlin/aria/monitor/app/MainActivity.kt` (AppRoot: переключатель, таб-стейт)
- Create: `android/app/src/main/kotlin/aria/monitor/app/ui/ControlScreen.kt`
- Create: `android/app/src/main/kotlin/aria/monitor/app/ui/ControlNow.kt`
- Modify: `android/app/src/main/kotlin/aria/monitor/app/ui/PairingScreen.kt` (текст scan_foreign при reject)
- Modify: `android/app/src/main/res/values/strings.xml`
- Test: `android/app/src/test/kotlin/aria/monitor/app/ui/ControlViewModelTest.kt` (дополнение: seek/BPM-логика вынести в чистые функции там)

**Interfaces:**
- Consumes: Task 8 (`ControlUiState`, `send`). Produces: `ControlScreen(viewModel: ControlViewModel)` — подвкладки сейчас/queue/sound/projects/script (в этом таске queue/sound/projects/script — заглушки пустых экранов с именами; наполняют Tasks 10–12), чип соединения, закреплённый PANIC с диалогом подтверждения, disabled при `transport.status == "Panicked"`, haptic на отправках (через `LocalHapticFeedback`; rejected — наблюдать `rejectedSignal` → Toast-подсказка «команда отклонена» + TextHandleMove haptic).
- AppRoot: tab state `rememberSaveable` (Мониторинг по умолчанию); переключатель виден только при `effectiveRole == Control`; если роль ушла в Listen при открытой «Управлении» — `LaunchedEffect` возвращает на «Мониторинг»; `StoppedDialog` показывается только когда выбрана вкладка «Мониторинг». Эффект «не гасить экран» (`KeepScreenOn` из мониторного экрана) поднимается на уровень AppRoot, чтобы действовал на обеих вкладках одинаково.
- «Сейчас» (чистые функции для тестов — в `ControlNow.kt`): `trackWindowMs(current: DeckContent?): Long?` = (cueOut ?: duration) − cueIn в мс; `seekPositionMs(current, ratio: Float): Long?` = cueInMs + ratio·window (clamp 0..1); `bpmGridFor(trackId, transport, digest): BeatGridDto?` (current → next → digest). UI: статус текстом + LOCKED бейдж, трек marquee, «далее», seekbar (тап → сразу `SeekTo`, drag — превью локально, отправка на отпускании), прошло/осталось (`formatClockMs`), часы шоу, поле BPM (локальный текст, снапшоты его не перетирают, пока поле редактируется; валидация 20..300, округление 0.1, пустое → `SetTrackGrid(trackId, null)`, при значении → grid с сохранёнными beatsPerBar/firstBeatMs, дефолт 4/0), селект endAction, пять кнопок транспорта ≥56dp (`StageButton`-стиль, тексты/глифы PLAY/PAUSE/STOP/NEXT/REPLAY), иконки-символы как веб.
- Строки: все тексты подвкладки «Сейчас» + названия вкладок/подвкладок + chip-статусы + panic-диалог; `scan_foreign` → «Это не QR-код ARIA. Покажите QR монитора или пульта с компьютера.»

- [ ] **Step 1: Failing tests (чистые функции)**

`trackWindowMs` с cueOut и без; `seekPositionMs` clamp по краям; `bpmGridFor` приоритет current>next>digest; пустой BPM → SetTrackGrid(null) логика — на уровне функции `bpmCommand(trackId, text, grid): RemoteCommand?` (null при невалидном числе вне диапазона — как веб: молча откатить).

- [ ] **Step 2: Run (fail); Step 3: Implement**

AppRoot-переключатель; ControlScreen-каркас; ControlNow полностью. Остальные подвкладки — пустые `Text` с заголовками (заполнятся следующими тасками, навигация уже работает).

- [ ] **Step 4: Run**

Run: `:app:testDebugUnitTest` + `:app:lintDebug`
Expected: PASS, lint чист.

- [ ] **Step 5: Commit**

```bash
git add android/app/src/main/kotlin/aria/monitor/app/MainActivity.kt android/app/src/main/kotlin/aria/monitor/app/ui/ControlScreen.kt android/app/src/main/kotlin/aria/monitor/app/ui/ControlNow.kt android/app/src/main/kotlin/aria/monitor/app/ui/PairingScreen.kt android/app/src/main/res/values/strings.xml android/app/src/test
git commit -m "feat(monitor): вкладки «Мониторинг»/«Управление», подвкладка «Сейчас» с транспортом и PANIC" -m "StoppedDialog только над «Мониторингом»; PANIC закреплён снизу «Управления»."
```

---

### Task 10: Подвкладки «Очередь» и «Звук»

**Files:**
- Create: `android/app/src/main/kotlin/aria/monitor/app/ui/ControlQueue.kt`
- Create: `android/app/src/main/kotlin/aria/monitor/app/ui/ControlSound.kt`
- Modify: `android/app/src/main/kotlin/aria/monitor/app/ui/ControlScreen.kt` (подключить вместо заглушек)
- Modify: `android/app/src/main/res/values/strings.xml`
- Test: `android/app/src/test/kotlin/aria/monitor/app/ui/ControlViewModelTest.kt` (дополнение)

**Interfaces:**
- «Очередь»: список items (имя marquee, цветная полоса `item.color`, подсветка играющего правилом веба: entryId равен current.entryId, иначе trackId), кнопки ↑/↓/`RemoveFromQueue(index)`, «Очистить» с диалогом → `ClearQueue`, пусто → «пусто». Чистая функция `isQueuePlaying(item, current): Boolean` — тест.
- «Звук»: мастер-слайдер 0..125 (%-отображение через `gainDbToPct`, ввод через `pctToGainDb`; при muted движение слайдера сначала шлёт `SetMuted(false)` — как веб), MUTE (`SetMuted(!muted)`), LUFS: значение `momentary` clamp ≤ 0, `toFixed(1)`-аналог через `formatDb`-стиль core, «hot» при > −18, полоса floor −60; null → «—». Предпрослушка: слайдер + MUTE → `ControlViewModel.savePreview(...)`. Чистые функции `lufsDisplay(value: Double?): Pair<String, Float>` (текст, доля полосы 0..1) — тест.

- [ ] **Step 1: Failing tests** (`isQueuePlaying`, `lufsDisplay` кейсы: null, −70, −60, −18, −10, +3 clamp)

- [ ] **Step 2: Run (fail); Step 3: Implement; Step 4: Run**

Run: `:app:testDebugUnitTest` + `:app:lintDebug` — PASS.

- [ ] **Step 5: Commit**

```bash
git add android/app/src/main/kotlin/aria/monitor/app/ui/ControlQueue.kt android/app/src/main/kotlin/aria/monitor/app/ui/ControlSound.kt android/app/src/main/kotlin/aria/monitor/app/ui/ControlScreen.kt android/app/src/main/res/values/strings.xml android/app/src/test
git commit -m "feat(monitor): подвкладки «Очередь» и «Звук» (мастер/LUFS/предпрослушка)" -m "Слайдер мастера в процентах с конверсиями веба; preview персистится и пушится при reconnect."
```

---

### Task 11: Подвкладка «Проекты» с редактором переопределений

**Files:**
- Create: `android/app/src/main/kotlin/aria/monitor/app/ui/ControlProjects.kt`
- Modify: `android/app/src/main/kotlin/aria/monitor/app/ui/ControlScreen.kt`
- Modify: `android/app/src/main/res/values/strings.xml`
- Test: `android/app/src/test/kotlin/aria/monitor/app/ui/OverridesDraftTest.kt` (новый, рядом)

**Interfaces:**
- Чистая модель формы: `data class OverridesDraft(name: String, gainText: String, cueInText: String, cueOutText: String, endAction: String)` + `fun overridesDraftFrom(entry: ProjectEntry): OverridesDraft` (из DTO; cue — мс строкой, как веб показывает мс; пустые при null) и `fun draftToOverrides(draft: OverridesDraft, existing: ProjectOverrides?): ProjectOverrides?`. Семантика: поля формы берутся из draft (пустые → null), поля вне формы (color, note, fadeIn, fadeOut, markers, backingTrackId) — из existing; если итог целиком null → null (сброс через команду без overrides). Черновик живёт в `remember(entry.id)` composable — пересоздаётся только при смене открытого редактора; снапшот-дельты черновик не трогают (Review Focus #1 тест: `draftToOverrides` на снапшоте, затем дельта с другим gain → draft остаётся прежним, `overridesDraftFrom` при повторном открытии берёт новый).
- UI по дизайну: аккордеон (открыт максимум один проект — `rememberSaveable` id), шапка (имя, бейдж «АКТИВНЫЙ», «активировать» → SetActiveProject, rename/delete инлайн с подтверждением), тело: строки вхождений (Track: имя из digest или «(повисшее упоминание)», override-имя через «→», кнопки ▶ JumpTo / ↑↓ MoveEntry / ⚙ редактор / × RemoveEntry; Note: текст, ↑↓/×), форма overrides (name, gain, cue in/out мс, endAction-селект с пустым «как есть»; «Применить» → SetEntryOverrides(entryId, draftToOverrides(...)), «Сброс» → SetEntryOverrides(entryId, null), «Отмена»), добавление вхождения (выбор из trackDigest + кнопка → AddEntry), «+ новый проект» + форма (CreateProject).

- [ ] **Step 1: Failing tests**

`overridesDraftFrom` на entry с overrides (все поля, маркеры/фейды не в форме, но в draftToOverrides сохраняются из existing); `draftToOverrides` пустая форма + existing null → null; пустая форма + existing с markers → overrides только с markers/backing (не сброс!); заполнен gain → gainDb; cue-текст «1500» → cueInMs 1500.

- [ ] **Step 2: Run (fail); Step 3: Implement; Step 4: Run**

Run: `:app:testDebugUnitTest` + `:app:lintDebug` — PASS.

- [ ] **Step 5: Commit**

```bash
git add android/app/src/main/kotlin/aria/monitor/app/ui/ControlProjects.kt android/app/src/main/kotlin/aria/monitor/app/ui/ControlScreen.kt android/app/src/main/res/values/strings.xml android/app/src/test/kotlin/aria/monitor/app/ui/OverridesDraftTest.kt
git commit -m "feat(monitor): подвкладка «Проекты» с редактором переопределений" -m "Несохранённые поля (маркеры, фейды, цвет, заметка, подложка) сохраняются при Apply; audio хост-кодек не принимает — известное ограничение."
```

---

### Task 12: Подвкладка «Сценарий»

**Files:**
- Create: `android/app/src/main/kotlin/aria/monitor/app/ui/ControlScript.kt`
- Modify: `android/app/src/main/kotlin/aria/monitor/app/ui/ControlScreen.kt`
- Modify: `android/app/src/main/res/values/strings.xml`
- Test: `android/app/src/test/kotlin/aria/monitor/app/ui/ScriptFollowTest.kt` (новый)

**Interfaces:**
- Чистые функции: `fun followIndex(lines: List<ScriptLine>, elapsedMs: Long?): Int` (последняя строка с atElapsedMs ≤ elapsed, иначе −1 — зеркало `ScriptFollow.CurrentLine`); `data class ScriptLineDraft(timeText: String, text: String, trackId: String?)`; `fun scriptLineCommand(scriptId: String, lineId: String?, draft: ScriptLineDraft): RemoteCommand?` — `lineId == null` → `AddScriptLine`, иначе `UpdateScriptLine`; mentions = trackId?.let { listOf(it) } ?: emptyList() (паритет веба: 0/1); null при невалидном времени (`parseClockInputMs` вернул null). Тест Review Focus #1: draft строки не меняется от приходящих дельт (draft строится один раз при открытии редактора — тот же паттерн remember, что в Task 11).
- UI: вкладки сценариев (выбранный — rememberSaveable id; после CreateScript выбирается новый: запомнить известные id до отправки, первый неизвестный в следующем снапшоте — активный, как `pendingNewScriptIds` веба); строка управления сценарием (+ строка / переименование / удаление с подтверждением; пустой список → «+ сценарий»); список строк `LazyColumn` (время `formatClockMs(atElapsedMs)`, текст, чипы Mention: имя из digest или «повисшее»; тап: 1 mention → PlayTrack, >1 → диалог-меню выбора (повисшие disabled), 0 → ничего; ✎ редактор); follow-подсветка + `animateScrollToItem` при смене индекса, пока редактор не открыт; редактор строки: время текст (валидация через `parseClockInputMs`, невалидное → не отправлять), текст, селект трека («— без трека —» + digest), OK/Отмена, удаление двухшаговое (✕ → ?) только в редакторе существующей строки.

- [ ] **Step 1: Failing tests**

`followIndex`: пустой список, elapsed раньше первой, между строками, после последней, null elapsed; `draftToCommand`: mentions 0/1, atMs из парсера.

- [ ] **Step 2: Run (fail); Step 3: Implement; Step 4: Run**

Run: `:app:testDebugUnitTest` + `:app:lintDebug` — PASS.

- [ ] **Step 5: Commit**

```bash
git add android/app/src/main/kotlin/aria/monitor/app/ui/ControlScript.kt android/app/src/main/kotlin/aria/monitor/app/ui/ControlScreen.kt android/app/src/main/res/values/strings.xml android/app/src/test/kotlin/aria/monitor/app/ui/ScriptFollowTest.kt
git commit -m "feat(monitor): подвкладка «Сценарий» с follow-подсветкой и редактором строк" -m "Тап по строке исполняет Mention; редактор хранит одно упоминание как веб."
```

---

### Task 13: Полная проверка и приёмка

**Files:**
- (код не меняется; правки только если проверка нашла дефект — отдельным коммитом с тестом)

- [ ] **Step 1: Android полный контур**

Run: `. scripts/android-env.sh && cd android && ./gradlew :core:test :app:testDebugUnitTest :app:lintDebug`
Expected: PASS, ноль предупреждений. Плюс `sh scripts/test-js.sh` из корня — PASS (мониторный веб-паритет не тронут).

- [ ] **Step 2: Хост-контур**

Run: `dotnet build` (0 предупреждений) и `dotnet test` весь солюшен.
Expected: PASS (при флаке loopback/remote — перезапуск по AGENTS.md, продукт не меняется в этом плане кроме тестов).

- [ ] **Step 3: Приёмка на устройстве (чек-лист, отметить в PR/коммите)**

Пара по control-QR → видна вкладка «Управление»; пара слушателя → вкладки нет. Транспорт: задержка отклика, seek кликом и drag'ом, BPM правка и очистка. PANIC с каждой подвкладки, после Panicked кнопка disabled. Очередь: перестановка, удаление, очистка. Звук: мастер/mute/LUFS на слух, preview gain/mute. Проекты: jump, move, add, overrides на вхождении с маркерами (соединение живо, маркеры на месте в десктопе). Сценарий: follow идёт по часам шоу, тап по строке играет трек. Монитор тем же аппаратом при активной работе пульта не проседает. Рестарт хоста и блокировка экрана → переподключение без перезапуска приложения. Намеренная остановка монитора → «Управление» доступно, диалог только на «Мониторинге».

- [ ] **Step 4: Commit (если были правки) / финальный коммит документации**

Обновить `android/README.md` коротким разделом про вкладку «Управление» (пара пульта, две вкладки) и создать ADR в `docs/adr/` (следующий свободный номер): нативный control-канал вместо WebView, отдельная сессия вместо расширения мониторной, одна пара с гейтом по роли — в том же коммите, что и возможные правки Step 1–2.

```bash
git add android/README.md docs/adr
git commit -m "docs(monitor): вкладка «Управление» в README и ADR" -m "Пара пульта открывает вкладку; слушатель её не видит; команды — паритет с веб-консолью."
```
