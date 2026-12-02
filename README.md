# FRAMEX

Оверлей-мониторинг поверх всех окон: FPS, GPU, CPU, RAM и температуры — всегда на виду во время игры.

## Возможности

- **FPS** — через RTSS shared memory (без RTSS показывает `--`)
- **GPU** — загрузка и температура (NVML для NVIDIA, LibreHardwareMonitor для AMD/Intel)
- **CPU** — загрузка (`GetSystemTimes`) и температура (LibreHardwareMonitor)
- **RAM** — занято/всего (`GlobalMemoryStatusEx`)
- **Полностью прозрачный для кликов** — окно поверх всех, но не перехватывает мышь
- **5 стилей**: По умолчанию, Без фона, Стекло, Неон, Классика
- **2 раскладки**: в столбик и в строку
- **8 позиций** на экране (углы + центры сторон)
- **4 размера**, 6 моноширинных шрифтов
- **Свои цвета** для каждой строки + вкл/выкл строк
- Работает из одной папки, настройки в реестре

## Сборка

Нужен .NET Framework 4.x (идёт с Windows 10/11) и компилятор `csc`:

```bat
cd /d D:\FRAMEX
%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /target:winexe ^
  /out:FRAMEX.exe /win32icon:logo\framex.ico ^
  /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll ^
  /r:lib\LibreHardwareMonitorLib.dll src\FRAMEX.cs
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
│   ├── FRAMEX.cs
│   └── FRAMEX Setup.iss
├── lib\                зависимости (LibreHardwareMonitor и др.)
├── logo\               иконки программы
└── Setup\              собранный установщик
```

## Требования на другом ПК

- Windows 10/11
- .NET Framework 4.8 (входит в систему)
- RTSS — только для показа FPS, без него остальные данные работают

## Настройки

Хранятся в `HKCU\Software\FRAMEX`.
