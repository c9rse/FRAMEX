# FRAMEX

Оверлей-мониторинг поверх всех окон: FPS, GPU, CPU, RAM и температуры — всегда на виду во время игры.

## Что нового в 1.1

- **FPS через PresentMon 2.6** — точный подсчёт кадров без RTSS (RTSS больше не нужен; режим RTSS остался опциональной галкой)
- **Окно настроек** — тёмный интерфейс с меню слева: позиция, вид панели, шрифт, стиль, цвета, диагностика, сведения о системе
- **Светлая тема** — переключатель в левом меню, выбор запоминается
- **Установщик** — один установщик на всё (программа + PresentMon + библиотеки), выбор папки, ярлыки, автозапуск, полный деинсталлятор
- **Определение видеокарты** — NVIDIA (NVML), AMD/Intel (LibreHardwareMonitor), температура и загрузка на любой из них

## Возможности

- **FPS** — PresentMon запускается автоматически; без него (и без RTSS) показывает `--`
- **GPU** — загрузка и температура (NVML для NVIDIA, LibreHardwareMonitor для AMD/Intel)
- **CPU** — загрузка (`GetSystemTimes`) и температура (LibreHardwareMonitor)
- **RAM** — занято/всего (`GlobalMemoryStatusEx`)
- **Полностью прозрачный для кликов** — окно поверх всех, но не перехватывает мышь
- **5 стилей**: По умолчанию, Без фона, Стекло, Неон, Классика
- **2 раскладки**: в столбик и в строку
- **8 позиций** на экране (углы + центры сторон)
- **4 размера**, моноширинные шрифты системы
- **Свои цвета** для каждой строки + вкл/выкл строк
- В эксклюзивном fullscreen — подсказка перейти на borderless
- Работает из одной папки, настройки в реестре

## Сборка

Нужен .NET Framework 4.x (идёт с Windows 10/11) и компилятор `csc`:

```bat
cd /d D:\FRAMEX
%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /target:winexe ^
  /out:FRAMEX.exe /win32icon:logo\framex.ico ^
  /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll ^
  /r:System.Management.dll /r:lib\LibreHardwareMonitorLib.dll ^
  src\FRAMEX.cs src\MainWindow.cs
```

## Установщик

Скрипт установщика — `src\FRAMEX Setup.iss` (Inno Setup 6):

```bat
"%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe" "src\FRAMEX Setup.iss"
```

Готовый установщик появится в `Setup\FRAMEX-Setup-*.exe`. Ставит программу с выбором папки, ярлыком на рабочий стол и опциональным автозапуском. Деинсталлятор удаляет всё, включая настройки.

## Структура

```
FRAMEX\
├── FRAMEX.exe          готовая сборка
├── src\                исходники и скрипт установщика
│   ├── FRAMEX.cs       оверлей, трей, PresentMon, диагностика
│   ├── MainWindow.cs   окно настроек
│   └── FRAMEX Setup.iss
├── presentmon\         PresentMon.exe (источник FPS)
├── lib\                зависимости (LibreHardwareMonitor и др.)
├── logo\               иконки программы
└── Setup\              собранный установщик
```

## Требования на другом ПК

- Windows 10/11
- .NET Framework 4.8 (входит в систему)
- RTSS не требуется — FPS считает PresentMon

## Настройки

Хранятся в `HKCU\Software\FRAMEX`.
