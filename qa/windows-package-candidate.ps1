$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$true
$root=Join-Path $env:RUNNER_TEMP 'Noir-Windows-Candidate'
$dist=Join-Path $env:GITHUB_WORKSPACE 'candidate-dist'
New-Item $root,$dist -ItemType Directory -Force | Out-Null
$priorZip=Join-Path $root 'prior.zip'
Invoke-WebRequest 'https://github.com/HellReiser-GIF/KINQ-NOIR/releases/download/windows-v1.1.0-rc.1/KINQ-NOIR-Windows-1.1-PUBLIC.zip' -OutFile $priorZip
if((Get-FileHash $priorZip).Hash.ToLowerInvariant() -ne 'f8de13c28745ae0950fd96958e9ee1fac3302a181ea7b26f0da7a82e3f13985e'){throw 'Previous package hash mismatch'}
Expand-Archive $priorZip (Join-Path $root 'extract')
$old=Join-Path $root 'extract/KINQ-NOIR-Windows-1.1-PUBLIC'
$folder=Join-Path $root 'KINQ-NOIR-Windows-1.4.0-PUBLIC'
Move-Item $old $folder
$pub=Join-Path $root 'publish'
dotnet publish ZapretManager.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false -o $pub
if(!(Test-Path (Join-Path $pub 'ZapretManager.exe'))){throw 'Published manager missing'}
Get-ChildItem $pub -Force | Where-Object Extension -ne '.pdb' | Copy-Item -Destination $folder -Recurse -Force
foreach($name in 'LICENSE','THIRD-PARTY-NOTICES.md','SOURCE-NOTICES.txt','PROFILE-CATALOG.txt','START-RU.txt','CHANGELOG.md'){if(Test-Path $name){Copy-Item $name (Join-Path $folder $name) -Force}}
Copy-Item 'docs' (Join-Path $folder 'docs') -Recurse -Force
$start=Join-Path $folder '00-НАЧАТЬ-ЗДЕСЬ.txt'
@'
KINQ NOIR 1.4.0 — Windows 10/11 x64

1. Распакуйте весь архив в постоянную папку, запустите ZapretManager.exe.
2. При первом запуске папка из распакованного комплекта определяется автоматически. Если папка не найдена, откройте «Компоненты» → «Ещё» → «Подключить папку». Включение сетевого профиля требует отдельного действия пользователя.
3. Настройки → Интерфейс: простой, расширенный или свой режим; все разделы доступны через «Ещё».
4. Проверка обновлений приложения выполняется из KINQ NOIR: официальные релизы GitHub, контроль SHA-256, установка с подтверждением. Старый каталог сохраняется; не удаляйте его, пока служба использует прежнее ядро.
5. Если требуется WebView2, установите официальный Microsoft Edge WebView2 Runtime: https://developer.microsoft.com/microsoft-edge/webview2/
6. Не отключайте Defender и брандмауэр. Работа сети зависит от провайдера.
7. Подробности и исходники: https://github.com/HellReiser-GIF/KINQ-NOIR
Лицензии и уведомления сохранены. Публичная сборка без личной фотографии и данных.
'@ | Set-Content -Encoding utf8 $start
dotnet run --project qa/strategy-pack/StrategyPack.csproj -c Release -- generate $folder
$manifest=Join-Path $folder 'SHA256SUMS.txt'
Remove-Item $manifest -Force
Get-ChildItem $folder -Recurse -File | Sort-Object FullName | ForEach-Object {"$((Get-FileHash $_.FullName).Hash.ToLowerInvariant())  $([IO.Path]::GetRelativePath($folder,$_.FullName).Replace([char]92,[char]47))"} | Set-Content -Encoding utf8 $manifest
# Signed seq6 is exercised only by source QA, never packaged as an active/update fixture.
if(@(Get-ChildItem -LiteralPath $folder -Recurse -File | Where-Object Name -eq 'strategy-catalog-seq6.json').Count -ne 0){throw 'QA signed fixture leaked into candidate package'}
$zip=Join-Path $dist 'KINQ-NOIR-Windows-1.4.0-PUBLIC.zip'
Compress-Archive -Path $folder -DestinationPath $zip -CompressionLevel Optimal
$sha=(Get-FileHash $zip).Hash.ToLowerInvariant()
"$sha  $([IO.Path]::GetFileName($zip))" | Set-Content -Encoding ascii (Join-Path $dist 'SHA256SUMS.txt')
"QA_LOCAL_ZIP=$zip" | Out-File $env:GITHUB_ENV -Encoding utf8 -Append
"QA_EXPECTED_SHA=$sha" | Out-File $env:GITHUB_ENV -Encoding utf8 -Append
Write-Host "Candidate prepared: $zip SHA256=$sha"
