# Архив оверлея

Записи перевода, для которых в текущих данных игры **нет строки-оригинала**.
Плагин такие записи не применяет (в консоли игрока это и были «оверлей-сироты»),
поэтому файлы лежат здесь, а не в `langs/ru/data/`: перевод сохранён, шум в логе убран.

| Дата | Причина | Что убрано |
|---|---|---|
| 19.11.2026 | обновление игры 18.11.2026 унесло контент в `data/archived_content/`, живых словарей этих строк больше нет | `interactions`: `ACTRefillHelmet*` (8), `CGEncShipPAX2020*` (2); `condowners`: `ItmCanisterO2SmallRefill`, `ItmCanisterO2SmallInject`; `ships`: `Halberd Empty`, `_lootSpawn` |
| 30.11.2026 | `installables.json` не применяется в принципе: у `JsonInstallable` нет члена `strTooltip` (он объявлен только в `Interaction`/`JsonInteraction`), а подсказку установки игра берёт из шаблона взаимодействия (`ACTInstallTEMP.strTooltip` уже переведён). Категория убрана из `pack.json::overlay.categoryToField` | `installables` целиком (2172 значения, 279 КБ) |

## Как вернуть

Если игра снова начнёт использовать эти строки, скопируй нужный объект из
одноимённого файла здесь в такой же файл в `langs/ru/data/` (ключ = `strName`
записи) и прогони проверку:

```powershell
python tools/validate_content_overlay.py
```

Проверка блокирует релиз, если в применяемых файлах остались сироты.
