# Разработка и проверка Windows

Исходники менеджера: MIT. Подготовьте .NET SDK 10, Node.js и средства сборки Windows. В `Preview/web` установите зависимости через `npm ci`; соберите EXE:

```powershell
dotnet publish ZapretManager.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true
```

Сетевое ядро не входит в исходники менеджера; комплект в релизе использует неизменённые компоненты Flowseal 2.0.0. Лицензии и ссылки на исходники: [SOURCE-NOTICES](../SOURCE-NOTICES.txt), [THIRD-PARTY-NOTICES](../THIRD-PARTY-NOTICES.md).

Выполнены: компиляция win-x64, TypeScript, 10 автоматических тестов UI, отдельные проверки логики профилей, памяти сетей, игровой защиты и контроля доступности. Целостность ZIP проверена; содержимое сетевого ядра и 24 профилей соответствует исходному комплекту. Полноценный запуск на чистой Windows и работа сетевого ядра в реальном подключении не подтверждены. Выпуск RC.
