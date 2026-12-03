# Происхождение и устройство

## Ориентир интерфейса

При разработке просмотрены `Marlin Emu/README.md`, `src/MarlinEmulator.App/MainForm.cs`, `WindowPreferences.cs`, файл проекта и общие параметры сборки. Сохранён подход: Windows Forms на .NET 10, отдельный процесс прошивки, обмен через транспорт и журнал ответов. Исходный проект Marlin Emu не изменялся; его UI и MarlinSimUI не переносились.

## Исполняемая прошивка

ELF manual и auto — локальные сборки Embroiderer GRBL 0.4.0 из соседнего проекта «Вышиватель». Контрольные суммы указаны в `firmware/manifest.json`. Снимок исходников лежит в `firmware/source`. GRBL и доработки сохраняют заголовки GPLv3; HAL/CMSIS и USB-библиотеки сохраняют свои исходные условия лицензирования.

## Границы компонентов

- `engine/machine.py`: память Cortex-M3, flash и её загрузочный alias, GPIO, serial, виртуальные TIM2/TIM3, сохранение контекста CPU при вызове прерываний, модель швейного привода. Прикладные функции планировщика и синхронизации не подменяются.
- `engine/worker.py`: обмен JSON-lines, отправитель с ожиданием `ok`, команды управления и файл виртуальной EEPROM.
- `src/EmbroidererSim.Core`: документ, геометрия предпросмотра, транспорт процесса. Исполнение программы не зависит от геометрического парсера.
- `src/EmbroidererSim`: окно, поле вышивки, модель иглы, просмотр кода и настроек.

Подменены только функции периферии: `HAL_GetTick`, `HAL_Delay`, физический экран, USB flush и операции виртуальной flash/serial. LCD не моделируется; вместо него окно показывает состояние прошивки. Таймеры запускают настоящие обработчики TIM2/TIM3 с сохранением регистров основного потока. Это не полная реализация NVIC и не побитовая USB-эмуляция.

Зависимости движка: Unicorn 2.1.4, pyelftools 0.33 и ezdxf 1.4.5. Приложение не открывает физические COM-порты, не подключается к машине и не прошивает плату.

## Импорт DXF

`engine/dxf_reader.py` использует [ezdxf 1.4.5](https://pypi.org/project/ezdxf/) (лицензия MIT) для чтения DXF, раскрытия блоков и аппроксимации кривых. Использованы официальные описания [геометрических путей](https://ezdxf.readthedocs.io/en/stable/path.html), [преобразования сущностей](https://ezdxf.readthedocs.io/en/stable/disassemble.html) и [единиц](https://ezdxf.readthedocs.io/en/stable/concepts/units.html).

`VectorImport.cs` реализует преобразования рисунка, соединение концов, разбиение на стежки и генерацию команд вышивателя. `DxfReader.cs` отвечает за отдельный процесс чтения; `DxfImportDialog.cs` — за параметры и предпросмотр. Примеры DXF созданы для этого проекта.

## Заливка татами

`TatamiFill.cs` — собственная реализация сканирующих рядов по правилу чётности, расстановки проколов, соединений внутри области и обхода границ. Ориентиры терминологии и параметров: [Ink/Stitch Tatami](https://inkstitch.org/docs/stitches/fill-stitch/), [Ink/Stitch Guided Fill](https://inkstitch.org/docs/stitches/guided-fill/), [Hatch Tatami Density](https://hatch.embroideryhelp.net/v3/en/OnlineHelp/Stitches/stitch_basics/Adjust_tatami_fill_density.htm). Код этих проектов не переносился.
