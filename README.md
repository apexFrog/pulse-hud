<div align="center">

# PulseHUD

**Футуристичный HUD аудио-визуализатор и музыкальный оверлей для Windows 10 и Windows 11 (с поддержкой OBS Studio)**

Аудио-визуализатор в реальном времени (WASAPI Loopback, 60 FPS), синхронные тексты песен (LRCLIB), HD-обложки с адаптивной палитрой, 3D-перспектива и отдельный блок часов — поверх рабочего стола, игр и стримов.

[![Latest Release](https://img.shields.io/github/v/release/apexFrog/pulse-hud?label=Release&style=for-the-badge&color=111114)](https://github.com/apexFrog/pulse-hud/releases/latest)
[![Download ZIP](https://img.shields.io/badge/Download-ZIP%20Archive-2ea44f?style=for-the-badge&logo=windows)](https://github.com/apexFrog/pulse-hud/releases/latest/download/PulseHUD-win-x64.zip)
[![.NET 8](https://img.shields.io/badge/.NET-8.0%20WinForms%20%2B%20WebView2-512BD4?style=for-the-badge&logo=dotnet)](https://dotnet.microsoft.com/download/dotnet/8.0)
[![Platform](https://img.shields.io/badge/Windows-10%20%2F%2011-0078D6?style=for-the-badge&logo=windows11)](#требования)

<br>

<img src="assets/demo.gif" alt="PulseHUD Demo — Love is in the Air, Pt. 1 / Californication" width="100%" />

---

### Быстрая загрузка

👉 **[Последний релиз (Latest Release)](https://github.com/apexFrog/pulse-hud/releases/latest)**  
📦 **[Скачать готовый ZIP-архив (`PulseHUD-win-x64.zip`)](https://github.com/apexFrog/pulse-hud/releases/latest/download/PulseHUD-win-x64.zip)**

</div>

---

## Возможности

- **Работает с любым плеером (Windows SMTC)** — автоматически подхватывает текущий трек, обложку, статус воспроизведения и таймлайн из Spotify, Apple Music, Яндекс Музыки, YouTube Music, браузеров и любых других плееров с поддержкой системного медиа-виджета Windows.
- **Две темы оформления HUD (`PulseHUD` и `Evangelion NGE / NERV`)** — мгновенное переключение между классическим стеклянным HUD и индустриальной темой в стиле Evangelion со скошенными панелями, hazard-полосами, двуязычными метками, сегментированным прогресс-баром, тактической рамкой обложки и блоком часов `現在時刻 TIME`.
- **10 стилей аудио-визуализатора (WASAPI Loopback, до 60 FPS)** — захват системного звука через NAudio с настройкой чувствительности, плавности, количества полос, свечения (Glow) и чёткости:
  - *EVA Синхро-спектр* (`NERV Telemetry` — сегментированные LED-столбцы + фазовая кривая)
  - *Гармоники + контур* (`Fairlight`)
  - *Симметричные полосы* (`OW2 Bars`)
  - *Зеркальный спектр* (`Mirror Bars` — бас в центре)
  - *Плавная волна* (`Pulse Wave`)
  - *3D-рельеф / Горы* (`3D Terrain`)
  - *3D-лента* (`Fairlight Ribbon`)
  - *Осциллограф CRT* (`Dual-Beam`)
  - *3D-призма* (`Isometric Prism`)
  - *Матрица каналов* (`VU Matrix`)
- **Синхронные тексты песен (LRCLIB)** — 6 режимов анимации текста:
  - *Караоке (по словам)* (`karaoke_flat`)
  - *Подсветка букв* (`karaoke`)
  - *Прыгающие буквы* (`jump`)
  - *Буквы плавно* (`letters`)
  - *Печать с курсором* (`typing`)
  - *Классический* (`classic`)
  - Расположение сверху, снизу, слева или справа от виджета, настройка цвета подсветки, отображение прошлой/следующей строки и сдвиг синхронизации (`±2 сек`).
- **HD-обложки и цветовые палитры** — автоматическая загрузка обложек (iTunes / Deezer), размещение обложки слева или справа, *Адаптивный цвет обложки*, 4 фирменные палитры Evangelion (*EVA-01*, *EVA-00 BLUE*, *MARK.06*, *NERV / MARK.10*) и 5 стандартных палитр (*Голубой*, *Золотой*, *Фиолетовый*, *Янтарный*, *Красный*).
- **Низкая нагрузка на ПК и Эко-режим (30 FPS)** — событийное отслеживание SMTC с дебаунсом при переключении треков, автоматическая пауза рендера при сворачивании в трей, дельта-передача кадров по WebSocket и опциональный *Эко-режим (30 FPS)* для игр.
- **3D-перспектива и свободное позиционирование** — настройка масштаба, поворота по осям `Y` / `Z`, скоса `Skew X`, прозрачности, готовые пресеты (`3D Наклон`, `Сильный 3D`, `Прямой`, `Компактный`), перетаскивание мышью поверх экрана и режим пропускания кликов (*click-through*).
- **Отдельный блок часов и даты** — компактные системные часы с датой сверху, снизу, слева или справа от виджета, а также опциональный таймер трека и круговой индикатор прогресса.
- **Готово для OBS Studio и стримов** — встроенный прозрачный Browser Source (`http://127.0.0.1:47920/overlay?obs=1`), плашка `SONG REQUESTED BY`, автоскрытие на паузе и режим уведомлений (*Toast Mode*) при смене трека.
- **Глобальные горячие клавиши и системный трей** — сворачивание в трей для фоновой работы без нагрузки и мгновенное управление оверлеем и плеером.

---

## Установка и запуск

### Способ 1: Готовая сборка (рекомендуется)

1. Скачайте **[PulseHUD-win-x64.zip](https://github.com/apexFrog/pulse-hud/releases/latest/download/PulseHUD-win-x64.zip)** со страницы **[последнего релиза](https://github.com/apexFrog/pulse-hud/releases/latest)**.
2. Распакуйте архив в удобную папку.
3. Запустите `OWHudVisualizer.exe`.

> **Примечание:** Для запуска требуется [.NET 8 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/8.0) и установленный Microsoft Edge WebView2 Runtime (встроен в Windows 11 и большинство систем Windows 10).

### Горячие клавиши и управление

- `Ctrl + Alt + O` — показать / скрыть HUD-оверлей.
- `Ctrl + Alt + L` — включить / выключить режим перемещения мышью (фиксация и пропуск кликов).
- `Ctrl + Alt + Space` — пауза / воспроизведение.
- `Ctrl + Alt + ←` / `Ctrl + Alt + →` — предыдущий / следующий трек.
- **Настройки** — все параметры меняются в реальном времени с live-предпросмотром и автоматически сохраняются в `%AppData%\OWHudVisualizer\config.json`.

---

## Сборка из исходников

### Требования

- Windows 10 (сборка 19041+) или Windows 11
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)

### Быстрая сборка

Запустите `build.bat` — скрипт соберёт исполняемый файл в папку `dist\`.

Или выполните вручную в терминале:

```bash
# Запуск в Release-режиме
dotnet run -c Release

# Публикация в один exe-файл
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o dist
```

---

## Структура проекта

```text
PulseHUD/
├── Forms/
│   ├── MainForm.cs              # Главное окно Control Deck, системный трей и цикл 60 FPS
│   └── OverlayForm.cs           # Прозрачный click-through HUD-оверлей (Win32)
├── Models/
│   └── HudConfig.cs             # Модель конфигурации и состояние трека
├── Services/
│   ├── AudioCaptureService.cs   # Захват системного звука (WASAPI Loopback + FFT)
│   ├── HdArtworkService.cs      # Загрузка HD-обложек (iTunes / Deezer)
│   ├── HotkeyService.cs         # Глобальные горячие клавиши Windows
│   ├── LocalServerService.cs    # Локальный HTTP / WebSocket сервер (Control Deck + OBS)
│   ├── LyricsService.cs         # Получение синхронных текстов песен (LRCLIB)
│   └── MediaSessionService.cs   # Интеграция с Windows SMTC
├── www/
│   ├── index.html / app.js      # Интерфейс управления (Control Deck) и live-предпросмотр
│   ├── overlay.html / overlay.js# WebGL/Canvas-движок 9 визуализаторов, часов и текстов
│   └── styles.css               # Стили Control Deck
├── assets/
│   ├── app.ico                  # Иконка приложения
│   └── demo.gif                 # Демонстрация работы
├── OWHudVisualizer.csproj
├── Program.cs
└── build.bat                    # Сборка Release win-x64
```
