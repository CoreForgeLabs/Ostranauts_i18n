# Карта движка: Ostranauts ↔ OstraI18n

Документ отвечает на вопрос «куда смотреть, если строка не перевелась». Он описывает
**только устройство**: где мод цепляется за игру, что куда кладёт, что уже мертво.
Правила языка — в [GRAMMAR_RULES.md](GRAMMAR_RULES.md), результаты аудита —
в [ОТЧЁТ.md](../../ПРАВКА/_аудит/ОТЧЁТ.md). Правило поддержки: меняешь код или
состав пака — правишь этот файл тем же коммитом.

## 1. Что с чем стыкуется

| слой | версия |
| --- | --- |
| игра | Unity **6000.3.27**, сборка логики — `Assembly-CSharp.dll` |
| загрузчик | BepInEx **5.4.23.5** (`Release_v5`) и **6** (`Release_v6`) — две сборки из одного исходника (DLL не побайтово идентичны: 233 472 и 233 984 Б) |
| патчи | HarmonyX (`new Harmony(GUID)`, 47 патчей основной таблицы + 27 точечных хуков в 12 классах — `.Patch(` вне `Plugin.cs`) |
| мод | `plugin/OstraI18n` (netstandard2.1) + `core/OstraI18n.Core` (чистая логика, тестируется без Unity) |

Исходники: `plugin/OstraI18n/*.cs` (28 файлов), `core/OstraI18n.Core/*.cs` (20).
Данные пака: `langs/<код>/`, каталоги подмены литералов: `catalog/` в корне репозитория.
Сборка релиза: `build_release.py` в корне (не `tools/build_release.py` — тот устарел и в архиве).

## 2. Порядок загрузки (`Plugin.Awake`)

Порядок обязателен: каждый следующий шаг читает то, что подготовил предыдущий.

1. `AutoLoadSave.Start` — сервисный автозагрузка по флагу `autoload.flag` (работает даже при выключенном моде).
2. `LangPack.Load(DataDir, Language, FormalYou)` — чтение пака. Ошибка здесь выключает мод целиком.
3. `PatchRunner.ApplyAll` — 47 патчей (см. §3). Отсутствующий метод игры = `MISSING … patch skipped, vanilla kept`, мод продолжает работать.
4. `VersionGuard` — SHA1 от `Assembly-CSharp.dll` в `last_hash.txt`; смена хэша = предупреждение (игра обновилась).
5. `I18n.Init` → `LiteralPatcher` (если в `catalog/literals.json` есть approved-записи) → `PrefabBinder`.
6. `ContentOverlay.Init` — вешает префикс на `DataHandler.AllPostLoadAsync`; сама применяется позже, когда игра построит словари.
7. `ManualAssets.Init`, `ImagePatcher.Init`, `TransitLabels.Init`, `MenuLanguageAstronaut.Init`.
8. `FontManager.Init` приезжает из `MenuLanguageAstronaut`/`Patches` уже после готовности TMP: грузит шрифты пака, включает `FontCoverage`, `UiStrings`, `UiStrings.InitPrefabText`.
9. При `Diagnostics = true` — фоновый поток `Orchestrator` с самотестами (см. §11).

## 3. Точки перехвата в игре

### 3.1. Основная таблица (`Plugin.cs`, `PatchRunner.ApplyAllCore`)

| цель игры | хук | зачем |
| --- | --- | --- |
| `Localisation.Get` | postfix | главный словарь игры: подстановка `strings.json` по ключу |
| `DataHandler.UnpackTokens` | postfix | до-разбор токенов в описаниях предметов/условий |
| `DataHandler.PrepareToken` | prefix | сахар `[us@у]`: падеж подставляется до ванильного разбора (иначе `@` выкидывается как «token made without output») |
| `GrammarUtils.Verb` | prefix | формы глаголов из `verbs.json` |
| `GrammarUtils.AttemptSubstitution` | prefix | подстановка токенов до ванильной логики |
| `GrammarUtils.GetInflectedString` | prefix + postfix | единственный метод, возвращающий готовую строку: сюда вешаются текстовые правила пака |
| `GrammarUtils.AttemptProperName` | prefix | имена собственные: `named_forms.json`, `morph_rules.json` |
| `DataHandler.GetString` | postfix | вторая дверь к строкам (часть UI идёт мимо `Localisation.Get`) |
| `TMPro.TMP_Settings.get_instance` | postfix | подмена шрифта TMP на пак-шрифт |
| `GUIDuties.SetCrew`, `GUIChargenBody.Awake` | postfix | подписи в окне распределения обязанностей и в создании персонажа |
| `GUIData.Init` | postfix | инициализация словарей UI |
| `Objective.MakeTutorialObjective` | postfix | заголовки/описания целей, которые игра пишет кодом |
| `ObjectivePanel.CompleteObjective / SetData / RefreshText`, `ObjectivePlotPanel.SetData` | postfix | панель целей |
| `ShipBroker.DerelictShipEntry.SetData` | postfix | карточка брошенного корабля у брокера |
| `MFD.MFDPage.UpdateDisplay`, `MFD.GUIMFDDisplay.ShowMenu` | prefix/postfix | MFD-экраны (Title/Left/Right) |
| `NavStation.NavModBase.Start`, `NavStation.GUIMessageDisplay.PreSetup/Update/AddMessage` | postfix/prefix | навигационная станция и лента сообщений |
| `ShipMarket.GetMarketDescription` | postfix | описание рынка |
| `Core.Tutorials.RestoreNavStation.OnQuickActionButton` | postfix | кнопка быстрого действия в туториале |
| `ObjectiveTracker.LoadObjectives` | postfix | загрузка целей из сейва |
| `Interaction.ApplyEffects` | prefix + postfix | тексты последствий взаимодействий |
| `Interaction.FailReasons` | postfix | причины отказа |
| `Ledger.RecordTransaction` | prefix | проводки в журнале |
| `GUIPAXIntro.Show`, `GUIChargenCareer.PageEvent` | postfix | вступление и карьерные страницы |
| `GUIRosterRow.SetOwner` | postfix | строка росписи экипажа |
| `Ship.LogGetHeader`, `ShipStatus.PrintStatus` | postfix | судовой журнал и статус |
| `GUITooltip2.SetToolTip` / `SetToolTip_1` | prefix | подсказки (обе перегрузки) |
| `GUITooltip.TooltipTextFormat4` | postfix | форматирование подсказок |
| `GUIPDA.ShowJobPaintUI` | postfix | покраска корпуса в ПДА |
| `CondOwner.AddCO / DropCO / LogMessage` | prefix/postfix | сообщения о состояниях (в них живут `[us]/[them]`) |
| `GUIReactor.Awake`, `GUISaveIndicator.EstablishSave/Reset` | postfix | индикатор сохранения |
| `GUIGameCredits.Init` | postfix | титры — текст берётся из `data/credits.json` выбранного языка |

### 3.2. Хуки вне таблицы (в своих классах)

| цель | файл | назначение |
| --- | --- | --- |
| `DataHandler.AllPostLoadAsync` | `ContentOverlay.cs`, `ManualAssets.cs` | оверлей данных **до** построения словоформ |
| `DataHandler.LoadPNG`, `DataHandler.Init`, `MainMenu.Init` | `ImagePatcher.cs` | подмена картинок до первого кадра |
| `GUIManual.Init`, `GUIManual.SetPage(string)`, `SetPage(int)`, `Application.OpenURL` | `ManualAssets.cs` | страницы мануалов и ссылки внутри них |
| `JsonTransitConnection.get_strLabelNameOptional`, `GUITransitOKLG.SetData`, `GUITransit.SetData` | `TransitLabels.cs` | подписи транзитных соединений |
| `TMP_Text.SetText`, `set_text`, `TMP_Text.OnEnable`, `UI.Text.OnEnable` | `UiStrings.cs` | перевод текста, который игра пишет кодом (`uiText`/`uiTemplates`) |
| `MathUtils.GetDurationFromS` | `UiStrings.cs` | postfix `DurationPostfix`: готовые сроки `2m 40s`, `7d 19h 47m` → `2 мин 40 с`, `7 дн 19 ч 47 мин` (киоски заказов, ETA, время рейса, питание, наработка) |
| то же (`SetText`/`set_text`) | `FontCoverage.cs` | шрифт целиком, если глифы отсутствуют |
| `MaskableGraphic.OnEnable` | `PrefabBinder.cs` | привязка префабов из `catalog/prefabs.json` |
| методы из `catalog/literals.json` | `LiteralPatcher.cs` | IL-транспайлер: `ldstr` → `I18n.Get(ключ)` |

## 4. Контент-оверлей: данные игры без копирования файлов

Принципиальное решение: **ничего не пишется в `StreamingAssets`**. Мод ждёт, пока игра
загрузит свои JSON, и подменяет значения **полей уже загруженных объектов**.

- Таблица `overlay.categoryToField` в `pack.json` (25 категорий) переводит папку игры в
  имя публичного статического словаря `DataHandler`.
- Таблица `overlay.translatableFields` (22 поля) — белый список: `strTitle`, `strDesc`,
  `strTooltip`, `strNameFriendly`, `strNameShort`, `strFriendlyName`, `strArticleBody`,
  `strArticleTitle`, `strNodeLabel`, `strBody`, `strDescription`,
  `strRequirementDescription`, `strFriendlyDescription`, `description`,
  `strTutorialKey`, `strColonyName`, `strMetonym`, `designation`, `model`, `make`,
  `origin`, `aPhaseTitles`.
- Файл пака: `langs/<код>/data/<категория с «/»→«_»>.json`; внутри — `id` → объект с переводимыми полями.
- Применение (`ContentOverlay.ApplyCategory`): id должен существовать в словаре игры,
  иначе это **сирота** (счётчик + имя в лог). Поле ставится только если оно есть,
  публичное и доступно на запись; `string` и `string[]` — единственные поддерживаемые типы.
  **Полей-полей (public field) применить нельзя, только свойства** — из-за этого
  категории вроде `guipropmaps` в оверлей не входят.
- После применения: `ApplyNameLists` (списки имён) и `RebuildInflections`
  (повторно `UnpackTokens`, `PrepareConditionDescriptions`, `PrepareInteractionInflections`),
  затем сверка `Applied` с `langs/<код>/baseline.json` (падение ниже 90 % — предупреждение).

### 4.1. Категории

| категория игры | словарь `DataHandler` | файл данных | записей в `langs/ru/data/` |
| --- | --- | --- | --- |
| `interactions` | `dictInteractions` | `interactions.json` | 6283 |
| `careers` | `dictCareers` | `careers.json` | 12 |
| `conditions` | `dictConds` | `conditions.json` | 3862 |
| `pda_apps` | `dictPDAAppIcons` | `pda_apps.json` | 20 |
| `cooverlays` | `dictCOOverlays` | `cooverlays.json` | 1303 |
| `condowners` | `dictCOs` | `condowners.json` | 1153 |
| `ledgerdefs` | `dictLedgerDefs` | `ledgerdefs.json` | 151 |
| `pledges` | `dictPledges` | `pledges.json` | 146 |
| `slots` | `dictSlots` | `slots.json` | 107 |
| `headlines` | `dictHeadlines` | `headlines.json` | 43 |
| `plots` | `dictPlots` | `plots.json` | 40 |
| `market/CoCollections` | `dictSupersTemp` | `market_CoCollections.json` | 28 |
| `ads` | `dictAds` | `ads.json` | 27 |
| `rooms` | `dictRoomSpecsTemp` | `rooms.json` | 18 |
| `jobitems` | `dictJobitems` | `jobitems.json` | 12 |
| `racing/tracks` | `dictRaceTracks` | `racing_tracks.json` | 8 |
| `context` | `dictContext` | `context.json` | 9 |
| `racing/leagues` | `dictRacingLeagues` | `racing_leagues.json` | 5 |
| `info` | `dictInfoNodes` | `info.json` | 68 |
| `market/Production` | `dictProductionMaps` | `market_Production.json` | 239 |
| `tips` | `dictTips` | `tips.json` | 23 |
| `attackmodes/coAttacks` | `dictAModes` | `attackmodes_coAttacks.json` | 97 |
| `attackmodes/shipAttacks` | `dictShipAttacks` | **файла нет** — категория объявлена, но пуста | — |
| `ships` | `dictShips` | `ships.json` | 219 |
| `homeworlds` | `dictHomeworlds` | `homeworlds.json` | 21 |

Встроенный дефолт кода (`DefaultCategoryToField`) содержит ещё `installables → dictInstallables`;
в `pack.json` его нет, и это осознанно (см. §12). Файлы данных вне оверлея:
`credits.json` (титры), `transit_labels.json` (транзит), `tutorial_objectives.json`
(мёртв, см. §12), `glossary.json` (справочник терминов для людей и валидаторов,
игра его не читает), `retry_queue.json` и `test_interactions.json` — рабочие файлы пайплайна.

### 4.1.1. Environment-карты: отдельный слой (`EnvironmentOverlay.cs`)

`blueprints/environments/environments.json` — не плоский словарь, а 20 карт, у каждой
массив `aEntities[]`. Имя объекта (`aEntities[].strName`) — это не id, а **готовый текст**:
`AIShipManager.cs:2358-2364` кладёт его в `Ship.publicName` (иначе берёт
`DataHandler.GetShipName()`), а `strShipName` там же — идентификатор класса корабля.
Видят его списки целей, работы и транзит, поэтому «Freight Dock» и «Nav Buoy» были
заметной английской строкой посреди русского интерфейса.

Общий оверлей эту категорию не берёт: `ApplyCategory` умеет менять только поля самой
записи словаря. Поэтому отдельный слой:

- файл пака — `langs/<код>/data/environments.json`, формат
  `{ "entityNames": { "<английское имя>": "<русское имя>" } }`;
- ключ — именно английское имя, а не индекс массива (индексы зависят от версии игры и
  модов, имя стабильно); нет ключа — имя остаётся как есть, ничего не ломается;
- вызывается из `ContentOverlay.Apply` **до** `ApplyNameLists`/`RebuildInflections`;
- в лог пишется `environment-оверлей: переименовано объектов N из M (ключей K)`, а ключи,
  не совпавшие ни с одним объектом, выводятся отдельным предупреждением — это сигнал,
  что игра переименовала объект и перевод перестал применяться;
- `strShipName` не трогается (идентификатор класса), `strDescription` карты — тоже
  (заметки разработчика для сборки карт, игра их не показывает).

Проверка: `tools/validate_content_overlay.py` (функция `validate_environments`) сверяет
ключи с текущими данными игры, требует кириллицу и отсутствие токенов/латиницы.
Категория помечена в валидаторе как `CODE_APPLIED` — применяется своим слоем, а не по
`pack.json`.

### 4.2. Списки имён

`names_first.json`, `names_last.json`, `names_full.json`, `names_robots.json`,
`names_ship*` — кладутся в соответствующие словари игры построчно (`LoadSimpleNameList`);
формат «имя, род» или просто «имя». Именно эти словари кормят `AttemptProperName`
при склонении имён NPC.

## 5. Грамматика: путь строки

```
Localisation.Get / DataHandler.GetString
        │  strings.json: ключ → русская строка с токенами [us] [is] [has] <verb:…> <nom|…>…
        ▼
GrammarUtils.GetInflectedString  ← prefix: текстовые правила пака (предлоги, пунктуация)
        │                       ← postfix: чистка результата
        ▼
UnpackTokens → PrepareToken (prefix @-сахар) → AttemptSubstitution/Verb (prefix)
        ▼
AttemptProperName (prefix) → named_forms.json → morph_rules.json → NounFallback (core)
```

Слои: `TokenResolver`, `PronounForms`, `PrepositionCase`, `PrepositionRules`,
`WrittenPreposition`, `VerbModifiers`, `TextNormalizer`, `PluralRule`, `MorphRules`,
`NounFallback`, `PhraseAgreement`, `GrammarPack`, `PackLoader` — всё в `core/OstraI18n.Core`, без Unity.

### 5.0. Имена собственные: пословное склонение

Игра отдаёт имя NPC одной строкой («Спенсер Лове»), а суффиксное правило работает по
последнему слову -- без отдельной ветки выходило «к Спенсер Ловю». Поэтому:

- в `morph_rules.json` правило может быть помечено `"proper": true` (действует
  только в контексте имени) и `"indeclinable": true` (форма равна исходному слову).
  Так фамилии на -е/-и/-о/-у/-э/-ю (Лове, Гюго, Шоу, Верди) перестали склоняться, а
  нарицательные с теми же окончаниями склоняются как прежде (море → морю);
- `TokenResolver.Resolve(..., properName: true)` при имени из нескольких слов склоняет
  слова по отдельности (`DeclinePhrase`): «к Спенсеру Лове»;
- вызовы из `Patches.cs` передают `properName = animate`, то есть пословное
  склонение включается для людей и роботов, но не для кораблей и станций;
- **адъективная фраза не склоняется вовсе.** 23 из 24 имён роботов и примерно половина
  названий кораблей -- прилагательное + существительное («Космический страж», «Стальная
  шкура»). Правил словоизменения прилагательных в `morph_rules.json` нет, поэтому
  пословное склонение давало мусор («Космическия стража»); теперь такая фраза целиком
  остаётся в именительном. Одиночное прилагательное отдаётся `NounFallback`, и только
  если он отказался -- остаётся как есть;
- **частицы, титулы, сокращения не склоняются никогда**: `pack.json -> nameParticles`
  (миссис, мисс, мистер, фон, ван, дер, сэр, доктор, Мл.), плюс любое слово с точкой на
  конце. Живой случай -- `NAME_EMBELLISH_SUFFIX2 = "Мл."`, который игра приклеивает
  к фамилии (`DataHandler.cs:2119-2121`);
- **правило `indeclinable` действует только для слова с заглавной буквы**, иначе оно
  морозило нарицательные («море» в дательном оставалось «море»);
- **отказ не считается промахом.** `WordOutcome` различает «форма получена»,
  «осознанный отказ» и «промах»; `MissCount` считает только третье, поэтому метрика
  промахов не засоряется названиями кораблей и адъективными именами;
- **одна дорога склонения.** `ResolvePhrase` (путь тегов `<gen>`/`<dat>`) делегирует в
  ядро: раньше он звал `Resolve` без `properName` и давал «Спенсера Ловя» там, где
  основной путь давал «Спенсера Лове».

- **согласование фразы** -- `PhraseAgreement.TryAgree` (ядро, вызывается из
  `TokenResolver` после `NounFallback`). Два образца, которые можно доказать:
  P1 -- 1-3 слова, все кроме последнего прилагательное или причастие в именительном,
  последнее -- существительное («Космический страж» → «Космического стража»);
  P2 -- главное существительное + зависимое в родительном без предлога
  («Горизонт Проксимы» → «Горизонта Проксимы»). Любое нераспознанное слово, частица,
  число, латиница, запятая, тире или предлог -- отказ: фраза остаётся в именительном,
  и это не промах (считается `FallbackCount`, а не `MissCount`). Само словоизменение --
  `NounFallback.TryDeclineAdjective` / `TryDeclineNoun` (род известен из окончания).

- **аббревиатура регистр не теряет.** Регистр имени в середине фразы ставит игровой
  `GrammarUtils.SetCase`, а он опускает первую букву безусловно. Короткое имя предмета
  «ТВ», «КПК», «ПРО», «ЗАК», «РИТЭГ» (26 записей в `condowners.json`) превращались в
  «тВ», «кПК», «пРО»: например, «Вы завершаете переключение на канал новостей на тВ».
  Имена неодушевлённых сущностей теперь идут через `Patches.CaseEntityText`, а он
  спрашивает `Core.TextCase.IsAcronymWord`: первое слово из двух и более букв целиком
  заглавными -- строка возвращается как есть, иначе вызывается игровой `SetCase`.
  Правило живёт в ядре, потому что это язык, а не данные, и покрыто тестами
  (`ТВ`, `КПК-2`, `ТВ Renbao` -- аббревиатуры; `Карта данных`, одиночная `Я` -- нет).
  Действует только на путь `AppendEntityText`: собственные имена и так не опускаются,
  а обычные названия предметов по-прежнему получают строчную в середине фразы.
- **и вторая половина того же правила: пост-проход по готовой строке.**
  `Core.TextCase.RestoreAcronymCase` вызывается **последним** шагом
  `Patches.GetInflectedStringPostfix` (`CollapseDoubleNegation` → `NumeralAgreement.Agree` →
  `TextNormalizer.Normalize` → `RestoreAcronymCase`). Это нужно потому, что первая буква
  опускается не только игровым `SetCase`, но и префиксами подстановки, а значение токена
  между `PrepareToken` и колбэком вывода нигде не хранится: восстановить регистр «там, где
  потеряли» нельзя, поэтому проверка идёт по строке. Аббревиатура = две и более буквы, первая
  строчная, остальные заглавные (`«…на тВ» → «…на ТВ»`); `iPhone`, `eBay`, одиночная «я» не
  трогаются. Тесты ядра: `TextCase.RestoreAcronymCase`.

Известные ограничения: родительный множественного у прилагательных не выводится
(«Громовые аплодисменты» остаются в именительном); одушевлённость главного слова берётся
только из признака сущности (корабли неодушевлённые -- винительный = именительный, это
верно); три и более слова с главным прилагательным («Титановый белый») не согласуются;
имя, у которого последнее слово уже в родительном («Оракул Ориона»), склоняется по нему.

Данные: `strings.json` (3137 ключей), `verbs.json` (541 парадигм + служебный `_comment`), `named_forms.json` (1777), `morph_rules.json` (10 правил), `cond_names.json` (1981), `pack.json` (`pronounCategories` 26, `cases` 6, `prepCases` 28, `you`, `adjStems`, `animateConds`, `numeralNouns`, `motionVerbs`, `prepVariants`, `dualPrepCases`, `nameParticles`).

Карта подписей состояний (`cond_names.json`, 1981 пара «английское имя → русское»)
генерируется `tools/gen_cond_names.py`: берётся ванильное `data/conditions/*.json`,
поле `strNameFriendly` у записи с `strName` = идентификатор, а перевод -- из
`langs/ru/data/conditions.json[<идентификатор>].strNameFriendly`. Матчинг по
идентификатору, а не по тексту: одно и то же имя («Shy») бывает у разных состояний
с разными переводами и наоборот. Поверх автогенерации накладывается
`tools/cond_names_overrides.json` (189 ручных правок: форматы «Завершено:»,
«Найдено улик N», склонения, ё) -- БЕЗ него перегенерация откатывает полировку,
это проверено на практике. Порядок: карта из данных → overrides → запись.
Формат файла в репозитории: UTF-8 без BOM, LF, `indent=2`, ключи в порядке
генерации, без завершающего перевода строки; генератор держит его байт-в-байт
(проверка идемпотентности: прогон подряд даёт 0 различий). Если правится
русская подпись состояния -- правится `langs/ru/data/conditions.json` (источник),
а не отполированный `cond_names.json`; ручная правка поверх генерации -- в overrides.

Фонетические варианты предлогов (`о/об/обо`, `с/со`, `к/ко`, `в/во`, `из/изо`) живут ЦЕЛИКОМ
в данных: `prepVariants` перечисляет литеральные НАЧАЛА следующего слова,
первое совпадение выигрывает, длинные формы обязаны стоять перед короткими.
Алгоритм (`Core.PrepositionVariant`) ничего не знает о русской фонетике, поэтому
список начал -- ответственность пака: у «с» их двадцать (мн, вс, ст, зл, шк, жд,
чл, сн, зв, жм, св, ск, сп, см, сл, ср, сф, сц, сх, шв) и покрывают они ровно
+два условия: «с/з + согласная» и «мн/вс». Начала `со` в списке нет намеренно --
иначе «с собой» превращалось бы в «со собой». Практика: если в строке написано
«с своим» или «с страхом», это НЕ ошибка движка, а пропуск в списке начал.
Правило применяется к готовой строке (`Core.TextNormalizer.ApplyEuphony`),
поэтому работает и в тексте без токенов; тесты ядра закрепляют оба края.
### 5.2. Журнал и лог-сообщения

Порядок обработки строки лога: точное совпадение по `strings.json` →
`ApplyLogTemplates` (`_logSentencePatterns` в `Patches.cs`, затем `pack.json→logTemplates`,
оба через `ProcessI18nTags`) → `ApplyStringFragments` (обычный `string.Replace`,
**токены в значениях фрагментов не раскрываются**) → пост-проход « no longer ».
Практический вывод: в шаблон можно ставить токены, во фрагмент — нельзя.

### 5.3. Падеж дополнения от глагола (`Core.WrittenVerb`)

В английском объект не отличается от субъекта формой слова, поэтому в шаблонах
вида `[us] [calms] [them]` падежа нет — токен голый. По-русски падеж обязан
задать глагол, стоящий в уже собранном тексте перед дополнением:

- `LangPack.VerbGovernments` — форма глагола (нижний регистр) → падеж. Строится на
  загрузке пака из `verbs.json` (`present`/`past`/`imp`, 1791 форма), по умолчанию
  винительный; поле `"case"` у глагола переопределяет падеж (`"dat"`, `"ins"`).
- `LangPack.InfinitiveCases` — `pack.json -> verbInfinitiveCases`, 120 инфинитивов
  из шаблонов («установить», «разобрать», «починить» …). Нужна отдельно, потому что
  инфинитивов в `verbs.json` нет вообще — там только личные формы. Исключения
  данными: «помочь» → дательный, «пользоваться»/«любоваться» → творительный.
- Порядок старшинства: явная категория в токене (`[them-dat]`, `[us@у]`) →
  предлог в тексте (`Core.WrittenPreposition`) → глагол → именительный.
- Хвостовой эвристики нет намеренно: «смерть», «ночь», «смерти» кончаются как
  инфинитивы и получали бы ложный падеж. Таблица — точный список.
- Точки вызова: `Patches.TryCaseFromWrittenVerb` в `AttemptSubstitutionPrefix` и
  `AttemptProperNamePrefix`; последнее слово берётся из
  `GrammarUtils.interactionOutput`.

Ветка ИМЁН СУЩЕСТВИТЕЛЬНЫХ обязана повторять это правило отдельно. В
`AttemptSubstitutionPrefix` первый раз упомянутое имя склоняется через
`Core.TokenResolver` по явно вычисленному падежу `declineAs`, и там же роль
`obj` по умолчанию превращается в винительный. Пока правила управления не было
в этой ветке, «[us] [tells] [them-obj]» давало «рассказываете Кассандру Коста»:
движок знал про дательный падеж, но спрашивал таблицу только для местоимений.
Сейчас `TryCaseFromWrittenVerb` вызывается ДО вычисления `declineAs`, поэтому
и имя, и местоимение получают падеж из одного источника. Явная категория
(`[them-dat]`, `[them-acc]`) по-прежнему старше глагола — если в данных стоит
явно неверный падеж, движок его не исправит, это правится в данных.
### 5.4. Порядок слов: притяжательное имя (`Core.PossessiveOrder`)

Шаблон ставит притяжательное ПЕРЕД существительным («о [them-pos] семье»), и
по-русски это верно, пока токен разрешается в местоимение («о её семье»). Если
же он разрешается в имя собственное, порядок обратный: «о семье Кассандры
Коста». Переставить токен нельзя — шаблон это данные игры, — поэтому решение
принимается в два шага:

1. `Patches` при подстановке имени по роли `pos` оборачивает результат в
   маркеры приватной области `\uE000 … \uE001` (местоимения не оборачиваются:
   их порядок верный).
2. Постфикс `PossessiveOrderPatch` на оба `GrammarUtils.GenerateDescription`
   (с `bool log` и без) вызывает `Core.PossessiveOrder.Fix`: имя снимается с
   текущего места и переносится за ближайшее следующее слово.

Правила `Fix` (закреплены тестами ядра):

- слово-якорь — первое следующее слово; служебные слова (и, а, но, в, на, с, к,
  о, у, за, по, от, до, из, для, при, над, под, про, без …) якорем не считаются;
- если следующего слова нет (знак препинания, конец строки), имя остаётся на
  месте — лучше редкий обратный порядок, чем потерянный смысл;
- маркер стоял между пробелами: один пробел убирается, двойного не появляется;
- маркеры в итоговый текст не попадают ни при каком раскладе.

Ограничение: многословные группы («панель управления», «текущее жалованье»)
движок разорвать не может — там токен в данных уже стоит за всей группой и
падеж задан явно (`[them-gen]`). Примеры: «за панель управления [them-gen]»,
«к текущему жалованью [them-gen]», «крышку корпуса [them-gen]».
### 5.5. Лицо и падеж по живому тексту строки

Английский шаблон не различает подлежащее и дополнение формой слова, поэтому
токены приходят «голыми»: `[us]`, `[them]`, `[3rd]`, а глагол — `[asks]`.
По-русски и лицо глагола, и падеж дополнения выводятся из уже написанного
текста. Четыре правила, все в `plugin/OstraI18n/Patches.cs`:

| правило | где | что решает |
|---|---|---|
| подлежащее помнится | `RememberSubject` (обе ветки подстановки) | запоминается алиас токена, отрисованного в роли подлежащего (категория пустая или `subj`) |
| лицо глагола | `VerbPrefix` + `ThirdPersonFallback` | голый глагол берёт лицо у последнего подлежащего, а не у унаследованного алиаса |
| падеж дополнения | `TryCaseFromWrittenVerb` | слово перед токеном — известный глагол: падеж из `LangPack.VerbGovernments` (умолчание винительный, `"case"` в verbs.json переопределяет) |
| падеж после предлога | `TryCaseFromWrittenPreposition` | слово перед токеном — предлог: падеж из `pack.json → prepCases`, а 3-е лицо получает «н-» («у него», «с ним») |
| склейка `[алиас-глагол]` | `VerbPrefix` + `FusedVerbAlias(TokenData)` | алиас зашит в токен: `args.Count == 2`, `args[1]` — ключ в `DataHandler.dictVerbs`; лицо берётся от алиаса (`us` → 2-е, иначе 1-е) с тем же `ThirdPersonFallback`, а не от порядка токенов |

Почему это понадобилось: ваниль привязывает голый глагол к последнему алиасу
в строке, а не к подлежащему, поэтому «[us] тянет [them] в сторону и [starts]»
давало «начинает», «…, затем [asks]» — «спрашивает», а дополнение после
глагола оставалось в именительном: «успокаивает вы», «офицер имею сведения».
Роль `obj` — это английское дополнение, а не русский падеж: после написанного
предлога падеж берётся у предлога («для [us-obj]» → «для вас», «с [them-obj]»
→ «с ним»).

Признак «падеж в шаблоне не задан» ставит `PrepareTokenPrepositionPrefix`
(длина `args` == 1): `[them-subj]` написан явно, и его падеж не
переопределяется.

**Память строки живёт ровно одну строку.** `lastSubjectAlias`/`lastVerbKey`
обнуляются в `GetInflectedStringPrefix()` — это единственный хук, который игра
вызывает в начале рендера каждой строки (там же сбрасывается признак «больше
не»). Раньше они забывались только по признаку «буфер
`interactionOutput` стал короче отметки», и этого мало: новая строка успевает
стать длиннее старой отметки **до** первого глагола, поэтому подхватывалось
подлежащее предыдущей строки («У [them-gen] [has] больше нет повреждений» →
«У Кассандры Коста имеете…»). Правило для будущих правок: любое новое
запоминание, влияющее на выбор формы, обязано обнуляться в этом префиксе.
Буфер `interactionOutput` **не** общий между строками по смыслу: длина — не
признак строки.

Две оговорки, найденные на живом тексте:

- падеж от предлога берётся только у однозначных предлогов. У двояких
  («в», «на», «за», «под») сторона зависит от смысла, и автоматический выбор
  ломал верное: «глядя на [them-obj]» превращалось в «на них» предложного
  падежа вместо винительного. Такие токены остаются при своей роли, а падеж
  пишется в шаблоне (`[us-ins]` для «следовать за …», `[them-acc]` для
  «награда за …»);
- возвратная подстановка («[us-obj]» → «себя») работает только когда
  дополнение стоит прямо за своим глаголом. Иначе в придаточном с другим
  подлежащим получалось «никто не будет решать за себя» вместо «за вас» и
  «влюбиться в себя» вместо «в вас».
Алиас `3rd` (третий персонаж) ваниль оставляет с `InflectionIndex = First`:
без владельца все его формы уходили в 1-е лицо («мой убийца», «сбить меня со
следа»). `ThirdPersonFallback` подставляет 3-е лицо единственного числа
(род в настоящем времени не различается); если владелец известен и женского
пола — женский слот.

**Первое лицо — только у игрока.** `GrammarUtils.PronounInflection.First` — значение
по умолчанию у любого алиаса, а не признак «я». Поэтому `ThirdPersonFallback`
переводит `First` в третье лицо для всех алиасов, кроме `us`: иначе
`[racing_icon-subj]` (сюжет Whodunnit) рендерился как «я» («так как я, вероятно,
был трезв»). Род при этом берётся у `CondOwner` (`IsFemale`), иначе мужской.


## 6. Текст, который игра пишет кодом

- `uiText` (454 записи) и `uiTemplates` (32) в `pack.json`; ловятся в
  `TMP_Text.SetText`/`text` (`UiStrings.Prefix`). `UiStrings.Resolve` пробует по порядку:
  точное совпадение `uiText` → шаблон `uiTemplates` → регулярка-шаблон → `Frags`
  (края строки и вставки в середину). Непереведённое уходит в `untranslated_dump.txt`
  с меткой `UI_TEXT:`.
- `uiTemplates` понимает несколько `{G}` в одном ключе: они становятся `{0}`, `{1}`…
  (`string.Format`). Этим переведены склеенные системой суммы розыска:
  `Dead: {G} Alive: {G}`, `Dead: {G}`, `Alive: {G}` → `Мёртв: {0} / Жив: {1}`,
  `Мёртв: {0}`, `Жив: {0}` (`GUIBountyDetail`, `GUIBountyHandIn`). Шаблон
  `"{G}-Region"` → `"Регион {0}"` закрывает `OKLG-Region` в строке региона розыска.
  В `uiText` добавлены точные статусы `GUIBountyHandIn`/`BountyManager` (`Unknown`,
  `Target too far away`, `Target does not meet bounty requirements`,
  `Target rejected. Incorrect drop-off location`, `Reward granted!`,
  `No valid target found`) и проводки (`Bounty Reward Payout`, `Bounty for: `).
- `Frags` теперь понимает ключ с пробелами **с обоих краёв** как вставку в
  середину: `" Rep "` → `" реп. "` превращает `+6 Rep GalCon Peacekeepers` в
  `+6 реп. GalCon Peacekeepers`, а `" total Mass: "` работает в любом месте
  склейки. Раньше проверялись только `StartsWith`/`EndsWith`, поэтому такие
  записи словаря не срабатывали никогда.
- `MathUtils.GetDurationFromS(double, int)` возвращает **готовую строку** с
  зашитыми английскими `y d h m s`; в шаблоны заказов она не попадает, поэтому
  переводится Harmony-postfix’ом `UiStrings.DurationPostfix` по месту вызова.
  Он сохраняет исходные пробелы и меняет только пары `число+буква`:
  `y→г`, `d→дн`, `h→ч`, `m→мин`, `s→с`. Каждый срок в киоске заказов
  (основной, срочный, обычный, неограниченный) приходит из этого метода.
- Курьерские описания `JOBMVPCourierTestSetupClient00` и
  `…ClientLocker` переписаны так, что `[itm]` стоит в именительном падеже:
  `GUIJobs.GetDisplayGigText` подставляет туда `jobItems.strFriendlyName`
  **после** грамматического рендера, простой строковой заменой без склонения.
  Формулировки «доставку. Предмет — [itm].» согласуются с любым предметом;
  менять `strFriendlyName` на винительный нельзя — те же названия видны отдельно
- `catalog/literals.json` — 2731 запись, **204 approved**: IL-замена `ldstr` на
  `I18n.Get(ключ)` в конкретном методе игры (`methodKey`), по порядковому номеру литерала.
  Это последний резерв для строк, у которых нет ни ключа, ни `uiText`.
- `catalog/prefabs.json` — 831 запись, **507 approved**: путь к компоненту префаба →
  ключ строки; применяется на `MaskableGraphic.OnEnable` (`PrefabBinder`), т.е. к префабам,
  которые игра инстанцирует в рантайме.
- Ярлыки мануалов («Основы», «Безопасность», «Ремонт корпуса», «Консоль навигации»,
  «Жизнеобеспечение», «Термояд», «Продолжение») -- тоже `uiText`: игра пишет их прямо в
  `TMP_Text.text` из `DataHandler.dictManPages["Manual Pages"]`. Подписи вкладок --
  чётные элементы массива, нечётные -- имена папок с картинками, их переводить нельзя.

- `MenuLanguageAstronaut` — пункт «Язык» в меню: подменяет надписи, спрайт астронавта
  (`images/astronaut_<код>.png` либо `astronaut.png`), перезагружает шрифты.

- `codeTemplates` в `pack.json` — описания, которые игра присваивает **в коде**, а не
  читает из JSON, поэтому контент-оверлей их не видит. Самый массовый:
  `Installables.Create` ставит `strDesc = "[us] is done."` служебному взаимодействию
  «готово» (1823 из 11 096 на сейве). `CodeTemplatePatch` — postfix на
  `Installables.Create`: находит созданную запись в `DataHandler.dictInteractions`
  (ключ = `ji.strFinishInteraction` либо `"MS" + ji.strName`) и заменяет `strDesc`
  на перевод из карты. Ключ карты — английский литерал как в коде.

  Значение карты обязано быть **готовой русской строкой**, а не шаблоном с токенами:
  взаимодействие, созданное кодом, минует `DataHandler.UnpackTokens`, поэтому кэш
  `GrammarUtils.inflectedStrings` у него пуст и `[us]`/`[finishes]` в тексте так и останутся
  квадратными скобками. Проверено на 1823 записях: пока в карте стоял шаблон
  `"[us] [finishes]."`, проба грамматики печатала этот шаблон как итоговый текст
  (11 094 строки с токенами); после замены значения на «Вы завершаете.» строк с этим
  шаблоном 0, а всего строк с токенами стало 9 271. Для данных из JSON такого
  ограничения нет — там UnpackTokens отрабатывает и токены раскрываются.  Другие литералы в коде того же рода: `DataHandler` (`"blank"`),
  `NodeVizUnlock`/`NodeWidget` (`"Completed " + …`) — это интерфейс, не описания.

- `PlaceholderNamePatch` — postfix на `DataHandler.GetCOPlaceholder`. Движок создаёт
  служебный объект-заглушку установки с `strNameFriendly = part.FriendlyName + " Placeholder"`,
  из-за чего в тексте установки стояло «заполнитель» вместо названия детали. Патч
  берёт `strPlaceholderInstallFinish` (имя реальной детали), переводит его
  (`GetCOShortName`/`GetCOFriendlyName`) и переписывает `strNameShort`/`strNameFriendly`
  заглушки. Нет перевода — патч ничего не делает, английский текст не меняется.

## 7. Картинки и мануалы

- `ImagePatcher`: префикс на `DataHandler.LoadPNG` ищет файл в `langs/<код>/images/`
  и отдаёт его вместо ванильного; постфикс `DataHandler.Init` наполняет кэш картинок UI.
  `MainMenu.Init` → `ReloadButtonsLive` пересобирает `MainMenu.dictTextures` из
  `GUIBtn*.png` — **без null-guard**, поэтому все 8 файлов кнопок обязаны лежать в паке.
- `ManualAssets` патчит **ассеты/префабы мануалов** (`WaitForManualPrefabs`, `aPages`,
  подмена `RawImage`), а не текст `manpages.json`. Текстовые страницы мануалов
  (`DataHandler.dictManPages["Manual Pages"]`) мод пока **не переводит** — см. §12.

- **Размер в мире задаёт текстура** (`Item.SetData`, `decompiled/Item.cs:474-475`):
  `vScale = max(round(tex / 16), 1)`, то есть 16 пикселей на тайл, и трансформ
  предмета получает `localScale = vScale` (`Item.cs:811`). Картинка 320x64 на
  предмете 5x1 тайлов рисуется на 20x4 тайла, поэтому `ItmKiosk*` (5x1 и 2x2)
  обязан быть 80x16 / 32x32 — иначе вывеска вырастает вчетверо.
- `ItemFootprintPatch` — наш постфикс на `Item.SetData`: если текстура пришла из
  пака (`ImagePatcher.IsPackTexture`) и она плотнее 16 px/тайл, масштаб берётся из
  `nWidthInTiles × nHeightInTiles`, а `_Aspect` выставляется «ванильный»
  (`cols, rows, cols*16, rows*16`), чтобы урон и нормали считались как у обычного
  предмета. Так перевод может жить в 64 px/тайл: размер ванильный, текст резкий.
## 8. Шрифты

`FontManager` конвертирует TTF/OTF из `langs/<код>/fonts/` в динамические TMP-ассеты
(обычный + полужирный). Вызывается из `FontFallback.AfterSettingsInit` — постфикса на
`TMP_Settings.get_instance`, то есть шрифты грузятся уже при готовом TMP; оттуда же
включаются `FontCoverage` и `UiStrings`.
`FontCoverage` постфиксом на `SetText`/`text` переводит надпись целиком на шрифт пака,
если в игровом шрифте нет нужных глифов (чтобы слово не собиралось из двух гарнитур).
`FontFallback.EnsureCyrillicFont(text)` — точечная версия того же: ставит шрифт пака
конкретной надписи (`Patches.cs`, `MenuLanguageAstronaut.cs`).
CJK-глифов в паке нет: их закрывают ванильные `NotoSansSC/NotoSansGC/NotoSansJP-HK`.
`FontDiag` включается файлом `i18n_fontdiag.flag` рядом с плагином и пишет `fontprobe.txt`.

## 9. Транзит

`TransitLabels` читает `langs/<код>/data/transit_labels.json` (генерируется
`tools/gen_transit_labels.py` из ванильного `transit/transit.json`) и подставляет подписи
в `JsonTransitConnection.strLabelNameOptional`, `GUITransitOKLG.SetData`, `GUITransit.SetData`.

## 10. Язык как переключаемая сущность

`LangPack` читает `langs/languages.json` (список языков), `langs/<код>/meta.json`
(название, автор, спрайт), данные пака. `MenuLanguageAstronaut` меняет язык без перезапуска:
перезагружает пак, шрифты, спрайты меню и титры (`data/credits.json` берётся по коду языка,
не хардкодом `ru`). Английский — «пустой» пак: оверлей и строки не применяются.

## 11. Диагностика (`Diagnostics = true` в `BepInEx/config/com.coreforge.ostra.i18n.cfg`)

| файл | что внутри |
| --- | --- |
| `selftest_static.txt` | проверки токенов/словарей без игры |
| `selftest_live.txt` | живой прогон через методы игры |
| `selftest_conditions.txt`, `selftest_data.txt` | условия и данные оверлея |
| `modprobe.txt` | реально ли мод переопределил строки игры |
| `fontprobe.txt` | какие глифы отсутствуют, какой шрифт активен |
| `untranslated_dump.txt` | непереведённое: `UI_TEXT:`, `LOG:`, ключи без перевода |
| `ui_fit_report.txt` | переполнения RectTransform (`OVERFLOW`) и авто-уменьшение шрифта |
| `start_marker.txt` | что `Start()` дошёл до конца |

В релизе диагностика **выключена**: `tools/deploy_release.ps1` ставит `Diagnostics = false`,
удаляет `autoload.flag` и `.txt`-отчёты, чистит файлы, которых нет в payload,
и сверяет SHA-256 установленного DLL с собранным. Отладочный `tools/deploy.ps1` наоборот
включает диагностику — им ставить релиз нельзя.

### 11.1. Тестовый прогон «x16 + АВТО» (только отладочная сборка)

`AutoTestMode.cs` — обвязчик, **вырезанный из релиза препроцессором**: дефайн
`OSTRA_DEV_HARNESS` задаётся в csproj только для конфигураций `Debug_v5/Debug_v6`,
поэтому в `Release_v5/Release_v6` (и в zip) класса нет вообще — проверяется поиском
строки `AutoTestMode` в собранных DLL: в Release её нет, в Debug есть.

Как гонять:

1. `dotnet build plugin/OstraI18n/OstraI18n.csproj -c Debug_v5` и положить этот DLL
   в `BepInEx/plugins/OstraI18n/` (в релизе там Release-сборка);
2. `Diagnostics = true` в конфиге (то же делает `tools/deploy.ps1`);
3. `BepInEx/plugins/OstraI18n/autoload.flag` (грузим сейв) и `autotest.flag` с числом
   реальных секунд, например `300`;
4. запустить игру и подождать: обвязчик сам ждёт загрузки сейва и персонажа, ставит
   `Time.timeScale = 16` (`CrewSim.ResetTimeScale` + 4×`TimeScaleMult(2)`; предел
   движка 16 — `CrewSim.cs:5974`) и включает АВТО (`CrewSim.AIManual(false)` снимает
   `IsAIManual`). Каждую секунду перепроверяет скорость, каждые 15 с возвращает АВТО:
   движок сбрасывает `timeScale` на событиях, а персонажа может переизбрать;
5. забрать `untranslated_dump.txt`, `interaction_gaps.txt`, `ui_fit_report.txt`,
   `selftest_*.txt` и `LogOutput.log`, затем `tools/deploy_release.ps1` вернёт
   релизную сборку и выключит диагностику.

Ждать надо реальными секундами (`WaitForSecondsRealtime`): обычный `WaitForSeconds`
при x16 в 16 раз короче, и тест закончился бы раньше загрузки сейва.
- `grammar_probe.txt` (**только Debug**, `GrammarProbe`): рендер **всех**
  взаимодействий с токенами — 11 096 строк «шаблон | готовый текст». Игрок
  подставляется в `[us]`, другой живой человек — в `[them]`, поэтому видно
  итоговую грамматику без ожидания события в игре. Так найдены и проверены
  падеж дополнения, шаблоны из кода и подпись заполнителя. Запускается сам после
  загрузки сейва, пишется один раз.
- `object_probe.txt` (**только Debug**, `GrammarProbe.ProbeObjects`): то же, но
  `[them]` — настоящий предмет на корабле игрока (120 объектов × 5 взаимодействий,
  до 600 строк). Показывает, как склоняется имя конкретной вещи: «переключать карту
  данных», «переключать набор заклейки».
- `acronym_probe.txt` (**только Debug**, там же): отдельный проход по предметам,
  чьё имя начинается с аббревиатуры (`Core.TextCase.IsAcronymWord`). Нужен, чтобы
  видеть регистр в середине фразы: в прогоне 56 «КПК» отрендерился как
  «Вы начинаете переключать КПК на канал драмы», а не «кПК». Общий проход такие
  предметы пропускает — их единицы и они не попадают в первые 120 объектов.
- `placeholder_probe.txt` (**только Debug**, `PlaceholderProbe`): строит настоящий
  объект-заглушку установки и рендерит `ACTInstallTEMP` дважды — с подписью
  заглушки и с подписью детали; разница и есть проверка правки.
- `font_z_report.txt` + строки `[i18n] font '<имя>': кириллицы n/66, нет: …`:
  покрытие кириллицей по каждому шрифту (Static — `HasCharacter`, Dynamic —
  попытка добавить глиф из своего TTF).
- Полнота перевода сверяется не по «глазам», а по множествам id из ванильных данных
  (файлы `strName`/`aValues`): в `data/strings` 1194 id, все переведены. В
  `langs/en` застряли 127 записей от старой сборки игры — в текущей ванили их нет,
  поэтому они не переводятся, а перечислены исключениями в тесте полноты
  (`core/OstraI18n.Core.Tests/Program.cs`). Правило: **прежде чем добавлять ключ
  по зеркалу en, проверить его наличие в ванильных данных** — оверлей зовёт такие
  записи сиротами и блокирует релиз (`tools/validate_content_overlay.py`).
  То же касается СВЕРКИ текстов: `langs/en` — снимок более старой сборки, а не
  истина. Пример из практики (§16.24.5 отчёта): `langs/en/data/interactions.json` от 14.08.2026
  против живой ванили `data/interactions/interactions_encounters.json` от 18.11.2026 — четыре
  записи `ENCFirstDock*` выглядели «перевод в 3 раза длиннее английского», а на деле английский
  с тех пор сократился всего на 5%, и перевод был верный. Сверять EN надо по
  `StreamingAssets/data`, `langs/en` — только подсказка. Обратная сторона: там, где английский
  текст реально сократился (`GUI_LAUNCH_CONFIRM`: 387 → 77 символов), русский обязан сократиться
  следом, иначе игра показывает текст, которого в оригинале уже нет.
- `action_log.txt` (**только Debug**, `AutoTestMode`): журнал действий экипажа на
  x16 с АВТО, по записи на строку, плюс поле `strMessageShort` («кратко: …»), когда
  оно отличается от `strMessage`.

## 12. Что не покрыто и где ловушки

1. **`interaction_overrides`** и **`plot_beat_overrides`** применяются игрой **после**
   нашего префикса (`Generate()` вызывается в начале `AllPostLoadAsync`, строки
   `DataHandler.cs:1137-1143`). 37 записей / 136 значений создают **свои**
   взаимодействия-клоны (`BoopTarget`, `PLOT…Target`), пересечение с нашими id — ноль,
   но текст в копиях английский. **Сделано:** `plugin/OstraI18n/CloneOverlay.cs` — префикс
   на `DataHandler.UnpackTokens` (`DataHandler.cs:3018`, вызов на `:1157`), данные в
   `langs/<код>/data/clone_overlay.json` (62 id / 112 значений). Место выбрано так, чтобы
   отработать после `Generate()` и до `PrepareInteractionInflections()`: позже — токены
   `[us]/[them]` останутся сырыми. В живом движке первый проход копий ещё не видит,
   второй применяет все 112 значений.
2. **`dictManPages`** -- не текст для перевода: нечётные элементы массива это имена
   папок с картинками мануалов, а чётные (подписи вкладок) игра ставит литералом, поэтому
   их переводит `uiText`. Перевести сам массив нельзя: `GUIMultiSheet` сравнивает подпись
   с именем префаба и страницы перестанут находиться. Ключи `MANUAL_TAB_*` в `strings.json`
   (20 штук) игрой не читаются -- исторический мусор ванильной таблицы.
3. **`guipropmaps`** — `dictGUIPropMap` живёт полем внутри `JsonGUIPM`, а не словарём
   `DataHandler`; оверлею недоступен без спец-кода.
4. **`blueprints/environments`** — две разные вещи в одном файле. `strDescription` карты
   (20 записей) — заметки для редактора чертежей, игроку не показываются, переводить нечего.
   А вот `aEntities[].strName` — **имя объекта для игрока** (`Ship.publicName`), и оно
   переводится отдельным слоем `EnvironmentOverlay` (см. §4.1.1); раньше эти имена
   («Freight Dock», «Nav Buoy») оставались английскими.
5. **`installables`** — перепроверено 30.11.2026 по всем 2189 записям: `JsonInstallable`
   (**кроме** `strName`) состоит из id-полей (`strActionCO`, `strStartInstall`,
   `strInteractionName`, `CTUs`…); свойства `strTooltip` у класса **нет вообще**, хотя
   в данных игры и лежит `"strTooltip": "Installs item."` — это мёртвое поле, которое
   класс не читает (`grep strTooltip` по `decompiled/` даёт только `Interaction`).
   `dictInstallables`/`dictInstallables2` используются как `ContainsKey(interaction.strName)`
   и для `showLongbar`, то есть исключительно как справочники. Переводить нечего:
   файл убран в `langs/ru/data_archived/`, категория исключена из `pack.json`.
6. **`tutorial_objectives.json`** -- читается (`Patches.cs`, 329 ключей), но 25 записей с ключами-
   выражениями C# (`"Hold " + InputManager.GetGlyphString("Show Hotkeys") + " ..."`) никогда не
   совпадут с рантайм-текстом, а в значениях кавычки испорчены (`\"` → `\»`). Эти 25 удалены
   (осталось 304 осмысленных ключа).
7. **`attackmodes/shipAttacks`** -- категория объявлена и файла нет; и не нужна: у ванильных
   записей нет переводимых полей (только `strName`/`strType`/числа), покрывать нечем.
8. **Склонение имён NPC -- решено** (см. §5.0): фамилии на -е/-и/-о/-у/-э/-ю больше не
   склоняются, имя перед ними склоняется пословно. Остаточный риск: имя из одного слова с
   таким окончанием (обращение по фамилии) тоже останется в именительном -- это верно для
   иностранных фамилий, но неверно для редких русских на -е.
9. **Текст без перевода**: 39 записей / 76 строк ванильного текста (21 interactions,
   16 conditions, 2 ships); 322 CJK-символа в 12 файлах данных — ванильные, шрифт пака их
   не содержит, но глифы подхватывает цепочка Noto.
10. **Картинки**: 39 файлов пака байт-в-байт равны ванильным (33 `manuals/DecorPosters/*` —
    11 мотивов × 3 размера, обложка CO2, «Coming Soon»), часть с английским текстом;
    2 мануала на неверном холсте (`Ayotimiwa Salvage License Notice/000.png` 1024×1536,
    `DON'T CRASH/000.png` 1211×1600 при ванильных 1582×2048);
    `GUIBtnCredits*.png` 94×45 против ванильных 84×42.

## 13. Рецепты

**Новая категория оверлея.** Проверить, что словарь игры — `Dictionary<string, T>` и
переводимые поля — свойства `string`/`string[]`; добавить пару в
`pack.json.overlay.categoryToField` (код читает именно его, дефолт в `ContentOverlay.cs`
только запасной); положить `langs/<код>/data/<категория>.json`; прогнать
`tools/validate_content_overlay.py` — он ловит сирот, дубли и `ru == en`.

**Новый токен.** Логику — в `core/OstraI18n.Core` (`TokenResolver`/`GrammarPack`),
хук — в таблицу `PatchRunner`, правило — в `docs/notes/GRAMMAR_RULES.md`, проверку —
в `tools/grammar_verify.py` и `tools/token_vocab_check.py`.

**Новая строка интерфейса.** Сначала `uiText` (точно), потом `uiTemplates` (шаблон),
потом `catalog/literals.json` (IL), в крайнем случае — префикс на конкретный метод игры.
Если английские единицы или подписи склеивает сам метод игры и строка уже готова,
искать точку склейки (`GetDurationFromS`, `"+… Rep "` в `GUIBountyHandIn`) и ставить
postfix/расширять `Frags`; в `[itm]`-описаниях помнить, что прямое имя приходит без
склонения и формулировка должна допускать именительный падеж.

**Строка лога.** Точное совпадение в `strings.json`; если в строке переменная часть —
шаблон в `_logSentencePatterns` (`Patches.cs`) с токенами, потому что фрагменты токены не раскрывают.

**Перед коммитом.** `tools/grammar_verify.py`, `tools/token_vocab_check.py`,
`tools/qa_check_coverage.py`, `tools/validate_content_overlay.py`, `tools/marker_parity.py`,
`tools/font_coverage.py`; затем `build_release.py` и `tools/deploy_release.ps1`.