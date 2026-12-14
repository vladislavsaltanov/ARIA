# Установщик Windows (Inno Setup)

`ARIA.iss` собирает `ARIA-Setup-win-x64-<версия>.exe` из stage, который
даёт `dotnet publish -r win-x64 --self-contained`
(`publish\win-x64\ARIA\`, включая `runtimes\win-x64\native\aria_shim.dll`).

## Почему финальную сборку нельзя сделать на macOS

Компилятор Inno Setup — `ISCC.exe`, Windows-приложение; официальной
macOS-сборки у Inno Setup нет. Stage (publish win-x64 + mingw-шим)
на macOS собирается — это уже работает (`sh scripts/publish.sh win-x64`,
mingw-w64 есть в этом репозитории как тулчейн шима; в CI та же проверка
идёт джобой `smoke-win-x64` на `windows-latest`). Но `.iss` → `.exe`
компилируется только на Windows: своя машина, Windows-VM или runner
`windows-latest`. Запуск `ISCC.exe` через Wine — неподдерживаемый путь,
воспроизводимую сборку он не даёт, поэтому не используется.

## Требования (Windows-машина сборки)

| Что | Зачем | Как поставить |
| --- | ----- | ------------- |
| Windows 10/11 x64 | хост сборки и запуска | — |
| .NET 10 SDK (10.0.401, как в CI) | `dotnet publish` | <https://dotnet.microsoft.com/download> |
| Inno Setup 7 (64-битная редакция рекомендуется; v6 тоже компилирует этот скрипт — совместимость полная, редакции сосуществуют) | `ISCC.exe` | `winget install --id JRSoftware.InnoSetup.7 -e -s winget -i` |
| mingw-w64 gcc (`x86_64-w64-mingw32-gcc`) | нативный шим `aria_shim.dll` | MSYS2: `pacman -S mingw-w64-x86_64-gcc` (<https://www.msys2.org>), либо MinGW-w64 в PATH |

Git Bash / MSYS2 также дают `sh`, и тогда скрипт собирает шим штатным
`native/aria-shim/build.sh win-x64`. Если готовый `aria_shim.dll` уже
лежит в `runtimes\win-x64\native\` (например, артефакт CI), mingw не нужен —
скрипт его подхватит.

## Быстрый путь

Из корня репозитория:

```bat
scripts\build-windows-installer.cmd
scripts\build-windows-installer.cmd -Version 0.6.0
```

По умолчанию версия `0.5.1` (как в `scripts/publish.sh`), формат — числа
без префикса `v`: `X.Y.Z` или `X.Y.Z.W`.

Что делает `scripts/build-windows-installer.ps1` по шагам:

1. Проверяет `dotnet`, находит `ISCC.exe` (PATH → стандартные места
   Inno Setup 7, затем 6), валидирует `-Version`.
2. Собирает шим: `sh native/aria-shim/build.sh win-x64`, либо напрямую
   тем же mingw-gcc с теми же флагами, что в `build.sh`
   (`-O2 -shared ... -lole32 -lwinmm -luuid -lversion -ladvapi32`).
3. `dotnet publish src/ARIA.App -c Release -r win-x64 --self-contained
   -o publish\win-x64\stage /p:PublishTrimmed=false`, удаляет чужие
   `runtimes\*`, копирует stage в `publish\win-x64\ARIA\` — тот же
   порядок, что в `scripts/publish.sh` и `smoke-win-x64` в CI.
4. Проверяет, что в stage есть `ARIA.App.exe` и
   `runtimes\win-x64\native\aria_shim.dll`, гоняет `ARIA.App.exe --selftest`.
5. Компилирует установщик:
   `ISCC.exe /DAppVersion=<Version> installer\ARIA.iss`,
   печатает путь и SHA256 готового файла.

Параметры: `-Version`, `-Configuration` (по умолчанию `Release`),
`-ISCC <путь>`, `-SkipPublish` (переиспользовать существующий
`publish\win-x64\ARIA`), `-SkipShim`, `-SkipSelfTest`.

## Ручная сборка (без скрипта)

```bat
:: 1. Шим (в MSYS2/MinGW-окружении, где есть x86_64-w64-mingw32-gcc)
sh native\aria-shim\build.sh win-x64

:: 2. Stage
dotnet publish src\ARIA.App -c Release -r win-x64 --self-contained -o publish\win-x64\stage /p:PublishTrimmed=false
:: удалить publish\win-x64\stage\runtimes\* кроме win-x64, остальное -> publish\win-x64\ARIA\

:: 3. Проверка stage
publish\win-x64\ARIA\ARIA.App.exe --selftest

:: 4. Установщик (ISCC из папки Inno Setup 7)
ISCC.exe /DAppVersion=0.5.1 installer\ARIA.iss
```

## Что внутри установщика

- Установка без прав администратора (`PrivilegesRequired=lowest`):
  по умолчанию в `{autopf}\ARIA` (для обычного пользователя это
  per-user папка Program Files), только x64
  (`ArchitecturesAllowed=x64compatible`, 64-битный режим установки).
- Языки мастера: English / Русский; тема `modern dynamic`.
- Ярлыки: меню «Пуск» обязательно, рабочий стол — по галочке (выкл.).
- Закрытие запущенной ARIA перед обновлением (`CloseApplications`),
  сжатие lzma2, удаление — через «Приложения» в Windows (стандартный
  uninstall Inno Setup), файлы stage кладутся рекурсивно, `*.pdb`
  в установщик не попадают.
- Готово после установки: галочка «Запустить ARIA».

## Проверка результата

1. `ARIA-Setup-win-x64-<версия>.exe` → установить → запустить ARIA →
   `ARIA.App.exe --selftest` из папки установки должен завершаться успешно.
2. Удалить через Settings → Applications: папка установки чистится.

Замечания: установщик не подписан код-сертой — Windows SmartScreen
предупредит при первом запуске; подпись `signtool` — отдельный шаг
вне этого репозитория. Версия в имени файла и в свойствах установщика
берётся из `-Version` / `/DAppVersion=`.
