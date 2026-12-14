# BUG-2026-12-14-windows-seek-import-hang: Windows — seek замораживает воспроизведение, импорт MP3 висит

## Симптомы (со слов пользователя, сборка под Windows)

1. При seek воспроизведение зависает намертво: на паузу не реагирует, UI отвечает.
   Один раз трек «отвис» секунд на 100 мс и завис снова.
2. Импорт трека (Deftones - ecdysis.mp3) — бесконечная загрузка, ничего не происходит.

Скриншоты: импорт висит на "импорт: Deftones - ecdysis.mp3", 0 треков в проекте.

## Phase 1: Reproduce / evidence (macOS sandbox, Windows недоступна)

- UI жив, пауза мертва ⇒ блокируется не UI-поток, а поток исполнения команды:
  - прямой seek (`Smoothing.Default.Enabled=false`): `ShowController.OnSeekTo`
    → `AriaAudioEngine.Seek` → очередь `MixerBus` → рендер-поток
    `DrainCommands/ApplySeek` → `DecoderSource.Seek` → нативный
    `aria_decoder_seek` → `ma_decoder_seek_to_pcm_frame`.
    Пауза после этого — команда в той же очереди, рендер-поток стоит в seek.
  - импорт: `AppHost.ImportTracksAsync` → `Task.Run(TrackImporter.Import)` →
    `MiniaudioSourceFactory.Open` → для MP3 без LAME gapless-тега
    `Mp3Gapless.TryMeasureLeadSilence` → `DecoderSeek`; затем чтение всего
    файла до EOF (`DecoderRead`) и повторное чтение в `WaveformScanner.Scan`.
- Общий знаменатель обоих симптомов: нативный decoder seek и чтение до EOF
  при активном кастомном sinc-ресемплере (44100 MP3 → 48000 выход).
- Пробел в тестах: `DecoderTests` — seek на 8000→8000 (passthrough, без
  ресемплера); MP3 нет вообще; seek+ресемпл не покрыт. Native harness
  (`cubic_resampler_test.c`) гоняет WAV seek/EOF только на macOS CI.

## Phase 2: Isolate (agent 1 done; agent 2 running)

Агент 1 (native, macOS clang -O2 + ASan/UBSan, repo не тронут):

- Существующий harness: ALL PASS (WAV seek 44100→48000, downsample, EOF).
- Кастомный repro: WAV 44100→48000 и 48000→44100 seek+EOF, OGG-фикстура
  (тот же resample_only путь, что у MP3), wide-open, seek за EOF, вызовы по
  128 фреймов — всё завершается, seek возвращает rc=0 сразу. Зависаний нет.
- Контракт кастомного ресемплера и стек-путь `ma_decoder_read`:
  бесконечных циклов для корректного backend-EOF не найдено (инварианты
  прогресса держатся); vtable слоты совпадают с miniaudio.h.
- MP3 в репозитории нет (ни одной фикстуры), энкодера в песочнице нет ⇒
  drmp3-путь локально не исполнялся, только анализ кода.
- Windows-сборка: release CI собирает шим из текущего исходника mingw-w64
  -O2 (без санитайзеров, x86_64 SSE2 drmp3); v0.5.0 содержит свежий DLL.
  Но локальный `dotnet publish` без build.sh молча берёт закоммиченный DLL,
  а сборки до 1f7cc81 несли pre-sinc линейный DLL.

Агент 2 (managed): эмиссия SeekTo при драге волны, коалесценция очереди
seek в MixerBus, все блокирующие точки импорта, попытка скрафтить MP3 и
замерить цену backward seek.

## Phase 3: Hypothesize → root cause (подтверждена замерами)

Данные пользователя: сборка v0.5.0+ (актуальный DLL); WAV висит так же, как
MP3, но пропорционально длине и в итоге завершается (10-секундный трек —
импорт 10–15 с). То есть не дедлок, а экстремально медленный путь.

Агент 2 (managed): seek при драге — 1 команда на отпускание, флуда нет;
MixerBus очередь FIFO без коалесценции; импорт = два полных прохода
native open+EOF-decode на threadpool. Скрафченный silent-MP3: brute-force
seek ≤12 мс — не причина.

Корень: кастомный sinc-ресемплер считал `sin` + 2×`cos` на каждый из 65
тапов для каждого выходного фрейма (~195 тригонометрических вызовов/фрейм,
~9.4 млн на секунду звука на 48k). macOS clang/libm векторизует и даёт
~40× realtime (замер: 20 с звука за 0.49 с), mingw+UCRT libm — скалярно и
медленно (~1.5× realtime). Импорт проходит файл дважды (duration +
waveform), поэтому 10-секундный трек = 10–15 с; 4-минутный MP3 = минуты.
RestartDeck/crossfade seek дополнительно сбрасывал cue-in чтением через
тот же ресемплер на рендер-потоке (цена ∝ позиции seek).

## Phase 4: Fix + verify

1. Native (`aria_shim.c`): веса sinc×окна переписаны математически
   тождественно — per-tap sin/cos вынесены в таблицы инстанса (init и
   set_rate), на выходной фрейм осталось 4 тригонометрических вызова
   вместо 195. Harness: ALL PASS, retention цифры идентичны до/после;
   замер 20 с звука: 0.49 с → 0.16 с на macOS (на mingw выигрыш кратно
   больше — там тригонометрия доминировала в цене).
2. Managed (`MiniaudioSourceFactory.DecoderSource`): начальный skip
   (cue-in/gapless/lead) делается нативным seek при открытии вместо
   чтения-сброса; fallback чтения сохранён при неудачном seek. Побочно
   убран двойной пропуск lead-силуны при открытии MP3.
3. Пересобраны все 4 закоммиченных RID-бинарника (osx-arm64/x64,
   linux-x64, win-x64) через build.sh.
4. `dotnet test ARIA.slnx`: 1579 passed, 0 failed
   (Core 466, Persistence 86, Audio 208, App 596, Remote 223).

Windows runtime-проверка в песочнице невозможна — подтверждает пользователь
пересборкой (scripts/publish.sh win-x64) и замером импорта того же трека.

## Round 2 (retest пользователя на исправленной сборке)

- Импорт MP3 (несколько минут): всё ещё ~10–15 с, CPU ~100% одного ядра.
  Оставшиеся 4 libm sin/cos на выходной фрейм у mingw/UCRT оказались
  существенной частью цены ⇒ убраны полностью: sin/cos малого угла рядом
  Тейлора + формулы двойного угла (ошибка ~1e-14, harness retention
  идентичен). Libm-вызовов в горячем цикле ресемплера не осталось.
- Импорт декодировал файл дважды (duration + waveform scanner). Объединено
  в один проход: `WaveformScanner.ScanWithCount` возвращает кадры и пики,
  `TrackImporter` берёт длительность оттуда.
- Seek-bounce остался в сборке от 15:54: hold в заголовке покрывал только
  плейхед волны, но позицию потребляют ещё TransportViewModel (elapsed/
  fraction), ShowController и RemoteHost — stale-снапшот между постановкой
  seek в очередь и его применением публиковался всем. Теперь движок не
  публикует позицию, пока для текущего хэндла висит неприменённый seek
  (`MixerBus.HasPendingSeek`, флаг ставится при enqueue, снимается в
  DrainCommands до ApplySeek).

## Round 3: ревизия по замерам (профиль статей расходов)

Микробенчмарк ресемплера (скалярный прокси mingw, x86-64 clang без
векторизации): расчёт весов 65 тапов — 114 нс/фрейм (65 делений на фрейм),
доступ к сэмплам через `aria_cubic_frame_at` — 73 нс/фрейм; декодер WAV
(44100→44100 passthrough) — 0.002 с на 20 с звука, т.е. ~99% цены —
сам ресемплер. Тригонометрия была лишь частью.

Фикс ядра:
- Полифазная таблица весов: 257 строк (frac 0..1 включительно, без wrap)
  × 65 float, каждая строка нормирована (sum=1 → деление убрано).
  Строится в init/set_rate; интерполяция между соседними фазами.
- SSE2-ядро для стерео (x86-64/mingw, `__SSE2__`): 4 веса интерполируются
  и умножаются на 2×4 сэмпла за итерацию, float-аккумулятор, без деления
  и без ветвлений; fallback — скалярный float-цикл (arm64, mono, >2 ch,
  переход через hist).
- Качество: harness ALL PASS, retention/crosstalk цифры идентичны
  до-фиксовым (0.9999/1.0000/0.9998/0.9973/0.0000).
- Скорость (20 с WAV 44.1→48, x86-64+Rosetta = SSE2-путь Windows):
  0.159 с (прошлый раунд) → 0.018 с (1105× realtime); arm64 scalar
  0.094 с (212×). Для 4-минутного MP3 ожидается ~0.2 с CPU на x86.

## Phase 4: Verify (pending)
