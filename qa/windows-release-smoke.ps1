$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$false
$root=Join-Path $env:RUNNER_TEMP 'Noir-Windows-QA'
$qa=Join-Path $env:GITHUB_WORKSPACE 'qa-results'
New-Item $root,$qa -ItemType Directory -Force | Out-Null
$env:QA_OUT=$qa
$summary=[ordered]@{package='windows-v1.1.0-rc.1';os=(Get-CimInstance Win32_OperatingSystem).Caption;architecture=$env:PROCESSOR_ARCHITECTURE;archiveHash='';profiles=@();engineVersion='';driver='not run';ui='not run';limitations='No Russian ISP or desktop Windows 10/11 equivalence; no actual internet traffic modified; no Telegram component installed.'}
function Save-QA { $summary | ConvertTo-Json -Depth 9 | Set-Content -Encoding utf8 (Join-Path $qa 'release-result.json') }
function Invoke-Bounded([string]$exe,[string]$arg,[string]$working,[string]$log,[int]$seconds=20){
 $stdout=Join-Path $qa "$log.out.txt";$stderr=Join-Path $qa "$log.err.txt"
 $proc=Start-Process -FilePath $exe -ArgumentList $arg -WorkingDirectory $working -PassThru -RedirectStandardOutput $stdout -RedirectStandardError $stderr -WindowStyle Hidden
 try {
   if(-not $proc.WaitForExit($seconds*1000)){try{$proc.Kill($true);$null=$proc.WaitForExit(5000)}catch{};return -999}
   return $proc.ExitCode
 } finally { $proc.Dispose() }
}
try {
 $zip=Join-Path $root 'release.zip'
 if ($env:QA_LOCAL_ZIP) { Copy-Item $env:QA_LOCAL_ZIP $zip; $summary.package='windows-v1.4.0 (local candidate)' } else { Invoke-WebRequest 'https://github.com/HellReiser-GIF/KINQ-NOIR/releases/download/windows-v1.1.0-rc.1/KINQ-NOIR-Windows-1.1-PUBLIC.zip' -OutFile $zip }
 $hash=(Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant();$summary.archiveHash=$hash
 if($env:QA_LOCAL_ZIP){$expected=$env:QA_EXPECTED_SHA}else{$expected='f8de13c28745ae0950fd96958e9ee1fac3302a181ea7b26f0da7a82e3f13985e'}
 if($hash -ne $expected){throw 'Public asset SHA256 mismatch'}
 Expand-Archive $zip (Join-Path $root 'extract') -Force
 $exes=@(Get-ChildItem (Join-Path $root 'extract') -Recurse -Filter ZapretManager.exe -File);if($exes.Count -ne 1){throw 'Expected one published application'};$manager=$exes[0].FullName;$install=$exes[0].Directory.FullName;$bin=Join-Path $install 'bin';$engine=Join-Path $bin 'winws2.exe'
 $summary.managerFileVersion=(Get-Item $manager).VersionInfo.FileVersion
 if ($env:QA_LOCAL_ZIP -and $summary.managerFileVersion -ne '1.4.0.0'){throw "Candidate version mismatch: $($summary.managerFileVersion)"}
 $profiles=@(Get-ChildItem $install -File -Filter '*.bat' | Where-Object Name -NotMatch '^service');if($env:QA_LOCAL_ZIP){
   $stockCount=@($profiles | Where-Object Name -NotMatch '^kinq-split-').Count
   $generatedCount=@($profiles | Where-Object Name -Match '^kinq-split-').Count
   if($stockCount -ne 24 -or $generatedCount -ne 48){throw 'Expected stock plus distinct verified compatibility pack'}
   dotnet run --project qa/strategy-pack/StrategyPack.csproj -c Release -- verify $install
   if($LASTEXITCODE -ne 0){throw 'Compatibility pack validation failed'}
   $summary.stockProfiles=$stockCount; $summary.generatedProfiles=$generatedCount; $env:QA_PACK_COUNT=[string]$generatedCount
 } elseif($profiles.Count -ne 24){throw 'Expected 24 shipped BAT profiles'}
 $summary.expectedProfiles=$profiles.Count
 $v=Invoke-Bounded $engine '--version' $bin 'engine-version';$summary.engineVersion=(Get-Content (Join-Path $qa 'engine-version.out.txt') -Raw).Trim();if($v -ne 0){throw "engine version exit $v"}
 # Reproduce only the file initialization from service.bat :load_user_lists.
 # No service, scheduled task, registry, DNS or packet filter changes.
 $listdir=Join-Path $install 'lists'
 $required=@{'ipset-exclude-user.txt'='203.0.113.113/32';'list-general-user.txt'="# Never leave this file empty`r`ndomain.example.abc";'list-exclude-user.txt'='domain.example.abc'}
 foreach($name in $required.Keys){$file=Join-Path $listdir $name;if(-not(Test-Path $file)){Set-Content -Path $file -Encoding ascii -Value $required[$name]}}
 foreach($profile in $profiles){
  # Read the original shipped BAT's argument string, never execute service.bat or start network filters.
  $text=Get-Content $profile.FullName -Raw -Encoding utf8
  $m=[regex]::Match($text,'(?ims)^start\s+[^\r\n]*?"%BIN%winws2\.exe"\s*(.*)\z')
  if(-not $m.Success){$summary.profiles+=@{name=$profile.Name;result='parse-failed'};continue}
  $arg=$m.Groups[1].Value -replace '\^\s*\r?\n',' ' -replace '[\r\n]+',' '
  $arg=$arg.Replace('%BIN%',"$bin\").Replace('%LUA%',"$install\lua\").Replace('%LISTS%',"$install\lists\").Replace('%GameFilterTCP%','12').Replace('%GameFilterUDP%','12').Replace('%GameFilter%','12').Replace('%YoutubeWSOptions%','').Replace('%YoutubeWSProfile%','')
  if($arg -match '%[A-Za-z0-9_]+%'){$summary.profiles+=@{name=$profile.Name;result='unexpanded-variable'};continue}
  $i=$summary.profiles.Count+1
  $attempts=@()
  # Windows status 0xC0000142 (signed -1073741502) with completely empty process
  # output means the executable never reached CLI validation. Two independent CI
  # runs hit this before main() on different stock/generated profiles. Preserve
  # every attempt, pause for process teardown, and retry this exact OS launch
  # status only. A genuine engine error or timeout is never retried or accepted.
  for($attempt=1;$attempt -le 3;$attempt++){
    $label=if($attempt -eq 1){"profile-$i"}else{"profile-$i-retry-$attempt"}
    $code=Invoke-Bounded $engine ('--dry-run '+$arg.Trim()) $bin $label 20
    $stdoutBytes=(Get-Item -LiteralPath (Join-Path $qa "$label.out.txt")).Length
    $stderrBytes=(Get-Item -LiteralPath (Join-Path $qa "$label.err.txt")).Length
    $retryable=($code -eq -1073741502 -and $stdoutBytes -eq 0 -and $stderrBytes -eq 0)
    $attempts+=@{attempt=$attempt;exitCode=$code;stdoutBytes=$stdoutBytes;stderrBytes=$stderrBytes;retryableOsLaunch=$retryable}
    if($code -eq 0 -or -not $retryable -or $attempt -eq 3){break}
    Write-Host "$($profile.Name): OS process initialization failed (0xC0000142, no output), retry $attempt after teardown"
    Start-Sleep -Milliseconds 1000
  }
  $summary.profiles+=@{name=$profile.Name;exitCode=$code;attempts=$attempts;result=if($code -eq 0){'pass'}else{'fail'}}
  Write-Host "$($profile.Name): dry-run exit $code (attempts=$($attempts.Count))"
  # Do not spin up 72 Cygwin-hosted processes back-to-back at sub-100ms cadence.
  Start-Sleep -Milliseconds 250
 }
 # Safe open/close of actual bundled WinDivert driver. The false filter matches zero packets; no traffic is captured or changed.
 try {
  $before=@(Get-CimInstance Win32_SystemDriver | Where-Object Name -Like 'WinDivert*' | ForEach-Object Name)
  $lib=(Join-Path $bin 'WinDivert.dll').Replace([string][char]92,([string][char]92+[string][char]92))
  $src="using System; using System.Runtime.InteropServices; public static class NativeDivert { [DllImport(`"$lib`",CharSet=CharSet.Ansi,SetLastError=true,CallingConvention=CallingConvention.Cdecl)] public static extern IntPtr WinDivertOpen(string filter,int layer,short priority,ulong flags); [DllImport(`"$lib`",SetLastError=true,CallingConvention=CallingConvention.Cdecl)] public static extern bool WinDivertClose(IntPtr h); }"
  Add-Type -TypeDefinition $src
  $h=[NativeDivert]::WinDivertOpen('false',0,0,[uint64]5)
  $err=[Runtime.InteropServices.Marshal]::GetLastWin32Error()
  if($h -eq [IntPtr](-1) -or $h -eq [IntPtr]::Zero){$summary.driver="safe open failed Win32=$err"}else{if(-not [NativeDivert]::WinDivertClose($h)){throw 'WinDivertClose failed'};$summary.driver='safe open/close passed (false filter)'}
 } catch { $summary.driver='driver test failed: '+$_.Exception.Message } finally {
  # Only remove a driver installed by this isolated test, never a pre-existing service.
  if($null -ne $before){Get-CimInstance Win32_SystemDriver | Where-Object { $_.Name -Like 'WinDivert*' -and $_.Name -notin $before } | ForEach-Object { & sc.exe stop $_.Name | Out-Null; & sc.exe delete $_.Name | Out-Null }}
 }
 Save-QA

 if($env:QA_LOCAL_ZIP){
   # Fresh isolated settings: no remembered engine path. The real published launcher must choose
   # the verified bundle beside itself, even when launched with an unrelated working directory.
   $fresh=Join-Path $root 'fresh-start';New-Item $fresh -ItemType Directory -Force|Out-Null
   $freshSettings=Join-Path $fresh 'settings.json'
   @{AutoCheckUpdatesEnabled=$false;AutoUpdateIpSetOnStartupEnabled=$false;TgWsProxyAutoCheckUpdatesEnabled=$false;StartWithWindowsEnabled=$false;StartWithWindowsPreferenceInitialized=$true;CloseToTrayEnabled=$false} | ConvertTo-Json | Set-Content -Encoding utf8 $freshSettings
   $beforePids=@(Get-Process -Name winws,winws2 -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Id)
   $beforeFiles=@(Get-ChildItem -LiteralPath $install -File -Filter '*.bat' | ForEach-Object { @{path=$_.FullName;sha=(Get-FileHash -LiteralPath $_.FullName).Hash} })
   $freshApp=Start-Process $manager -WorkingDirectory $fresh -ArgumentList ('--settings-directory="'+$fresh+'"') -PassThru -WindowStyle Hidden
   try {
     $done=$false
     for($attempt=0;$attempt -lt 50;$attempt++){
       if($freshApp.HasExited){throw "Fresh portable startup exited: $($freshApp.ExitCode)"}
       $saved=Get-Content -LiteralPath $freshSettings -Raw | ConvertFrom-Json
       if($saved.LastInstallationPath){$done=$true;break}
       Start-Sleep -Milliseconds 500
     }
     if(-not $done -or [IO.Path]::GetFullPath($saved.LastInstallationPath) -ine [IO.Path]::GetFullPath($install)){throw 'Fresh startup did not attach the packaged folder'}
     $newPids=@(Get-Process -Name winws,winws2 -ErrorAction SilentlyContinue | Where-Object Id -NotIn $beforePids)
     if($newPids.Count){throw 'Fresh startup started a new engine process'}
     foreach($file in $beforeFiles){if((Get-FileHash -LiteralPath $file.path).Hash -cne $file.sha){throw 'Fresh startup changed an existing profile'}}
     $summary.freshPortableAttach='verified bundled location with separate working directory, unchanged profiles and no new engine process'
   } finally {if(-not $freshApp.HasExited){try{$freshApp.Kill($true);$null=$freshApp.WaitForExit(5000)}catch{}};$freshApp.Dispose()}
   Save-QA
 }

 # Test the released binary, do not start a system service or apply a live network profile.
 $settings=Join-Path $root 'isolated';New-Item $settings -ItemType Directory -Force|Out-Null
 $attachedInstall=$install
 if($env:QA_LOCAL_ZIP){
   # Simulate the real manager updater preserving the prior stable 24-profile engine folder.
   # The independent fixture exercises the exact InstallDefaultPack method used by the live
   # app, then isolated UI loads that migrated directory. No isolated system guard is changed.
   $priorZip=Join-Path $settings 'previous-stable.zip'
   Invoke-WebRequest 'https://github.com/HellReiser-GIF/KINQ-NOIR/releases/download/windows-v1.2.1/KINQ-NOIR-Windows-1.2.1-PUBLIC.zip' -OutFile $priorZip
   if((Get-FileHash -LiteralPath $priorZip).Hash.ToLowerInvariant() -ne '8b6d3abd9dbbe00ecc4791d8943823677abeef791eb8aff1bc58b3ea07097cb0'){throw 'Old stable fixture hash mismatch'}
   Expand-Archive -LiteralPath $priorZip -DestinationPath (Join-Path $settings 'old-engine')
   $attachedInstall=Join-Path $settings 'old-engine/KINQ-NOIR-Windows-1.2.1-PUBLIC'
   $oldProfiles=@(Get-ChildItem -LiteralPath $attachedInstall -File -Filter '*.bat' | Where-Object Name -NotMatch '^service')
   if($oldProfiles.Count -ne 24){throw 'Expected 24 strategies in previous stable fixture'}
   $summary.oldProfileCountBeforeUpdate=$oldProfiles.Count
   # Preserve every existing file byte-for-byte, including a synthetic user list.
   $userList=Join-Path $attachedInstall 'lists/kinq-migration-user-fixture.txt'
   [IO.File]::WriteAllText($userList,"example.org"+[Environment]::NewLine,[Text.UTF8Encoding]::new($false))
   $existing=@(Get-ChildItem -LiteralPath $attachedInstall -Recurse -File | ForEach-Object {
     @{ path=$_.FullName; sha=(Get-FileHash -LiteralPath $_.FullName).Hash }
   })
   dotnet run --project qa/strategy-pack/StrategyPack.csproj -c Release -- migrate $attachedInstall
   if($LASTEXITCODE -ne 0){throw 'Migration of previous stable engine failed'}
   dotnet run --project qa/strategy-pack/StrategyPack.csproj -c Release -- migrate $attachedInstall
   if($LASTEXITCODE -ne 0){throw 'Idempotent migration check failed'}
   foreach($file in $existing){
     if(!(Test-Path -LiteralPath $file.path -PathType Leaf) -or (Get-FileHash -LiteralPath $file.path).Hash -cne $file.sha){throw 'Migration changed an existing file'}
   }
   $migrated=@(Get-ChildItem -LiteralPath $attachedInstall -File -Filter '*.bat' | Where-Object Name -NotMatch '^service')
   if($migrated.Count -ne $summary.expectedProfiles){throw 'Migration did not make all additional profiles available'}
   $summary.oldProfileCountAfterUpdate=$migrated.Count
   $summary.oldFilesPreserved=$existing.Count
   # Additionally exercise the CURRENT public 1.3.9 package as the old installation.
   # The original 1.2.1 -> 72-profile migration assertions above remain unchanged.
   $public139=Join-Path $settings 'previous-1.3.9-stable.zip'
   Invoke-WebRequest 'https://github.com/HellReiser-GIF/KINQ-NOIR/releases/download/windows-v1.3.9/KINQ-NOIR-Windows-1.3.9-PUBLIC.zip' -OutFile $public139
   if((Get-FileHash -LiteralPath $public139).Hash.ToLowerInvariant() -cne 'bf8e956f1778aabe35da1186d28c069618a12cf965ff1e0b41e29c9da9cd6305' -or (Get-Item -LiteralPath $public139).Length -ne 73348110){throw 'Current stable 1.3.9 archive identity mismatch'}
   $old139Extract=Join-Path $settings 'old-1.3.9'; Expand-Archive -LiteralPath $public139 -DestinationPath $old139Extract
   $old139=Join-Path $old139Extract 'KINQ-NOIR-Windows-1.3.9-PUBLIC'
   $oldManager=Join-Path $old139 'ZapretManager.exe'
   if(!(Test-Path -LiteralPath $oldManager) -or (Get-Item -LiteralPath $oldManager).VersionInfo.FileVersion -cne '1.3.9.0'){throw 'Current stable old EXE missing or wrong version'}
   $currentProfiles=@(Get-ChildItem -LiteralPath $old139 -File -Filter '*.bat' | Where-Object Name -NotMatch '^service')
   if($currentProfiles.Count -ne 72){throw 'Expected all 72 profiles in published 1.3.9 fixture'}
   $oldList=Join-Path $old139 'lists/kinq-promotion-user-fixture.txt'
   [IO.File]::WriteAllText($oldList,"example.org"+[Environment]::NewLine,[Text.UTF8Encoding]::new($false))
   $old139Files=@(Get-ChildItem -LiteralPath $old139 -Recurse -File | ForEach-Object {@{path=$_.FullName;sha=(Get-FileHash -LiteralPath $_.FullName).Hash}})
   dotnet run --project qa/strategy-pack/StrategyPack.csproj -c Release -- migrate $old139
   if($LASTEXITCODE -ne 0){throw 'Current stable 1.3.9 migration failed'}
   dotnet run --project qa/strategy-pack/StrategyPack.csproj -c Release -- migrate $old139
   if($LASTEXITCODE -ne 0){throw 'Current stable 1.3.9 idempotence failed'}
   foreach($file in $old139Files){if(!(Test-Path -LiteralPath $file.path -PathType Leaf) -or (Get-FileHash -LiteralPath $file.path).Hash -cne $file.sha){throw 'Current stable 1.3.9 migration changed an old file'}}
   if(@(Get-ChildItem -LiteralPath $old139 -File -Filter '*.bat' | Where-Object Name -NotMatch '^service').Count -ne 72){throw 'Current stable strategy migration changed profile count'}
   # Exercise exact production updater extraction/PE metadata/archive/launch-target checks,
   # using only a local synthetic release catalog. No private traffic, public update, or publication.
   $env:QA_PROMOTION_UPGRADE='1'
   $env:QA_PROMOTION_OLD_ARCHIVE=$public139; $env:QA_PROMOTION_OLD_ROOT=$old139
   $env:QA_PROMOTION_NEW_ARCHIVE=$zip; $env:QA_PROMOTION_STAGE_ROOT=Join-Path $settings 'prepared-new-version'
   $env:QA_PROMOTION_EVIDENCE=Join-Path $qa 'promotion-upgrade-result.json'
   try {
     dotnet test Tests/ZapretManager.Tests.csproj -c Release --filter 'FullyQualifiedName~ActualStable139ToCandidate140StagesUnderSeparateVerifiedFolder' --logger 'trx;LogFileName=promotion-upgrade.trx' --results-directory $qa
     if($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $env:QA_PROMOTION_EVIDENCE)){throw 'Actual package updater fixture failed or skipped'}
     $upgrade=Get-Content -LiteralPath $env:QA_PROMOTION_EVIDENCE -Raw | ConvertFrom-Json
     if($upgrade.verifiedLaunchTarget -ne $true -or $upgrade.separateInstall -ne $true -or $upgrade.syntheticCatalogOnly -ne $true -or $upgrade.oldVersion -ne '1.3.9' -or $upgrade.newVersion -ne '1.4.0' -or $upgrade.newHash -cne $hash -or $upgrade.oldFilesPreserved -ne $old139Files.Count){throw 'Actual updater preparation evidence mismatch'}
     $manager=[string]$upgrade.newExe
     if(!(Test-Path -LiteralPath $manager) -or !$manager.StartsWith($env:QA_PROMOTION_STAGE_ROOT+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Updater launch target escaped isolated root'}
     $install=[IO.Path]::GetDirectoryName($manager)
   } finally {Remove-Item Env:QA_PROMOTION_UPGRADE -ErrorAction SilentlyContinue}
   # The prior settings pointer remains the exact current stable engine folder. Subsequent
   # actual WebView and restart tests now launch the updater-prepared 1.4.0 executable.
   $attachedInstall=$old139
   $summary.promotionOldProfileCount=72
   $summary.promotionOldFilesPreserved=$old139Files.Count
   $summary.promotionOldHash=$upgrade.oldHash
   $summary.promotionNewHash=$upgrade.newHash
   $summary.promotionVerifiedLaunchTarget=$true
   Save-QA
 }
 @{LastInstallationPath=$attachedInstall;AutoCheckUpdatesEnabled=$false;AutoUpdateIpSetOnStartupEnabled=$false;TgWsProxyAutoCheckUpdatesEnabled=$false;StartWithWindowsEnabled=$false;StartWithWindowsPreferenceInitialized=$true;CloseToTrayEnabled=$false} | ConvertTo-Json | Set-Content -Encoding utf8 (Join-Path $settings 'settings.json')
 if($env:QA_LOCAL_ZIP){
   $journal=Join-Path $settings 'noir-action-journal-v1.txt'
   [IO.File]::WriteAllText($journal,"CHECK_FAILED`nDIAGNOSTIC_COMPLETED`nUPDATE_CURRENT`nCHECK_FAILED",[Text.UTF8Encoding]::new($false))
   $journalHash=(Get-FileHash -LiteralPath $journal).Hash.ToLowerInvariant()
   $env:QA_JOURNAL_PATH=$journal
   $env:QA_JOURNAL_FIXTURE='1'
   $env:QA_LAYOUT_TEST='1'
   $env:QA_LAYOUT_SETTINGS_PATH=Join-Path $settings 'settings.json'
 }
 if($env:QA_LOCAL_ZIP){
   # Start the ACTUAL published old manager with the same isolated settings and
   # journal which the updater-prepared EXE will consume. Do not invoke live update
   # from 1.3.9 because the public catalog still correctly points to 1.3.9.
   $beforePids=@(Get-Process -Name winws,winws2 -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Id)
   $oldApp=Start-Process $oldManager -WorkingDirectory $old139 -ArgumentList ('--settings-directory="'+$settings+'"') -PassThru
   try {
     $oldUi=$false
     for($attempt=0;$attempt -lt 60;$attempt++){
       $oldApp.Refresh();if($oldApp.HasExited){throw "Old stable 1.3.9 exited unexpectedly: $($oldApp.ExitCode)"}
       if($oldApp.MainWindowTitle -eq 'KINQ ZAPRET / NOIR 1.3.9'){$oldUi=$true;break}; Start-Sleep -Milliseconds 1000
     }
     if(!$oldUi){throw 'Old stable 1.3.9 UI title did not appear'}
     $oldSettings=Get-Content -LiteralPath (Join-Path $settings 'settings.json') -Raw | ConvertFrom-Json
     if([IO.Path]::GetFullPath([string]$oldSettings.LastInstallationPath) -ine [IO.Path]::GetFullPath($old139)){throw 'Old stable engine pointer was not preserved'}
     if($null -ne (Get-Process -Name winws,winws2 -ErrorAction SilentlyContinue | Where-Object Id -NotIn $beforePids)){throw 'Old stable launch started a new network engine process'}
     if(!$oldApp.CloseMainWindow() -or !$oldApp.WaitForExit(15000)){throw 'Old stable app did not close normally before update'}
     if((Get-FileHash -LiteralPath $journal).Hash.ToLowerInvariant() -cne $journalHash){throw 'Old stable app launch changed synthetic journal'}
     $summary.promotionOldUi='1.3.9 actual process and engine pointer verified; closed normally without starting engine'
     Save-QA
   } finally {if(!$oldApp.HasExited){try{$oldApp.Kill($true);$null=$oldApp.WaitForExit(5000)}catch{}};$oldApp.Dispose()}
 }
 $env:WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS='--remote-debugging-address=127.0.0.1 --remote-debugging-port=9223'
 $app=Start-Process $manager -WorkingDirectory $install -ArgumentList ('--settings-directory="'+$settings+'"') -PassThru
 try {
  node (Join-Path $env:GITHUB_WORKSPACE 'qa/windows-webview.mjs');$exit=$LASTEXITCODE
  if($exit -ne 0){throw "Actual WebView2 test failed (exit $exit)"}
  if($env:QA_LOCAL_ZIP){
   $webview=Get-Content -LiteralPath (Join-Path $qa 'webview-result.json') -Raw | ConvertFrom-Json
   $evidence=$webview.journal
   if($null -eq $evidence -or $evidence.filteringPreserved -ne $true -or $evidence.soakPreserved -ne $true -or
      @($evidence.filteredPages).Count -ne 2 -or 'Компоненты' -cnotin $evidence.filteredPages -or 'Контроль и откат' -cnotin $evidence.filteredPages -or
      $evidence.initialSha256 -cne $journalHash){throw 'Missing independent read-only journal/filter verification'}
   $allowed=if($webview.updateOutcome -ceq 'checked-no-update'){@('UPDATE_CURRENT')}elseif($webview.updateOutcome -ceq 'unavailable'){@('CHECK_FAILED','CHECK_CANCELLED')}else{@()}
   if($evidence.updaterCode -cnotin $allowed){throw 'Explicit updater emitted an unexpected journal event'}
   $expectedCodes=$evidence.updaterCode+"`nCHECK_FAILED`nDIAGNOSTIC_COMPLETED`nUPDATE_CURRENT`nCHECK_FAILED"
   if([IO.File]::ReadAllText($journal,[Text.Encoding]::ASCII) -cne $expectedCodes){throw 'Explicit update or soak changed journal beyond the single expected event'}
   $finalHash=(Get-FileHash -LiteralPath $journal).Hash.ToLowerInvariant()
   if($evidence.afterUpdateSha256 -cne $finalHash -or $evidence.afterSoakSha256 -cne $finalHash){throw 'Action journal bytes did not match update/soak evidence'}
   $summary.actionJournalPreserved=$true
   $summary.actionJournalUpdaterCode=$evidence.updaterCode
  }
  if($env:QA_LOCAL_ZIP){
   $app.Refresh(); $summary.windowTitle=$app.MainWindowTitle
   $expectedTitle="KINQ NOIR $((Get-Item $manager).VersionInfo.ProductVersion)"
   if($summary.windowTitle -ne $expectedTitle){throw "Window title mismatch: expected $expectedTitle; got $($summary.windowTitle)"}
  }
  if($exit -eq 0){$summary.ui='11/11 actual WebView2 pages rendered'}else{$summary.ui="actual application UI test failed (exit $exit)"}
 } finally {
   if(-not $app.HasExited){try{if($env:QA_LAYOUT_TEST -eq '1' -and $app.CloseMainWindow()){$null=$app.WaitForExit(5000)};if(-not $app.HasExited){$app.Kill($true);$null=$app.WaitForExit(5000)}}catch{}}
   $app.Dispose()
 }
 if($env:QA_LAYOUT_TEST -eq '1'){
   if($null -eq $webview.layout -or $webview.layout.restartReady -ne $true -or $webview.layout.nativeSettingsUnchanged -ne $true){throw 'Missing native visual customization evidence'}
   # Wait for the previous isolated WebView debugging listener to exit before launching again.
   $closed=$false
   for($i=0;$i -lt 35;$i++){
     try { $null=Invoke-RestMethod 'http://127.0.0.1:9223/json/list' -TimeoutSec 1 } catch {$closed=$true;break}
     Start-Sleep -Milliseconds 500
   }
   if(-not $closed){throw 'Isolated WebView listener did not close before layout restart'}
   $reopened=Start-Process $manager -WorkingDirectory $install -ArgumentList ('--settings-directory="'+$settings+'"') -PassThru
   try {
     node (Join-Path $env:GITHUB_WORKSPACE 'qa/windows-interface-layout-restart.mjs')
     if($LASTEXITCODE -ne 0){throw 'Restarted native layout verification failed'}
     $restart=Get-Content -LiteralPath (Join-Path $qa 'layout-restart-result.json') -Raw | ConvertFrom-Json
     if($restart.persisted -ne $true -or $restart.reset -ne $true){throw 'Missing restart persistence/reset evidence'}
     if((Get-FileHash -LiteralPath $journal).Hash.ToLowerInvariant() -cne $finalHash){throw 'Restarted layout test changed action journal bytes'}
     $summary.interfaceLayout='simple, custom, advanced, hidden routes, native settings bytes and restart verified'
     foreach($file in $old139Files){if(!(Test-Path -LiteralPath $file.path -PathType Leaf) -or (Get-FileHash -LiteralPath $file.path).Hash -cne $file.sha){throw 'Actual old→new UI/update/restart changed a file in the former stable engine folder'}}
     $saved=Get-Content -LiteralPath (Join-Path $settings 'settings.json') -Raw | ConvertFrom-Json
     if([IO.Path]::GetFullPath([string]$saved.LastInstallationPath) -ine [IO.Path]::GetFullPath($old139)){throw 'Installed candidate changed the saved prior engine pointer'}
     $summary.promotionOldFilesVerifiedAfterRestart=$true
     $summary.promotionOldEnginePointerPreserved=$true
   } finally {if(-not $reopened.HasExited){try{$reopened.Kill($true);$null=$reopened.WaitForExit(5000)}catch{}};$reopened.Dispose()}
 }
 Save-QA
} finally {Save-QA;Get-Content (Join-Path $qa 'release-result.json') -Raw}
if($summary.profiles.Count -ne $summary.expectedProfiles -or @($summary.profiles|Where-Object result -ne 'pass').Count -gt 0 -or $summary.ui -notlike '11/11*' -or $summary.driver -notlike 'safe open/close passed*'){exit 1}
