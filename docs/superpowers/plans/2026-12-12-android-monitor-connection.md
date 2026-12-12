# Android Monitor Connection Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Дать Android-клиенту мониторинга отвязку от хоста, устойчивость соединения и гарантированную минимальную задержку без дрейфа у каждого клиента.

**Architecture:** Точечные правки существующего контура: core (`Session`: forget, сетевое восстановление, пробы по lock-состоянию, сброс часов при переоткрытии, честная отправка), app (остановка сервиса, кнопка в UI, NetworkCallback, keepalive сокета), engine (измеренная выходная задержка). Протокол, алгоритм `ClockSync` и хост `.NET` не меняются.

**Tech Stack:** Kotlin/JVM (`android/core`), Android (Compose, OkHttp — `android/app`), C++17/Oboe (`android/engine`), JUnit 5 + kotlinx-coroutines-test, GoogleTest (host).

**Spec:** `docs/superpowers/specs/2026-12-12-android-monitor-connection-design.md`

## Global Constraints

- Без комментариев в коде (правило репозитория, включая Kotlin/C++); контракты — именами и тестами.
- 0 предупреждений: `:app` — `allWarningsAsErrors`; ядро, движок и тесты — без новых предупреждений.
- Паритет с вебом не ломать: алгоритм `ClockSync`, порог lock 40 мс и формат stats JSON не меняются.
- Первый запуск Gradle — через `. scripts/android-env.sh` (JDK 21), зависимости качаются один раз, дальше `--offline`.
- Нативные хост-тесты движка собирать только в каталог с `bin/` в пути (`android/engine/bin/host`), иначе песочница убивает бинарники (SIGKILL).
- Реализация — отдельной веткой от `main`, коммит на задачу, в конце — полный прогон (см. Task 8).

## Review Focus

- **Случайная отвязка посреди шоу.** Тап «Отключить хост» не должен срабатывать без подтверждения; пара стирается до остановки сервиса, гонка «stop раньше forget» не должна воскрешать соединение. Тест — Task 7 (диалог подтверждения) + Task 1.
- **Шторм сетевых событий.** Wi-Fi flapping / валидация сети не должны рвать соединение чаще раза в секунду и уводить в петлю переподключений. Тест — Task 4 (debounce 1000 мс).
- **Отказ отправки на свежем сокете.** `send == false` у только что открытого соединения не должен давать плотную петлю без backoff. Тест — Task 2 (переподключение идёт через существующий backoff-путь).
- **Сеть никогда не фиксируется (minDelay ≥ 40 мс).** Быстрые пробы остаются навсегда — трафик ок, но клиент обязан продолжать играть по best-fit и честно показывать «Синхронизация…», а не молчать. Тесты — Task 3.
- **Переоткрытие сокета каждые несколько секунд (flap).** Сброс часов при каждом `opened()` не должен голодать правилами: план появляется после первой же пробы (~250 мс). Тест — Task 3.
- **OkHttp ping против .NET-хаба.** Если `MonitorHub` не отвечает на ping-фреймы, OkHttp убьёт живое соединение через ~20 с. Проверка — Task 7, шаг с интеграционной прогулкой против реального хаба; при отрицательном результате `pingInterval` возвращается в 0 с записью причины в этом плане.

---

### Task 1: Core — `forgetHost()` и закрытие старого сокета при смене пары

**Files:**
- Modify: `android/core/src/main/kotlin/aria/monitor/core/Session.kt`
- Test: `android/core/src/test/kotlin/aria/monitor/core/SessionTest.kt`, фейки — `SessionFakes.kt` (при необходимости)

**Interfaces:**
- Produces: `Session.forgetHost()` — на контрольном потоке: `halt()`, `store.savePairing(null)`, `pairing = null`, состояние `needsPairing = true`, `link = Offline`. Публичная сигнатура как у прочих команд (`setTrim` и т.д.): fire-and-forget через `onControl`.

- [ ] **Step 1: Write the failing tests**

```kotlin
@Test
fun forgetHostClosesSocketAndClearsPairing() = runTest {
    rig.session.forgetHost()
    advanceUntilIdle()
    assertTrue(rig.socket.closed)
    assertNull(rig.store.savedPairing)
    assertTrue(rig.session.state.value.needsPairing)
    assertEquals(LinkState.Offline, rig.session.state.value.link)
}

@Test
fun startWithNewPairingClosesPreviousSocketFirst() = runTest {
    val first = rig.socket
    rig.session.start(OTHER_PAIRING)
    advanceUntilIdle()
    assertTrue(first.closed)
}
```

- [ ] **Step 2: Run to verify they fail**

Run: `. scripts/android-env.sh && cd android && ./gradlew :core:test --tests "*SessionTest.forgetHostClosesSocketAndClearsPairing*" --offline`
Expected: FAIL — `forgetHost` не существует / пара не очищена.

- [ ] **Step 3: Implement `forgetHost()` in `Session.kt`**

После `stop()`: `fun forgetHost() { onControl { pairing = null; store.savePairing(null); halt(); mutableState.update { it.copy(needsPairing = true) } } }`. Порядок важен: сначала очистить пару, потом `halt()`.

- [ ] **Step 4: Run tests**

Run: `./gradlew :core:test --tests "*SessionTest*" --offline`
Expected: PASS (оба новых + все существующие).

- [ ] **Step 5: Commit**

```bash
git add android/core/src/main/kotlin/aria/monitor/core/Session.kt android/core/src/test/kotlin/aria/monitor/core/SessionTest.kt
git commit -m "feat(monitor): forgetHost отвязывает клиента от хоста"
```

### Task 2: Core — отказ отправки в сокет означает обрыв

**Files:**
- Modify: `android/core/src/main/kotlin/aria/monitor/core/Transport.kt` (`MonitorSocket.send(text): Boolean`), `Session.kt` (`send`)
- Modify (все реализации): `android/app/src/main/kotlin/aria/monitor/app/OkHttpTransport.kt`, тестовые фейки (`FakeTransport.kt`, `SessionFakes.kt`, `ShowRig.kt`)
- Test: `android/core/src/test/kotlin/aria/monitor/core/SessionTest.kt`

**Interfaces:**
- Consumes: `connectionLost()` из существующего кода.
- Produces: `MonitorSocket.send(text: String): Boolean` — true = принято транспортом.

- [ ] **Step 1: Write the failing test**

```kotlin
@Test
fun failedSendDropsConnectionAndReconnects() = runTest {
    rig.socket.sendAccepted = false
    advanceTimeBy(1_000)
    assertEquals(LinkState.Offline, rig.session.state.value.link)
    // после backoff появляется новая попытка аутентификации/подключения
    advanceUntilIdle()
    assertTrue(rig.transport.openCount > rig.openCountAtStart)
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `./gradlew :core:test --tests "*SessionTest.failedSendDropsConnectionAndReconnects*" --offline`
Expected: FAIL — линк остаётся Syncing/Locked, новых подключений нет.

- [ ] **Step 3: Implement**

В `Session.send`: `if (connected && socket?.send(...) == false) connectionLost()`. В `OkHttpTransport` вернуть `webSocket.send(text)`. В фейках — флаг `sendAccepted` (по умолчанию true) и возврат флага.

- [ ] **Step 4: Run tests**

Run: `./gradlew :core:test --offline`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add android/core android/app/src/main/kotlin/aria/monitor/app/OkHttpTransport.kt
git commit -m "fix(monitor): неотправленное сообщение рвёт соединение"
```

### Task 3: Core — быстрые пробы до фиксации + сброс часов при переоткрытии

**Files:**
- Modify: `android/core/src/main/kotlin/aria/monitor/core/Session.kt` (`ping()`, `opened()`; удалить `FAST_PING_WINDOW_MS`)
- Test: `android/core/src/test/kotlin/aria/monitor/core/SessionTest.kt` (заменить `pingEvery250msFor5sThenEverySecond`)

**Interfaces:**
- Produces: период ping = 250 мс пока `!clockSync.locked`, 1000 мс после фиксации. `opened()` ставит `clockSync = ClockSync()` до отправки `Hello`.

- [ ] **Step 1: Write the failing tests**

```kotlin
@Test
fun notLockedKeepsFastPingPastFiveSeconds() = runTest {
    rig.transport.pongRttMs = 45.0 // хост в 45 мс по RTT: minDelay >= 40, фиксации нет никогда
    advanceTimeBy(8_000)
    val pings = rig.socket.sent("ping").map { it.atMs - openedAt }
    assertEquals((0..32).map { it * 250.0 }, pings) // шаг 250 мс и после 5 с
    assertEquals(LinkState.Syncing, rig.session.state.value.link)
}

@Test
fun reopenResetsClockUntilFirstPong() = runTest {
    rig.transport.pongRttMs = null // ответы на ping генерируются вручную ниже
    advanceTimeBy(2_100) // сокет мёртв (stale), идёт переподключение
    advanceUntilIdle()
    assertNull(rig.session.hostNowUs()) // часы сброшены при открытии, пробы ещё не было
    val ping = rig.socket.sent("ping").last()
    rig.socket.text(pongJson(ping.number("t0"), hostUsAtLocal(ping.atMs)))
    assertNotNull(rig.session.hostNowUs())
}
```

Сетку проб сверить с фейками (`pongRttMs` — измеряемая задержка пробы в `FakeTransport`); главное — шаг остаётся 250 мс после 5 с при отсутствии фиксации, а после переоткрытия `hostNowUs()` пуст до первой пробы. Существующий `reopenAfterOutageLongerThanTheClockWindowReportsSyncingUntilTheFirstPong` должен остаться зелёным без правок смысла.

- [ ] **Step 2: Run to verify they fail**

Run: `./gradlew :core:test --tests "*SessionTest.notLockedKeepsFastPingPastFiveSeconds*" --offline`
Expected: FAIL — после 5 с шаг становится 1000 мс.

- [ ] **Step 3: Implement**

`ping()`: `delay(if (clockSync.locked) SLOW_PING_MS else FAST_PING_MS)`. В `opened()` перед `send(Hello)` добавить `clockSync = ClockSync()`. Удалить `FAST_PING_WINDOW_MS` и поле `connectedAtMs`, если оно больше нигде не нужно (grep перед удалением).

- [ ] **Step 4: Run tests**

Run: `./gradlew :core:test --offline`
Expected: PASS; существующие тесты на фиксацию/переподключение зелёны (при необходимости поправить ожидания в `reopenAfterOutageLongerThanTheClockWindow...` и `reconnectWithin10sKeepsPlaying`).

- [ ] **Step 5: Commit**

```bash
git add android/core/src/main/kotlin/aria/monitor/core/Session.kt android/core/src/test/kotlin/aria/monitor/core/SessionTest.kt
git commit -m "fix(monitor): пробы до фиксации каждые 250 мс, часы сбрасываются при переоткрытии"
```

### Task 4: Core — `networkRestored()`: немедленное переподключение

**Files:**
- Modify: `android/core/src/main/kotlin/aria/monitor/core/Session.kt`
- Test: `android/core/src/test/kotlin/aria/monitor/core/SessionTest.kt`

**Interfaces:**
- Produces: `Session.networkRestored()`. Семантика: на контрольном потоке, если `pairing != null`, не `kicked`, не `needsPairing` и прошло ≥1000 мс с прошлого вызова: `reconnectDelayMs = RECONNECT_MIN_MS`, `authJob?.cancel()`, `dropSocket()`, `authenticate(afterBackoff = false, ::connect)`.

- [ ] **Step 1: Write the failing tests**

```kotlin
@Test
fun networkRestoredReconnectsImmediatelyWithoutBackoff() = runTest {
    rig.transport.pongRttMs = null
    advanceTimeBy(2_000) // сокет объявлен мёртвым, идёт backoff
    val opensAt = rig.transport.openCount
    rig.session.networkRestored()
    advanceUntilIdle()
    assertTrue(rig.transport.openCount > opensAt)
}

@Test
fun repeatedNetworkRestoredWithinOneSecondIsIgnored() = runTest {
    rig.session.networkRestored()
    advanceTimeBy(500)
    val opensAt = rig.transport.openCount
    rig.session.networkRestored()
    advanceUntilIdle()
    assertEquals(opensAt, rig.transport.openCount)
}

@Test
fun networkRestoredDoesNothingAfterKick() = runTest {
    rig.socket.text("""{"type":"kicked"}""")
    advanceUntilIdle()
    val opensAt = rig.transport.openCount
    rig.session.networkRestored()
    advanceUntilIdle()
    assertEquals(opensAt, rig.transport.openCount)
}
```

- [ ] **Step 2: Run to verify they fail**

Run: `./gradlew :core:test --tests "*SessionTest.networkRestoredReconnectsImmediatelyWithoutBackoff*" --offline`
Expected: FAIL — метода нет.

- [ ] **Step 3: Implement `networkRestored()`** как в Interfaces; поле `lastNetworkRestoreAtMs` инициализировать так, чтобы первый вызов всегда проходил (например, `-1e18`).

- [ ] **Step 4: Run tests**

Run: `./gradlew :core:test --offline`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add android/core/src/main/kotlin/aria/monitor/core/Session.kt android/core/src/test/kotlin/aria/monitor/core/SessionTest.kt
git commit -m "feat(monitor): сеть вернулась — переподключение сразу, без backoff"
```

### Task 5: Core — выходная задержка движка в статистике

**Files:**
- Modify: `android/core/src/main/kotlin/aria/monitor/core/AudioEngine.kt` (дефолт `fun outputLatencyMs(): Double = 0.0`), `Session.kt` (`sendStats`)
- Test: `SessionFakes.kt` (`FakeEngine` с полем `var latencyMs`), `SessionTest.kt`

**Interfaces:**
- Produces: `AudioEngine.outputLatencyMs(): Double`. Consumes (Task 6): движок переопределяет метод.

- [ ] **Step 1: Write the failing test**

```kotlin
@Test
fun statsCarryEngineOutputLatency() = runTest {
    rig.engine.latencyMs = 21.5
    advanceTimeBy(2_000)
    val stats = rig.socket.sent("stats").last()
    assertEquals(21.5, stats.number("outputLatencyMs"))
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `./gradlew :core:test --tests "*SessionTest.statsCarryEngineOutputLatency*" --offline`
Expected: FAIL — приходит 0.0.

- [ ] **Step 3: Implement**

В интерфейсе — метод с дефолтом 0.0; в `sendStats` заменить хардкод `outputLatencyMs = 0.0` на `engine.outputLatencyMs()`. В `FakeEngine` — `var latencyMs = 0.0` + override.

- [ ] **Step 4: Run tests**

Run: `./gradlew :core:test --offline`
Expected: PASS; прочие реализации `AudioEngine` в тестах не ломаются (дефолт интерфейса).

- [ ] **Step 5: Commit**

```bash
git add android/core/src/main/kotlin/aria/monitor/core/AudioEngine.kt android/core/src/main/kotlin/aria/monitor/core/Session.kt android/core/src/test/kotlin/aria/monitor/core/SessionFakes.kt android/core/src/test/kotlin/aria/monitor/core/SessionTest.kt
git commit -m "feat(monitor): stats несут измеренную выходную задержку движка"
```

### Task 6: Engine — измеренная выходная задержка (C++ + JNI)

**Files:**
- Create: `android/engine/src/latency.h`
- Modify: `android/engine/src/oboe_output.h`, `android/engine/src/oboe_output.cpp`, `android/engine/src/main/kotlin/aria/monitor/engine/OboeAudioEngine.kt`
- Test: `android/engine/tests/latency_test.cpp` (+ регистрация в `android/engine/CMakeLists.txt`, блок `ARIA_HOST_TESTS`)

**Interfaces:**
- Produces: `aria::outputLatencyMs(int64_t writtenFrame, int64_t presentedFrame, int32_t sampleRate): double` (header-only, namespace `aria`). Consumes Task 5: `OboeAudioEngine.outputLatencyMs()`.

- [ ] **Step 1: Write the failing host test**

```cpp
TEST(Latency, DifferenceConvertsToMs) {
    EXPECT_DOUBLE_EQ(aria::outputLatencyMs(4800, 0, 48000), 100.0);
    EXPECT_DOUBLE_EQ(aria::outputLatencyMs(4800, 4800, 48000), 0.0);
}
TEST(Latency, NegativeDifferenceClampsToZero) {
    EXPECT_DOUBLE_EQ(aria::outputLatencyMs(100, 4800, 48000), 0.0);
}
TEST(Latency, ZeroRateIsZero) {
    EXPECT_DOUBLE_EQ(aria::outputLatencyMs(4800, 0, 0), 0.0);
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `. scripts/android-env.sh && "$CMAKE" -S android/engine -B android/engine/bin/host -DARIA_HOST_TESTS=ON && "$CMAKE" --build android/engine/bin/host && ctest --test-dir android/engine/bin/host --output-on-failure`
Expected: FAIL — `latency.h` нет.

- [ ] **Step 3: Implement**

`latency.h`: header-only inline: разница кадров <0 или rate ≤0 → 0.0; иначе `frames * 1000.0 / rate`.
`OboeOutput::outputLatencyMs()`: `try_lock` стрима; нет стрима → 0.0; `getTimestamp(CLOCK_MONOTONIC)` → `position`; результат = helper(`deviceFrame_`, position, `stream_->getSampleRate()`). JNI `nativeOutputLatencyMs(handle): Double` в `OboeAudioEngine.kt` по образцу `nativeXrunCount`; override по образцу `xrunCount` (нет хэндла → 0.0).

- [ ] **Step 4: Run tests**

Run: host-тесты из Step 2 + `./gradlew :engine:testDebugUnitTest :app:testDebugUnitTest --offline` (Kotlin-обёртка компилируется; сигнатура интерфейса — из Task 5).
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add android/engine/src/latency.h android/engine/src/oboe_output.h android/engine/src/oboe_output.cpp android/engine/src/main/kotlin/aria/monitor/engine/OboeAudioEngine.kt android/engine/tests/latency_test.cpp android/engine/CMakeLists.txt
git commit -m "feat(monitor): движок измеряет выходную задержку"
```

### Task 7: App — отвязка из UI, сетевая реакция, keepalive сокета

**Files:**
- Modify: `SessionSource.kt` (добавить `fun stop(): Boolean` в интерфейс и `ServiceSessionSource`: `app.stopService(Intent(app, MonitorService::class.java))`), `ui/AppFlowViewModel.kt` (`forgetHost()`), `ui/MonitorViewModel.kt` (`MonitorControls.forgetHost()` + колбэк), `ui/MonitorScreen.kt` (кнопки в `DevicePanel` + диалог подтверждения), `MonitorService.kt` (регистрация NetworkCallback), `OkHttpTransport.kt` (`pingInterval` 20 с), `res/values/strings.xml`
- Modify (место создания `MonitorViewModel`): `MainActivity.kt` — прокинуть `onForgetHost = flow::forgetHost`
- Test: `AppFlowViewModelTest.kt`, `MonitorViewModelTest.kt`, `OkHttpTransportTest.kt`

**Interfaces:**
- Consumes: `Session.forgetHost()` (Task 1), `Session.networkRestored()` (Task 4).
- Produces: `SessionSource.stop(): Boolean`; `AppFlowViewModel.forgetHost()`; `MonitorControls.forgetHost()`.

- [ ] **Step 1: Write the failing tests**

```kotlin
// AppFlowViewModelTest
@Test fun forgetHostStopsServiceClearsPairingAndOpensPairing() = runTest { … }
// destination == Pairing(canCancel=false); fake SessionSource.stopCalls == 1; deliberate-stop не воскрешает сервис в resume()

// MonitorViewModelTest
@Test fun forgetHostDelegatesToCallback() = runTest { … }

// OkHttpTransportTest
@Test fun monitorSocketClientHasPingInterval() {
    assertEquals(20_000, OkHttpClient().forMonitorSocket().pingIntervalMillis())
}
```

- [ ] **Step 2: Run to verify they fail**

Run: `./gradlew :app:testDebugUnitTest --offline`
Expected: FAIL — методов нет, `pingIntervalMillis() == 0`.

- [ ] **Step 3: Implement**

- `AppFlowViewModel.forgetHost()`: `deliberate = true`; в `appScope`: `settings.savePairing(null)`, `sessions.stop()`; `current.value = Destination.Pairing(canCancel = false)`; `stopped.value = false` (диалог «остановлен» не нужен — сразу сканирование).
- `MonitorViewModel`: параметр конструктора `onForgetHost: () -> Unit = {}`; `override fun forgetHost() = onForgetHost()`.
- `MonitorScreen.DevicePanel`: кнопки «Сменить хост» (`controls::openPairing`) и «Отключить хост» (открывает диалог подтверждения: заголовок/текст/кнопки из strings; подтверждение → `controls.forgetHost`).
- Strings: `host_change`, `host_forget`, `host_forget_title`, `host_forget_body`, `host_forget_confirm` (рус., в стиле существующих).
- `MonitorService`: поле колбэка; регистрация в `onCreate` (`ConnectivityManager.registerNetworkCallback(NetworkRequest.Builder().addTransportType(TRANSPORT_WIFI).build(), callback)`), `onAvailable` → `instance.session.value?.networkRestored()`; `unregisterNetworkCallback` в `onDestroy`.
- `OkHttpTransport.forMonitorSocket`: `pingInterval(20, TimeUnit.SECONDS)` вместо 0.

- [ ] **Step 4: Run tests + lint**

Run: `./gradlew :core:test :app:testDebugUnitTest :app:lintDebug --offline`
Expected: PASS, lint 0 ошибок.
Интеграционная проверка ping: прогнать против реального `MonitorHub` (локальный хост ARIA, телефон/эмулятор или `dotnet test` с сырым клиентом не обязателен — достаточно ручного подключения на 60+ с без обрывов); при обрывах вернуть `pingInterval(0)` и записать причину в этот план.
Проверка выполнена 2026-12-13 эмпирически против того же транспортного стека, что у MonitorHub (ASP.NET Core `AcceptWebSocketAsync`, System.Net.WebSockets): временный Kestrel WebSocket-сервер + сырой клиент с маскированным ping-фреймом — сервер ответил pong-фреймом (opcode 0xA) на протоколном уровне, приложению фреймы не видны. `pingInterval(20s)` оставлен; живая прогулка на устройстве остаётся частью общей железной приёмки.

- [ ] **Step 5: Commit**

```bash
git add android/app/src/main android/app/src/test
git commit -m "feat(monitor): отвязка от хоста из UI, сеть вернулась — сразу reconnect, keepalive сокета"
```

### Task 8: Полная проверка и документы

**Files:**
- Modify: `CHANGELOG.md` (Unreleased: Android — отвязка, устойчивость, честная задержка), `android/README.md` (раздел «Известные ограничения»: выходная задержка, приёмка на железе по-прежнему открыта)

- [ ] **Step 1: Full verification**

```bash
. scripts/android-env.sh
cd android && ./gradlew :core:test :app:testDebugUnitTest :app:lintDebug :app:assembleDebug --offline
"$CMAKE" --build android/engine/bin/host && ctest --test-dir android/engine/bin/host --output-on-failure
sh scripts/test-js.sh
dotnet test tests/ARIA.Remote.Tests   # протокол не менялся — контрольный прогон
```

Expected: всё зелёное, 0 предупреждений, JS-паритет 44/44.

- [ ] **Step 2: Docs + commit**

```bash
git add CHANGELOG.md android/README.md
git commit -m "docs(monitor): журнал и ограничения Android-клиента после пакета устойчивости"
```

- [ ] **Step 3: Push ветки**

```bash
git push -u origin <ветка>
```

---

## Self-review

- Покрытие спеки: A→Tasks 1, 7; B→Tasks 2, 4, 7; C→Tasks 3, 5, 6. Протокольных изменений нет — как в спеке.
- Имена сверены между задачами: `forgetHost` (core/app/flow/controls), `networkRestored`, `outputLatencyMs` (интерфейс/Kotlin/C++ helper), `MonitorSocket.send: Boolean`, `SessionSource.stop`.
- Длина плана соразмерна спеке; тел функций нет, только сигнатуры и значения.
