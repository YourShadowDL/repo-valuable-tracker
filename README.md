# REPO Level Valuables Tracker

Бесплатный клиентский HUD-мод для **R.E.P.O.**: показывает в углу экрана количество
и суммарную стоимость ценностей на текущем уровне, а также сколько уже сдано,
сломано и потеряно в цене.

Работает в **соло** и в **коопе**. Каждый клиент считает по синхронизируемому игрой
состоянию (`ValuableObject`, `dollarValueCurrent`, `dollarHaulList`,
`committedToExtraction`, `valuableBoxHaulList`). Собственных RPC мод не отправляет,
геймплей не меняет — только читает состояние и рисует HUD.

Версия: **1.0.2**. Загрузка standalone: `RvtLoader` + патч модульного инициализатора
`Sirenix.Serialization.dll`. **BepInEx и Doorstop не нужны** (и не должны лежать рядом
с игрой при игре через OnlineFix — `winhttp.dll` ломает авторизацию Photon).

## Что показывает HUD

| Строка | Значение |
|---|---|
| **В локации** | вещи на уровне вне зоны извлечения: количество и сумма текущих цен |
| **У квоты** | вещи и коробки-накопители в зоне извлечения |
| **Сейчас на уровне** | итог «В локации» + «У квоты» |
| **Сдано** | сумма, ушедшая в квоту при извлечении |
| **Сломано** | количество и полная исходная стоимость уничтоженных вещей (появляется при потерях) |
| **Просела цена** | вся просадка цены за уровень, включая остаток, сгорающий при поломке/извлечении (появляется при > 0) |

Цены в «В локации» / «У квоты» пересчитываются сразу после удара, падения, поломки
или сдачи. Поглощение ценности коробкой-накопителем не считается поломкой: деньги
переезжают в стоимость коробки и затем в «Сдано».

`F8` — скрыть/показать панель. При выходе с уровня в магазин/лобби счётчик
сбрасывается на новый уровень.

## Установка

Мод ставится в **копию игры**, оригинал Steam можно не трогать.

1. Скопируй папку R.E.P.O. в отдельное место (например, `REPO-Modded`).
2. Скопируй `RvtLoader.dll` из релиза в `<игра>\REPO_Data\Managed\`.
3. Скопируй папку `RepoValuableTracker` из релиза в `<игра>\Mods\RepoValuableTracker\`.
   Внутри должны быть `RepoValuableTracker.dll` и библиотеки зависимостей.
4. Пропатчи `Sirenix.Serialization.dll` (оригинал сохранится в бэкап):
   ```powershell
   RvtInjector.exe inject "<игра>\REPO_Data\Managed\Sirenix.Serialization.dll" "<игра>\Sirenix.Serialization.dll.orig"
   ```
5. Запускай `<игра>\REPO.exe` (не из Steam). При входе на уровень появится HUD.

Проверить патч: `RvtInjector.exe verify "<игра>\REPO_Data\Managed\Sirenix.Serialization.dll"`.

Удаление/откат:

```powershell
RvtInjector.exe restore "<игра>\REPO_Data\Managed\Sirenix.Serialization.dll" "<игра>\Sirenix.Serialization.dll.orig"
```

После отката удали `RvtLoader.dll` из `REPO_Data\Managed\` и папку `Mods\RepoValuableTracker\`.

> В репозитории и релизе нет патченного `Sirenix.Serialization.dll` — он патчится
> локально из файла твоей игры.

## Настройки

Файл создаётся после первого запуска:
`<игра>\Mods\RepoValuableTracker\RepoValuableTracker.cfg`

Лог: `<игра>\Mods\RepoValuableTracker\RepoValuableTracker.log`.

| Секция | Ключ | По умолчанию | Описание |
|---|---|---|---|
| General | `Enabled` | `true` | включить мод |
| General | `DebugLog` | `true` | подробный лог событий (после проверки можно выключить) |
| HUD | `ToggleKey` | `F8` | клавиша скрытия/показа (имя клавиши Unity Input System: `F8`, `F9`, `Tab`…) |
| HUD | `Language` | `ru` | язык панели: `ru` или `en` |
| HUD | `Position` | `TopRight` | угол: `TopRight`, `TopLeft`, `BottomRight`, `BottomLeft` |
| HUD | `OffsetX` / `OffsetY` | `24` / `24` | отступ от края (в пикселях при 1080p, масштабируется по разрешению) |
| HUD | `Scale` | `1.0` | масштаб панели (0.5–3.0) |
| HUD | `ShowHeader` | `true` | заголовок панели |
| HUD | `ShowZoneRow` | `true` | строка «У квоты» |
| HUD | `ShowSoldRow` | `true` | строка «Сдано» |
| HUD | `ShowBrokenRow` | `true` | строка «Сломано» |
| HUD | `ShowWearRow` | `true` | строка «Просела цена» |

## Сборка из исходников

Нужны:

- .NET SDK 8+ (для `RvtInjector` также .NET 8 Runtime);
- установленная R.E.P.O. (для reference-сборок игры);
- 7 библиотек в `libs/` — список и откуда взять см. в [`libs/README.md`](libs/README.md).

Из корня репозитория:

```powershell
# 1. Мод (DLL + библиотеки копируются в <GameDir>\Mods\RepoValuableTracker)
dotnet build src/RepoValuableTracker/RepoValuableTracker.csproj -c Release -p:GameDir="D:\Games\REPO"

# 2. Загрузчик (копируется в <GameDir>\REPO_Data\Managed)
dotnet build src/RvtLoader/RvtLoader.csproj -c Release -p:GameDir="D:\Games\REPO"

# 3. Инжектор-патчер
dotnet build tools/RvtInjector/RvtInjector.csproj -c Release
```

Вместо `-p:GameDir` можно задать переменную окружения `REPO_GAME_DIR`.
Чтобы только собрать без копирования в игру: добавь `-p:CopyToGame=false`.
Результаты сборки: `build/` (`RepoValuableTracker.dll`, `RvtLoader.dll`, `injector/`).

## Структура репозитория

```
src/RepoValuableTracker/   Исходники мода (Plugin, TrackerBehaviour, Hud, Patches, Fields)
src/RvtLoader/             Загрузчик, вызываемый из патченного Sirenix.Serialization.dll
tools/RvtInjector/         Консольный патчер/откат Sirenix.Serialization.dll (Mono.Cecil)
libs/                      Каталог для зависимостей сборки (бинарники не коммитятся)
```

## Известные ограничения

- `RvtInjector` и `RvtLoader` рассчитаны на текущую структуру R.E.P.O. (Unity, `REPO_Data\Managed`).
- Не запускай игру с BepInEx/Doorstop одновременно с этим загрузчиком.
- После обновления игры патч `Sirenix.Serialization.dll` нужно наложить заново на новую копию.
