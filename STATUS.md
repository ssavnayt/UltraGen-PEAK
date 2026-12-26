# UltraGen — STATUS

Обновлено: 2026-12-22 CET (итерация 11 собрана, 0 ошибок/0 предупреждений; локальная DLL `0084eb9d0c489c3a9a8065fe843e2c2f`, 22 292 480 байт; живой тест в игре не проводился)

## Итерация 11 — uGUI, локализация, SFX, ванильный AudioMixer и стадия Red Light, Green Light (2026-12-22, ГОТОВО)

Что сделано:
1. **Полный переход UI на чистый Unity uGUI** (`UltraGenUI.cs`): меню, HUD, Boarding Pass и карточка цели переписаны на `Canvas` + `GraphicRaycaster` (0 вызовов `OnGUI`, 0 `TMPro`/`TextMeshPro`).
2. **Host-only радио** (`Music.cs`): переключение (`E`), пропуск трека (`F7`) и отправка сетевого события `10` доступны только хосту/соло; для не-хостов скрыты попапы/подсказки и таблички `RadioSign*`.
3. **Карточка задачи `GingerbreadHouse`**: мировые билборды заменены на компактную экранную uGUI-карточку цели с живым статусом.
4. **Локализация RU/EN/ES** (`lang/ru.json`, `lang/en.json`, `lang/es.json`): 94 ключа в каждом файле, 100% паритет, встраивание в DLL + опциональное переопределение с диска + синхронизация с `LocalizedText.CURRENT_LANGUAGE`.
5. **10 встроенных SFX** (`Assets/sfx_*.wav`, mono 22050 Hz 16-bit PCM WAV): для `sfx_switch_on.wav` взят только 4-й (последний) клик из `electric-switch-s0026`; звук завода машины не использовался.
6. **3D-звук радио и маршрутизация в ванильные настройки игры**: у радио выставлен строгий 3D-звук (`spatialBlend = 1f`, `Logarithmic`, `minDistance = 2.5f`, `maxDistance = 32f`, `dopplerLevel = 0f`, `spread = 35f`).
6a. **Фикс двойного `.wav.wav` в `AssetLib.Clip` (`Assets.cs`)**: теперь корректно загружаются как `"sfx_ui_click"`, так и `"sfx_ui_click.wav"`.
6b. **Маршрутизация звука в ванильные настройки игры** (`Assets.cs`, `Music.cs`): добавлен `AssetLib.RouteToVanillaAudio(AudioSource, bool isMusic)`, который привязывает все `AudioSource` мода к `SFX_Player.instance.defaultMixerGroup` (группы `SFX` для звуков/эмбиента и `Music` для радио, с фолбэком на `defaultMixerGroup`). Все звуки и музыка подчиняются ванильным ползункам PEAK (`MasterVolumeSetting`, `SFXVolumeSetting`, `MusicVolumeSetting`) без своих настроек громкости.
7. **Новая стадия `RedLightGreenLight`** (`ModStage.RedLightGreenLight = 9`, `Single = 9`, также в `GroupA` и `AllInOne`):
   - геометрия/масштаб как у `Minefield` (`BaseLen = 912f`, `BaseHalfX = 112f`, `BaseZMin = -12f`, `FinMargin = 8f`);
   - 6 полноширинных чекпоинтов (`cp.giveBandage = false`);
   - цикл фаз на хосте: Green (`4.5–8.5 с`) / Yellow (`1.2 с`) / Red (`2.8–5.2 с`), синхронизация через `NetStageEvent(2, ...)`;
   - фикс сети: добавлен `case 2:` в `UltraRunController.ApplyNetStageEvent` и `type == 2` в `hostOnly` фильтр `UltraGenPlugin.cs` (подделать смену света клиентом нельзя);
   - детекция движения на красном свете после grace `0.35 с` (`horizSpeed > 0.75f || vertSpeed > 0.45f`), кулдаун `1.15 с`, урон `0.33f` (`STATUSTYPE.Injury`, эквивалент `-33 HP`);
   - случайные ящики с лутом (бинты 45% / слабая еда 55%);
   - фикс геометрии куклы на финише (`dollZ = finZ + 13.5f`, `DollNeck`, диаметр `HeadSkull = 5.8f`, глаза на поверхности черепа, пучки волос примыкают к голове);
   - повторные башни светофора каждые `120 м`.
8. **Проверка**:
   - GeoDump (`geo_dump/RedLightGreenLight.json`: 180 объектов, 33 коллайдера, 6 триггеров, 4 анти-клаймб стены, 21 лут-ящик при 1 игроке / seed 0);
   - Python-проверки: `Ground` RLGL == `Minefield`, `TMP hits: []`, `OnGUI hits: []`, 94/94/94 ключей локализации, симуляция детекции `1.00 -> 0.67 -> 0.34 -> 0.01 -> 0.00`, `validate_stages.py` без ошибок;
   - сверка с `PEAK-API-docs/` и `Managed/Assembly-CSharp.dll`: подтверждены `STATUSTYPE.Injury`, `GUIManager.AddStatusFX`, `Character.localCharacter` / `IsMine`, `SFX_Player.defaultMixerGroup`, `MasterVolumeSetting` / `SFXVolumeSetting` / `MusicVolumeSetting`.
9. **Сборка и артефакты**:
   - `dotnet build -c Release --no-restore -p:ManagedDir=...`: **0 Warning(s), 0 Error(s)**;
   - `UltraGen.dll`: **22 292 480** байт, MD5 `0084eb9d0c489c3a9a8065fe843e2c2f` (`UltraGen_built_dll.zip`);
   - исходники: `ultragen_ugui_fixes.zip`.

---

Обновлено: 2026-12-22 MSK (итерация 10 собрана, 0 ошибок/0 предупреждений; headless-харнесс 9 стадий — 0 ошибок; установленная DLL — сборка итерации 9 `5cae181cf430e005102e21c13beeeb18`, 9 555 968 байт, НЕ перезаписывалась; игра не запускалась)

## Итерация 10 — фидбэк по «Пряничному домику» (2026-12-22, ГОТОВО, НЕ задеплоено)

Пользовательский фидбэк (зафиксировано до начала правок → исправлено):
1. подвал не открывается → **исправлено**: `SnowGround` перекрывал проём подвала, снег разбит на 4 плиты вокруг пятна дома; добавлен люк `GingerbreadHatch` (hold 0.8 с), `PowerOn` и люк открывают подвал, сеть 19:7/20:6.
2. мороз не должен работать в зоне дома → **исправлено**: `IsInHouseSafe` (дом + крыльцо + подвал), зоны/позиционный fallback/blizzard FX не морозят и не показывают метель в доме.
3. часть с метелью длиннее, мороз видимый (Alpine + текущий визуал) → **исправлено**: поляна/костёр на `GZ=88`, границы до z=96, 49.6 м зон побега; `UltraBlizzardFx` 150 штрихов + 20 клубов, `GlobalWind`/`snowstormWindFactor`, плотный сине-белый туман и холодный ambient.
4. радио как в FindTheButton + в DLL **все** песни → **исправлено**: радио на столике у спавна; wildcard `song-*.mp3` в csproj; `Music.cs` динамически находит и сортирует все встроенные `song-*.mp3` (сейчас 5: `song-1..5.mp3` → «Песня 1..5»).
5. текстуры стен выглядят не очень → **исправлено**: `Kit.TexGingerbread()` (пряничные плиты, глазурные швы, подрумяненные края) + `Kit.TexPlanks()` для полов/дверей.
6. слишком сильно морозит → **исправлено**: `petrifyPerTouch=1.25` (×1/2), дробные очки копятся, в `SetPetrify` идёт целая часть.
7. цикл мороза как у `LavaFloor` → **исправлено**: `stormInitialDelay=11f`, `stormOnDuration=9f`, `stormOffDuration=19f`.

## Сборка/установка

- Локальная сборка итерации 10: `/home/alobab/UltraGen/bin/Release/UltraGen.dll`, md5 `8ab090a62093733033847fa2578e72cc`, размер 20 819 968 байт (2026-12-22 07:16); `dotnet build -c Release --nologo` — 0 предупреждений, 0 ошибок. В манифесте встроены `UltraGen.Assets.song-1..5.mp3` (2 043 697 / 3 256 947 / 3 331 134 / 4 325 577 / 6 926 280 байт), `TEST-SONG.mp3` не встраивается. **НЕ задеплоена.**
- Установленная DLL: `/home/alobab/.local/share/Steam/steamapps/common/PEAK/BepInEx/plugins/UltraGen.dll`, md5 `5cae181cf430e005102e21c13beeeb18`, размер 9 555 968 байт (сборка итерации 9, 2026-12-21 21:44). Не перезаписывать без явной команды.
- Игра НЕ запускалась (по договорённости); живой тест — за пользователем.
- В plugins: UltraGen.dll + PEAKMovementMeter.dll.disable + csv. Оригинальные плагины: в основном PEAK остались `plugins2/` (5 dll + RuntimeUnityEditor), также есть отдельная копия `/home/alobab/peaktimizer/PEAK/BepInEx/plugins` (11 dll). **`/tmp/opencode/plugins_backup/` отсутствует** — перед восстановлением уточнить/найти бэкап.

## Что сделано в итерации 10 (2026-12-22)

- **Подвал / люк**: `SnowGround` (один коллайдер 60×90 на всю площадку) заменён на 4 плиты `SnowGroundS/N/W/E` вокруг пятна дома x[-11,11], z[6,26], поэтому шахта подвала под домом больше не перекрыта снежным коллайдером. `GingerbreadHatch` (`Builders/GingerbreadRuntime.cs`) реализует `IInteractibleConstant`: до генератора заперт (`GetInteractionText` «Люк заперт…», hold 0.05 с, toast), после включения питания — удержание 0.8 с; `TryOpenBasement`/`OpenBasement` идемпотентны, снимают `basementBlocker`, выключают коллайдер люка, меняют вывески `HatchWarning`→`HatchOpenSign`, хост шлёт `19:7:0`, клиент — запрос `20:6:0`; `PowerOn` автоматически открывает подвал. `OnNetEvent(19,7)` и `OnNetEvent(20,6)` добавлены.
- **Безопасная зона дома**: `IsInHouseSafe(p)` — дом x[-11.25,11.25], z[5.9,26.3], y[-4.2,16] (3 этажа + шахта подвала) и крыльцо x[-4.5,4.5], z[2.9,6.3], y[-1.5,5.4]. `IsExposedToStorm` возвращает false внутри, `GingerbreadStormZone.Touch` и `UltraBlizzardFx.Tick` дополнительно проверяют `IsInHouseSafe`; позиционный fallback в `OnControllerUpdate` использует `IsExposedToStorm`.
- **Длинный побег и Alpine-визуал**: `GZ=88` (костёр `(0,0.02,88)`, safe zone r=7, статуя `(-4.1,0,85.6)`, вывеска поляны z=81.9, фонари/скамьи/сосны вокруг), игровые границы z -34..96 (`BoundN z=96.4`, `BoundS z=-34.4`). `StormZone_EscapeA` центр z=39.6, длина 27.2 (26.0..53.2), `StormZone_EscapeB` центр z=69.8, длина 22.4 (58.6..81.0) — 49.6 м метели (было 21.2 м), укрытие z 53.2..58.6 с вывесками/сугробами; `StormZone_ApproachA/B` и `GeneratorYard` без изменений. `UltraBlizzardFx` (дочерний `UltraBlizzardFx`, 150 streak-кубов + 20 sphere-клубов) следует за локальным игроком, оборачивает частицы в boxSize 28×12×30 по ветру (-18,-7,-24), плавно набирает интенсивность; в помещении/на крыльце видимость 0, при затишье/конце стадии скрыт и обнуляет `GlobalWind`/`snowstormWindFactor`. `ApplyStormVisual`: в метель `fogStart=max(1.5, calm*0.22)`, `fogEnd=max(16, calm*0.38)=31.16`, `fogDensity=max(base,0.012)*2.6`, `fogColor=Lerp(base, (0.80,0.87,0.96), 0.72)`, холодный затемнённый ambient, выбеленные background/sky; при затишье/`OnStageStart`/`OnStageEnd`/`OnDestroy` базовые значения восстанавливаются (fog 10/82, density 0.012).
- **Цикл и сила метели**: `stormInitialDelay=11f`, `stormOnDuration=9f`, `stormOffDuration=19f`, `stormTouchGrace=0.5f`, `petrifyPerTouch=1.25f`; `AdvanceStorm` шлёт `19:1/2`; `OnStormTouch` копит дробную часть в `_petrifyAcc` и применяет целые очки через `CharacterData.SetPetrify`; при разоблачении в спокойной фазе таймер поджимается до ≤1.5 с. `Plan.cs` описание стадии обновлено.
- **Радио и все песни**: в `GingerbreadHouse` у спавна столик (`RadioTableTop` 4.8,0.78,-25.8) + `UltraRadio.Create` (4.8, 0.84, -25.8, yaw -130, `seed % EmbeddedTrackCount`) + `RadioSign`. `UltraGen.csproj`: `<EmbeddedResource Include="song-*.mp3" LogicalName="UltraGen.Assets.%(Filename)%(Extension)" />`. `Music.cs`: `DiscoverEmbeddedTracks()` читает `GetManifestResourceNames()`, фильтрует `UltraGen.Assets.*.mp3`, парсит номер `song-N`, сортирует, отображает «Песня N»; `EmbeddedTrackCount`/`EmbeddedTrackFileName`/`EmbeddedTrackDisplayName`; `LoadMp3Tracks` извлекает все встроенные во временную `UltraGen/` и добавляет опциональные `sound_*.mp3`; `FindTheButton` использует `seed % EmbeddedTrackCount` и показывает число треков на вывеске.
- **Текстуры стен**: `BuildKit.TexGingerbread()` (412) — тёплые пряничные плиты со смещёнными рядами, глазурные швы, подрумяненные края и сахарные точки; `BuildKit.TexPlanks()` (450) — доски для пола/дверей. `GingerbreadProps` применяет `TexGingerbread` к `gingerWall`, `TexPlanks` к `woodFloor` (tiling 6×6) и `doorWood` (1×2).
- **Проверка**: headless-харнесс (9 стадий) — exit=0, 0 ошибок; Minefield — только 48 старых `[Loot] no vanilla item prefab found` (Food/Rescue/Bandage), остальные стадии `logE=0/logW=0`; Gingerbread — `err=null`, `logE=0`, `logW=0`, 154 проверки `sim` без false (в т.ч. 11/9/19, `petrSeq=[1,1,2,3,5]`, safe house/porch/basement, escape 49.6 м/укрытие/поляна 88, storm fog/env restore 10/82/0.012, blizzard FX снаружи/в доме/на крыльце/в побеге/в затишье, hatch locked/hold/open/idempotent/net 19:7/20:6, host/client запросы, PowerOn). В `geo_dump/` обновлены JSON всех 9 стадий, `summary_0_1.json`, `harness_run.log`; `GeoDump` показывает `SnowGroundS/N/W/E` вместо `SnowGround`, `BoundN 96.4`, `StormZone_EscapeA/B`, `RadioTableTop`/`RadioSign`, `HatchWarning`/`HatchOpenSign`, памятник у `GZ=88`. `tools/validate_stages.py` обновлён под итерацию 10 (Roblox `NoClimb`/`Ch17`, Gingerbread/музыка/текстуры) — `staticIssues: []`, `lava_sim_ok: true`. `tools/report.json` дополнен секцией `iteration10`.
- **Сборка**: 0 ошибок, 0 предупреждений; локальная DLL 20 819 968 байт, md5 `8ab090a62093733033847fa2578e72cc`; установленная DLL итерации 9 (`5cae...`, 9 555 968 байт) не тронута.

## Что сделано в итерации 9 (2026-12-21/22) — история (параметры Gingerbread обновлены в итерации 10)

- **RobloxParkour**: кооп-платформа больше не обходится — `CoopSideBarrierL/R` (0.45×14×~30 м, `NoClimb`) от CP8 до подхода главы 9 + `CoopGateWingL/R` в щелях у ворот. Лабиринт 9×9 — direction-persistent recursive backtracker (`straightBias=0.86`), длинные тупики 4–8 клеток, 3 killbrick на вершинах самых длинных тупиков. Добавлены главы 14–17 (вертушки/узкие балки, дрейф/лазеры, мигающие/осыпающиеся плиты, финальный рывок): 17 глав, 176 целей/158 прыжковых секций, 17 чекпоинтов, финиш z≈1097.33, top≈65.15, `VALIDATION errors=0`.
- **LongRoad**: 4 машины на полосу с независимыми скоростями 0.72–1.28× (4.2–16.8 м/с), первый выезд 0.2–12 с, респавн 1.8–10.7 с; `roadMode` car-following + отключённая смена полос (`laneChanges=0`) — без столкновений. На каждом чекпоинте бинт каждому игроку; при ударе о грузовик 33% шанс выбить 1–2 бинта. Спортивная машина: колёса `wheelX=±1.46`, `wheelZ=±1.02`, радиус 0.39, низ на уровне дороги, арки совпадают. 2% машин — авария со спин-аутом (`accidentChance=0.02`).
- **Backrooms**: grid-BFS навигация монстра по графу лабиринта (`ConfigureNav`), слух 6.2 м сквозь стены, память последней позиции 4 с, LOS-маска `(1<<MapLayer)|1`. Во время блэкаута монстр всегда знает позицию игрока и бежит 3.95 м/с вместо 3.3. Кольцо безопасного спавна сохранено.
- **LavaFloor**: `LootKind.LavaLoot` — 55% изотоник, 20% еда, 15% медицина (50/50 аптечка/бинт), 10% вспомогательный инвентарь; 15 ящиков по 1–2 предмета. Древняя статуя у финишной площадки (`Kit.AncientStatue`, scale 0.85, yaw `fYaw+180`).
- **TowerOfHell**: падение в бездну — −5 HP (`abyssKz.damage=0.05`, `res.fallDamage=0.05`). Цепочки 5+ исчезающих платформ: `preFallDelay += 0.55 + 0.14*min(6, run−5)` (до +1.39 с); цепочки 5+ мигающих: onTime +0.6…+1.32 с, offTime 1.9→1.0 с. На середине (лендинг 16, y=128) — поднос/вывеска и по одному жареному красному яблоку на игрока (`SpawnCookedApple`).
- **FindTheButton**: `CampfireAncientStatue` рядом с костром (−2.85, 0, 43.5), scale 0.9, yaw 90.
- **MinecraftParkour**: 35 стадий / 34 чекпоинта — 1–7 база, 8–19 темы, 20–34 пятнадцать «Neo-прыжков» (платформы 1.45–1.95 м, 4–6 прыжков, зазоры 1.5–2.0 м, мигающие/движущиеся варианты), 35 — финальный gauntlet. Валидация: `sections=35`, `checkpoints=34`, `errors=0`, `maxGap=2.32`, `maxDy=0.44`, `finishZ≈987.65`, `finishTop≈55.99`. 16 стоячих водных островов (`islandTop=-2.50`) с 66 рудными блоками (уголь/железо/золото/изумруд/алмаз/редстоун); добыча через E, хост-авторитетно (`McOreBlock`, `MineOre`, event 17: `b=1` broadcast, `b=0` запрос хосту).
- **«Пряничный домик» (`ModStage.GingerbreadHouse = 8`)**: дом 22×20 на 3 уровня (1-й `GY=0.08`, 2-й `F2=4.78`, подвал `BY=-3.2`) в ночной метели; 5 зон метели на всю ширину, спокойные карманы у спавна/крыльца/поляны. Метель 7 с вкл / 6 с выкл, на снегу Petrify +2.5 за касание (grace 0.5 с), зоны побега активны только после разоблачения. Когда все игроки у крыльца (`(0,0.2,4.7)`, r=4.6), дверь запирается, появляется 21-летний хозяин и требует ключ зажигания + бензин с 1-го этажа. 4 предмета (hold 0.7 с): ключ зажигания и канистра на столе, ключ 2-го этажа, ключ из подвала. Генератор во дворе (hold 1.6 с) требует оба предмета, включает свет и открывает 2-й этаж/подвал. После электричества и обоих ключей — разоблачение **«Мазеллова»**, палисадник открывается, урон 20–40 HP (82%), 15% 40–80 HP, 3% 100 HP, скорость 3.7, дистанция 2.0, кулдаун 1.5 с. Спасение — все игроки на поляне с костром (safe zone r=7 в (0,0,58)), затем костёр; рядом древняя статуя. 9 ящиков с едой; `fallLimitY=-12`, `maxLegalY=11`. События 19 (хост→все: 1/2 метель, 3 запирание, 4 питание, 5 предмет `b`, 6 разоблачение) и 20 (клиент→хост: 1 вход `b`=actor, 2 выход, 4 генератор, 5 предмет `b`=netId); тип 19 — host-only.
- **Интеграция**: `GingerbreadHouse` в `Plan` (`GroupB`, последняя в `AllInOne`, `Single` clamp 0..8), UI (9 локаций), `StageFactory`, `UltraGenPlugin` (clamp/сетка), `UltraRunController` (события 19/20).
- **Проверка (headless-харнесс, 9 стадий)**: exit=0, 0 ошибок; Minefield — только 48 старых `[Loot] no vanilla item prefab found` (Food/Rescue/Bandage); Gingerbread — `err=null`, `logE=0`, `logW=0`, 101 проверка рантайма (метель/петрификация/вход/предметы/генератор/ключи/разоблачение/погоня/урон/сеть/безопасная зона/выход) пройдена; Roblox `VALIDATION errors=0`; Minecraft `stages=35 checkpoints=34 errors=0 maxGap=2.32 maxDy=0.44`.
- **Сборка**: 0 ошибок, 0 предупреждений; локальная DLL md5 `5cae181cf430e005102e21c13beeeb18` (9 555 968 байт). Установленная на тот момент DLL итерации 7–8 (`951987...`, 9 455 616 байт) не тронута (позже пользователь установил сборку итерации 9 `5cae...`, 9 555 968 байт — сейчас установлена она).

## Что сделано в итерации 7–8 (2026-12-20/21) — история

- **RobloxParkour**: лабиринт 9×9 (98 стен, 30 шагов пути), база 27.3×27.3×0.80, обходного края нет (`rimWalkable=0`); штраф за падение с осыпающихся плит главы 11 — `Ch11FallPenalty` (`UltraKillZone`, `damage=0.05` → −5 HP, сообщение «Падение с осыпающихся плит! −5 HP»); триггер от заднего края CP10 до переднего края CP11 +0.4, ширина 20 м, верх на 1.7 м ниже минимальной плиты. `Kit.NoClimb` на лабиринте, wallhop-стенах, coop-воротах, барьерах.
- **LongRoad**: `carRange=26.8` (машины доходят до бывших безопасных обочин), стены `±28.4`, изгороди `roadW*0.5+1.7`, деревья `roadW*0.5+3.0` (84/сторону); автобус (~29.66) остаётся внутри изгороди (~29.8). `NoClimb` на стенах/границах.
- **Backrooms**: фикс багающихся текстур в переходах между комнатами — `WallpaperPanel(name,width,height,density=1.0f)` с целым числом повторов UV на панель; дверные наличники разведены по глубине (`trimT` на 3 см глубже боковых `t+0.03f` и на 2 см уже их размаха, боковые утоплены на 2 см, `pier 0.40` / `lintel 0.42`) — нет компланарных граней в углах проёмов; точечные света ограничены дальностью (выход range 2.6 внутри клетки 7×7, лампа неэмиссивная), убраны источники, светящие сквозь стены; монстр видит/обходит стены слоя 0 через маску `(1<<MapLayer)|1`; `NoClimb` на стенах/простенках/столбах. Аудит: 0 компланарных same-facing пересечений обоев вне угловых стоек; 0 наличников/плинтусов вне скрытых/внутренних.
- **LavaFloor («Длинная комната»)**: стены, двери, ворота и блокеры — `Kit.NoClimb` (полностью нельзя зацепиться; физика сохранена).
- **Глобальный анти-климб**: `Kit.NoClimb` (AntiClimb onlySlideDown + `layer=0` Default; PEAK climb-рейкасты по Terrain+Map игнорируют коллайдер) заменил `AntiClimb`/ручные `ClimbModifierSurface` в LongRoad, Minefield, RobloxParkour, MinecraftParkour, LavaFloor, TowerOfHell, Backrooms; `Kit.Barrier(..., antiClimb=true)` → `NoClimb`.
- **TowerOfHell**: `UltraFallingPlatform.preFallDelay = 0.34f + 0.18f * Max(0, size − 1.8f)` → 0.34–0.88 с (respawn 2.6 с); длинные платформы исчезают медленнее (вариант 2).
- **FindTheButton**: музыка в 4 раза тише (`_src.volume=0.225f`). Пять процедурных synth-треков удалены (вместе с synth-кодом `OnAudioFilterRead`); вместо них в DLL встроены 3 новые песни `song-1.mp3`, `song-2.mp3`, `song-3.mp3` (`UltraGen.csproj`: `EmbeddedResource` → `UltraGen.Assets.song-1/2/3.mp3`), `EnsureEmbeddedTrack` извлекает их в `%TEMP%/UltraGen/`, `LoadMp3Tracks` ставит первыми в плейлист («Песня 1/2/3»), затем опциональные `sound_*.mp3`; стартовый трек `seed % 3`; `TEST-SONG.mp3` больше не встраивается (файл в проекте остался, не используется).
- **MinecraftParkour**: 20 стадий / 19 чекпоинтов — стадии 1–7 (grass/forest/lake/cobble/laser/coop/gold), 12 новых тематических стадий 8–19 (emerald, ice, nether, crimson, mushroom, desert, prismarine, obsidian, slime, honey, sky, void; CP8–CP19), стадия 20 — final gauntlet; валидация `sections.Count == 20`; финиш z≈601.75, top 31.49.
- **Лазеры**: `LaserKit.VerticalGate` опущен — `minOffset=0.18f`, `maxOffset=1.9f`, `halfDepth=0.36f`, `halfHeight=0.55f`; все явные вызовы в Roblox/Minecraft обновлены на `0.18f, 1.9f`.
- **Проверка (headless-харнесс, 8 стадий)**: exit=0, 0 ошибок; RobloxParkour `VALIDATION errors=0` (mazeGrid=9x9, mazeWalls=98, mazePath=30, rimWalkable=0, ch11FallPenalty=5HP); MinecraftParkour `stages=20`, `checkpoints=19`, `errors=0`, `maxGap=2.32`, `maxDy=0.44`, `finishZ=601.75`; Backrooms `lights=27 controlledLights=27 panels=297 exitLight=contained(range2.6, nonemissive)`; FindTheButton `buttons=122 wanted=122 radio=True`; LongRoad `carRange=26.8 wallX=±28.4 treesPerSide=84 laneChanges=20`; TowerOfHell `fallingPlatforms=55 preFall=0.34..0.88`; LavaFloor `anticlimb=walls+doors+gates`; Minefield — 48 предупреждений только `[Loot] no vanilla item prefab found` (Food/Rescue/Bandage), ошибок 0.
- **Сборка**: 0 ошибок, 0 предупреждений; локальная DLL md5 `9519878088f63db0186c14a6b59aa779` (9455616 байт). Свежие JSON харнесса скопированы в `geo_dump/`, бэкап `/tmp/opencode` — в `BACKUP_OPENCODE_TMP_20261221.zip`.

## Что сделано в итерации 6 (2026-12-19) — история

- **Процедурные планировки**: `RobloxParkour` и `MinecraftParkour` полностью сид-процедурные (все платформы/главы/секции/декор от seed плана); `TowerOfHell` — сид-ловушки на этаж (спиннер-ловушка/качающаяся ступень 4..10), blink-зоны 3–5 ступеней, 1–3 движущихся ступени, 4–7 доп. киллбриков, 2–4 киллбрика на лендингах, палитра; `Backrooms` — выход случайно среди дальних BFS-клеток (`layoutSeed = MixSeed(seed, stageIndex, plan.Seed)`); `LongRoad`/`Minefield`/`LavaFloor`/`FindTheButton` — уже сид-процедурные.
- **Кооп-платформы и лазеры в Roblox/Minecraft**: `UltraCoopPlatform` (соло 1, кооп `RequiredFor = clamp(ceil(0.4*P),2,8)`, живой пересчёт по `CurrentRoom.PlayerCount` до 20, хост-авторитетная разблокировка, событие 11, ворота с `ClimbModifierSurface onlySlideDown`); `UltraLaser` + `LaserKit.VerticalGate` (4–5 платформ, вертикальный свип, урон 0.05, локальная проверка `IsMine`, кулдаун 0.9 с).
- **Backrooms блэкауты**: хост планирует первый через 9–18 с, длительность 3.5–6.3 с, следующие +15–29 с, предупреждение 0.85 с (клиентский fallback 1.15 с); событие 12 (`a=2 warning / 1 start b=мс / 0 end`); гаснут все лампы/панели/неон (`roomPanels`), `env.ambient` затемняется (0.26/0.55 dark, 0.62/0.95 warning) и восстанавливается в `OnStageEnd`/`OnDestroy`; `BackroomsRuntime.OnNetEvent` + событие 12 в `ApplyNetStageEvent`.
- **Античит (`AntiCheat.cs`)**: `ModAntiCheat` — только хост в реальной онлайн-комнате, только модовые стадии; 5 кодов (Speed/Fly/Teleport/Noclip/OutOfBounds), стартовый grace 5 с, кулдаун 2.2 с, 3 страйка → `PlayerHandler.Kick`; событие 13 (хост→все, варп/тост только нарушителю); `GraceActor` (событие 15 клиент→хост, `Sender==a`, `AcceptGraceRequest` троттл 0.30 с / clamp 0.25–8 с); фильтр host-only типов (`3,5,7,11,12,13,14`) в `UltraGenPlugin.OnEvent`; `StageResult.maxLegalY` (Tower `towerH+28=156`, Roblox `finish.top+55`, Minecraft `finishTop+45`).
- **Minefield — 5 типов мин**: `MineType { HE, Cluster, Incendiary, Concussion, Fragmentation }`, веса 34/16/17/15/18%, первые 5 — все типы; статы HE 0.28/7.0/20, Cluster 0.22/5.6/18 (+3 вторичных взрыва, событие 14), Incendiary 0.18/6.2/16 (+`Hot 0.35`), Concussion 0.24/7.5/34, Fragmentation 0.34/8.2/24; уникальные палитры/силуэты/камуфляж; мины триггерятся и от предметов в `ItemState.Ground`.
- **LongRoad**: 3–4 машины на полосу (`pairX[lanes,4]`, `carRange=25`), 6 видов `VehicleKind` через `VehicleKit.Vehicle` (Car/SportsCar/Van/Bus/Truck/Motorcycle), веса 30/18/16/10/16/10; `KindDamageMult={1.00,1.18,1.15,1.35,1.28,0.78}`, `KindKnockbackMult={1.00,1.08,1.15,1.45,1.30,0.78}`, подписи урона по типу, 12 цветов.
- **Документация**: создана папка `PEAK-API-docs/` (9 файлов: `README.md` + `01-character-and-movement.md` … `08-gotchas.md`), обновлена под итерацию 6 (события 1, 3–15, античит, кооп, лазеры, мины, блэкауты, `VehicleKit`, процедурная генерация).
- Сборка: 0 ошибок, 0 предупреждений; локальная DLL `307a5495c3a509ab31760afc9598da14` (794624 байт). Игра не запускалась, установленная DLL не тронута.

## Что сделано в итерации 5

- **RobloxParkour**: случайный лабиринт 7×7 (сид из плана), wallhop-башня + `RobloxWallhopRuntime` (стамина ×0.4 при спаме вниз+влево/вправо), урон killbrick 0.025 / spinner 0.05. Пост-CP3 масштабирование (PostCp3Scale=1.16f) увеличивает платформы после 3-го чекпоинта; финальная платформа enlarged для большого хитбокса.
- **Backrooms**: монстр ослаблен (wander 1.65 / chase 3.3 / range 14.5 / catch 1.3 / cooldown 7 / урон 0.18) + LOS/обход стен; два огромных зала (3 клетки), проёмы между залами открыты, внутренние угловые столбы убраны; коробки 7.5 с, ванильная еда `RandomFood` 1–2; огромный эмиссивный вывесной знак `ВЫХОД` с подсветкой, двусторонний и читаемый со всех сторон; планировка рандомизирована от `plan.Seed + stageIndex` — каждый забег новая карта, синхронно у всех.
- **Minefield**: поле 2× (224×304 м), масштаб по `plan.Players` (+22%/игрок), 2 чекпоинта с бинтами (1/игрок/чекпоинт), 2 ворот открываются чекпоинтом (event type 1), малый шанс припасов `LootSpawner`, мины/прикопки светлее (в траве), финишная надпись развёрнута/двусторонняя; спавн лута при полном инвентаре падает на пол под игроком вместо потери.
- **LavaFloor**: коридорная сетка 2×5 м с 1–5 поворотами, длина 305–605 м; 4 чекпоинта в комнатах с воротами (открываются по последовательности: чекпоинт 1→врата 1, чекпоинт 2→врата 2 и т.д., без всех 4 дальше/к финишу не пройти); лава с ущербом 2:1 (fire/HP), `AddStatus(Hot, fire)` + `AddStatus(Injury, hp)` с FX/toast; лава behaves like vanilla (heat every 0.5s, upward force `Vector3.up*80`, extra drag 0.8f, `sinceGrounded=0`); ускорение: first delay 11s, event length 9s, between events 19s;Layout: 3-5 turns, 6 legs, alternating turn directions prevent self-crossing; 4 checkpoint rooms with gates; lengthened route.
- **TowerOfHell**: башня в 2× раза выше (16 этажей × 16 ступеней, towerH ~128), центральная колонна с `onlySlideDown=true`; только на Tower of Hell удвоенный урон: killbrick 0.05, spinner 0.10; killzone top −2.0, abyss top −5.0, `fallLimitY=-2.2` + LateUpdate-варп; мигающие платформы 2.2/1.9 с; логирование параметров башни/чекпоинтов/костра.
- **FindTheButton**: кнопок уменьшено в 1.3× (`rng.Next(254,386) * plan.Players`); процедурная музыка + mp3 из `plugins/UltraGen/sound_(ID).mp3` (сканирование, numeric sort, loops, F7/E переключение); толкаемые ящики 50/50: либо лут, либо пусто; радио 5 треков 185–280 с, F7 — следующий трек, E локальное вкл/выкл, синк event 10.
- **Train Tunnels → Minecraft Parkour**: Train Tunnels удален из ротации/сборки; заменен на Minecraft-паркур по блокам (процедурные пиксельные блоки: трава/земля/камень/дерево). 11 секций с чекпоинтами, 3 чекпоинта, мигающие/движущиеся платформы, вода, невидимые границы, финишный костер. Слот стадии сохранен, синхронизация — через план. stage index 7.

## Глобально

- event-каналы 173/174/175 + 5–20 (ящики, толкаемые ящики, бинты, радио, руда, Gingerbread 19/20); `RunPlan.Players` в плане v2 (v1 совместим); VFX/эмбиент/музыка/радио.
- Сборка: `dotnet build -c Release --nologo` — 0 ошибок, 0 предупреждений; актуальная локальная DLL итерации 10 — md5 `8ab090a62093733033847fa2578e72cc`, 20 819 968 байт, НЕ задеплоена.
- `PLAN.md`/`STATUS.md`/`OPENCODE.md` обновлены под итерацию 10; актуальное состояние — в разделе «Что сделано в итерации 10».
- Живой тест пользователем (игру не запускал Assistant).

## Следующий шаг

- Пользователь копирует свежую DLL итерации 10 (`bin/Release/UltraGen.dll`, md5 `8ab090a62093733033847fa2578e72cc`, 20 819 968 байт) в `PEAK/BepInEx/plugins/UltraGen.dll` и тестирует «Пряничный домик»: люк/подвал, отсутствие мороза в доме/крыльце, длину и видимость побега, радио (5 песен), новые текстуры стен, цикл метели 11/9/19 и силу мороза 1.25; заодно можно перепроверить кооп/лабиринт/главы 14–17 RobloxParkour, трафик LongRoad, монстра Backrooms, лут LavaFloor, яблоки TowerOfHell, статую FindTheButton, 35 стадий/руду MinecraftParkour. Игру не запускать без явной команды; установленную DLL (итерация 9, `5cae...`) не перезаписывать без команды.
- После теста — хотфиксы при необходимости; затем восстановление оригинальных плагинов.

### Итерация 12 — Режим Combo и кнопки в стиле PEAK
- Добавлен `RunMode.Combo = 5` (`Plan.cs`, `UltraGenPlugin.cs`, `UltraGenUI.cs`, `lang/{ru,en,es}.json`, 97 ключей 100% parity): старт всегда `Shore` (`slot 0`), середина — перемешанные ванильные сегменты `1..4` (`Tropics/Roots`, `Alpine/Mesa`, `Caldera`, `TheKiln`) + все 10 модовых локаций, финал всегда `Peak` (`slot 5`, `Вершина`).
- `UltraRunController.cs`: для `slot == 5` вызывается `MapHandler.ForceEnablePeak()`, спавн с fallback на `respawnThePeak`, резервный `_customCampfire` при отсутствии костра в сегменте (`TheKiln`/`Peak`), динамические имена биомов через `seg.biome`.
- `UltraGenUI.cs`: чистый Unity uGUI, процедурные 9-slice скруглённые спрайты, тёплая палитра PEAK (янтарь/пергамент, тёмная обводка `Outline`, нижняя тень `Shadow`).
- Сборка: `0 Warning(s) 0 Error(s)`, `UltraGen.dll`: `22296576` байт, MD5 `b113ed60fdff5e29fb15ff1e5cc7ea6a`.

### Итерация 12b — Нативные ассеты кнопок PEAK
- `UltraGenUI.cs` извлекает реальные ассеты кнопок из игры в рантайме (`GUIManager.instance.pauseMenuMainPage`: `m_resumeButton`, `m_settingsButton`, `m_confirmOkButton`; `boardingPass`: `startGameButton`, `customRunButton`, `closeButton`; fallback через `Resources.FindObjectsOfTypeAll<Button>()` с приоритетом `NicksButtonSFX` / `ButtonHoverFeedback` / `Sliced`).
- Копируются `Sprite`, `Image.Type`, `pixelsPerUnitMultiplier`, `Material`, `Color`, `Selectable.Transition`, `ColorBlock`, `SpriteState`, плюс `NicksButtonSFX` (`sfxClick`/`sfxHover`) и `ButtonHoverFeedback` (hover-масштаб).
- Процедурный 9-slice спрайт остаётся только как временный fallback до загрузки UI игры.
- Сборка: `0 Warning(s) 0 Error(s)`, `UltraGen.dll`: `22301696` байт, MD5 `9d9d87fee343d347edcbea5debd3e9df`.

### Итерация 12c — Instant Start и строгий контроль хоста
- Добавлена кнопка `Instant Start` в футер меню F4 (`UltraGenUI.cs`), запускающая забег в выбранном режиме через `BoardingPass.StartGame()` (fallback: `AirportCheckInKiosk.StartGame(0)`).
- `Plugin.CanHostControlLobby()` проверяет `PhotonNetwork.OfflineMode`, `InRoom && !IsMasterClient` и `NetCode.Session.IsConnectedAndReady && !IsHost`.
- Не-хосты видят кнопки режимов, выбора одиночной локации, `Instant Start` и галочку `BoardingPass` отключёнными и затемнёнными с бейджем `(только хост)`; обработчики `SetModeConfig`, `SetSingleStageConfig`, `SetCustomAllInOne` и `TryInstantStart` дополнительно отклоняют вызовы от не-хостов.
- Локализация `ru/en/es.json`: 101 ключ (100% parity).
- Сборка: `0 Warning(s) 0 Error(s)`, `UltraGen.dll`: `22305792` байт, MD5 `30fb10be0abbae9f5e595a830f7c85dd`.

### Итерация 12d — Аудит и защита Photon OnEvent
- Закрыты 5 уязвимостей в `UltraGenPlugin.OnEvent`:
  1. `EventPlan` (172) теперь принимается только от `MasterClient`.
  2. `EventSyncStage` (173) теперь принимается только от `MasterClient`.
  3. `type == 1` (результаты кнопок/стадий) добавлен в `hostOnly`.
  4. `type == 17` при `b != 0` (широковещательная добыча руды) добавлен в `hostOnly`.
  5. `type == 9` (запрос бинта) теперь проверяет `senderActor == a` (как и `type == 15`), чтобы клиент не мог подменить чужой `actorId`; все клиентские запросы (`4,6,8,9,15,16,17(b==0),20`) на не-хостах отбрасываются сразу в `OnEvent`.
- Сборка: `0 Warning(s) 0 Error(s)`, `UltraGen.dll`: `22306816` байт, MD5 `ae4abbf1b4d9a9283176444384f3324b`.

### Итерация 12e — Фикс размера и перетаскивания меню F4
- Исправлена причина гигантских строк (по 100px каждая): у `VerticalLayoutGroup` было `childControlHeight = false`, поэтому `LayoutElement.preferredHeight` игнорировался. Включено `childControlHeight = true`, в `CreateLayoutChild` добавлены `rt.sizeDelta.y = height` и `le.flexibleHeight = 0f`.
- Окно сделано компактным (`740×565` в обычных режимах, `740×715` в режиме `Одна локация`), все 6 режимов, подсказка/сетка, описание и футер (`Instant Start` + `Закрыть`) помещаются целиком.
- Добавлено перетаскивание окна за шапку (`UltraGenWindowDrag : IBeginDragHandler, IDragHandler`) с ограничением по краям экрана.
- Исправлена кнопка `×` (не растягиваются не-`Sliced` иконки игры поверх текста).
- Сборка: `0 Warning(s) 0 Error(s)`, `UltraGen.dll`: `22308352` байт, MD5 `43b059eeacfc750cbcf321795de1860a`.

### Итерация 13 — Крупный пакет баланса, LookAt и фиксов
- `UltraGenUI.cs`: тёмный контрастный текст на светлых нативных кнопках PEAK; живая строка `LookAt: (X, Y, Z) | object` с кнопкой `Copy`; HUD `RedLightGreenLight` по центру сверху.
- `UltraGenPlugin.cs`: `TryInstantStart` ищет `AirportCheckInKiosk` (включая inactive) с текущим `_ascentIndex` и логирует сцену; вызывает `UpdateLookAtCoords()` пока открыто F4.
- `UltraRunController.cs` + `Components.cs`: урон монстра в `Backrooms` снижен (`18 -> 13 HP`); в `UltraMine` добавлен proximity-триггер в `Update()` и лог взрыва; флаги `IsMinecraftParkourStage` / `IsRedLightGreenLightStage`; точный вывод `-7.5 HP`.
- `Patches.cs`: отключён ванильный урон от падения (`CharacterMovement.CheckFallDamage`) только на `MinecraftParkour`.
- `Builders/FindTheButton.cs`: ровно `150 * players` кнопок (снят потолок 700).
- `Builders/TowerOfHell.cs`: жёсткий лимит `MaxBlinkPlatforms = 4` на всю башню.
- `song-4.mp3`: усилен в `1.5x` (+3.52 dB) через `ffmpeg` с мягким лимитером.
- `BuildKit.cs`: `AncientStatue` сначала клонирует ванильный `Peak.ScoutStatue` (без `PhotonView` и скриптов интеракции), с fallback на процедурную статую.
- `Builders/MinecraftParkour.cs`: добыча руды — изумруд/алмаз `15s`, уголь/редстоун `10s`, остальные `7.5s`; усложнены нео-прыжки; `fallDamage = 0.075f` (`-7.5 HP`).
- `Builders/GingerbreadHouse.cs` + `GingerbreadRuntime.cs`: подход через бурю продлён в ~12× (`spawn z = -432`), длинный побег (`GZ = 420`) с укрытиями и фонарями; радио перенесено внутрь дома (`x=2, z=14.5`); убрано авто-открытие подвала при запуске генератора; Мазеллов: `chaseSpeed = 2.85`, `attackCooldown = 4.0s`, проверка высоты `|dy| <= 2.2`; расширен проход на 2-й этаж (`StairShaftWallE` урезана до перил).
- `Builders/RedLightGreenLight.cs`: жёлтый `0.66s`, урон `12.5 HP` (15% шанс `25 HP`), аудио-сигналы `sfx_rlgl_green/yellow/red.wav`.
- Сборка: `0 Warning(s) 0 Error(s)`, `UltraGen.dll`: `22417920` байт, MD5 `23021e8b96f5d9998a6d304158a13517`.

### Итерация 13b — Радио в лобби (-6.44, 1.12, 80)
- `UltraGenPlugin.cs`: добавлен `TrySpawnLobbyRadio(Scene)` при загрузке не-`Level_` сцен с `AirportCheckInKiosk` — спавнит `UltraRadio` в точке `(-6.44, 1.12, 80)` (`yaw = 0`, `layer = Kit.MapLayer`, защита от дублей через `_lobbyRadioRoot`).
- Сборка: `0 Warning(s) 0 Error(s)`, `UltraGen.dll`: `22418432` байт, MD5 `9f4bd1b14106515e5f9b1c46a3e164c5`.

### Итерация 13c — Фикс урона через AddStatus(ignoreInvincibility) и тест без song-4.mp3
- `UltraRunController.cs`: `DamageLocalCharacter` переведён на `CharacterAfflictions.AddStatus(Injury, amount, fromRPC: false, playEffects: true, notify: true, ignoreInvincibility: true)` с fallback на `SetStatus` и подробным логом `before/after/added` для диагностики мин.
- `UltraGen.csproj`: временно исключён `song-4.mp3` (`Exclude="song-4.mp3"`, файл сохранён в папке) для теста автоподхвата `song-1`, `song-2`, `song-3`, `song-5` через `Music.cs` (`DiscoverEmbeddedTracks`).
- Сборка: `0 Warning(s) 0 Error(s)`, `UltraGen.dll`: `18049536` байт, MD5 `2b154adf82be711547fb4005373ede2d`.
