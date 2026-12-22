# KINQ NOIR

Один проект, две сборки. Бесплатные предварительные выпуски с открытым исходным кодом.

## Скачать

| Платформа | Версия | Загрузка |
|---|---|---|
| Windows 10/11 x64 | 1.1 Public (RC) | [Скачать ZIP с EXE и ядром](https://github.com/HellReiser-GIF/KINQ-NOIR/releases/download/windows-v1.1.0-rc.1/KINQ-NOIR-Windows-1.1-PUBLIC.zip) · [выпуск](https://github.com/HellReiser-GIF/KINQ-NOIR/releases/tag/windows-v1.1.0-rc.1) |
| Android 12+ и Android TV | 1.0.0 (RC) | [Скачать APK](https://github.com/HellReiser-GIF/KINQ-NOIR-Mobile/releases/download/v1.0.0-rc.1/KINQ-NOIR-Mobile-1.0.0.apk) · [мобильный проект и исходники](https://github.com/HellReiser-GIF/KINQ-NOIR-Mobile) |

## Windows

KINQ NOIR Windows — изменённый интерфейс Zapret Manager с локальным сетевым ядром Flowseal/Zapret. Предусмотрены 24 профиля, управление профилями и списками доменов, Smart Split, игровые настройки, диагностика и откат настроек. Удалённый VPN-сервер не требуется; работа зависит от сети и провайдера. Приложение не обеспечивает анонимность или дополнительное шифрование.

1. Распакуйте весь Windows ZIP в постоянную папку.
2. Откройте `ZapretManager.exe`. Ядро, профили и необходимые файлы находятся рядом с ним.
3. Если требуется, установите [официальный Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/).
4. Выберите профиль и запустите его осознанно; Windows может запросить права администратора для сетевых изменений. Пошаговая инструкция в ZIP (`00-НАЧАТЬ-ЗДЕСЬ.txt`, `START-RU.txt`).

Публичная сборка сохраняет функции 1.1, использует фирменный геометрический логотип вместо личной фотографии и не содержит старых пользовательских настроек. Старые личные сборки не изменены.

### Проверки

Windows EXE собран из исходников для win-x64, Web UI прошёл проверку TypeScript и 10 автоматических тестов. Содержимое портативного архива сверено, ядро Flowseal и 24 профиля сохранены без изменений. Запуск на чистой Windows и работа сетевого ядра в реальном подключении не проверены, поэтому релиз помечен как предварительный. APK запущен на телефоне; Android TV требует отдельного теста. Проверяйте хеши перед установкой.

### Исходники и лицензии

Этот репозиторий содержит исходники Windows-менеджера. Менеджер основан на [Valturere Zapret Manager](https://github.com/Valturere/zapretmanager-desktop), MIT; исходное сетевое ядро из официального [Flowseal 2.0.0](https://github.com/Flowseal/zapret-discord-youtube/releases/tag/2.0.0). Сохранены [MIT License](LICENSE), [Third-party notices](THIRD-PARTY-NOTICES.md), лицензии и ссылки на исходники сторонних компонентов в портативном ZIP. Android имеет отдельную лицензию GPL-3.0 в [мобильном репозитории](https://github.com/HellReiser-GIF/KINQ-NOIR-Mobile). KINQ NOIR не является официальной сборкой перечисленных upstream-проектов. Соблюдайте применимые законы и правила сервисов.

Для сборки Windows: .NET SDK 10, Node.js, `npm ci` в `Preview/web`, затем `dotnet publish ZapretManager.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true`. В репозитории нет бинарного сетевого ядра; готовый комплект опубликован в релизе. Оригинальная документация сохранена в `docs/upstream`.
