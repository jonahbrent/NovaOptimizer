// Nova Optimizer - tweak catalog.
// Every toggle tweak is a list of actions. The engine backs up the original
// state of each action before applying, so Revert restores exactly what was there.
//
// Action helpers
//   R(path, name, value, type, def)  registry value (paths use '/' separators)
//       def: value to write on revert when no backup exists; null = delete value.
//            Omitted on a Policies path = delete; otherwise left alone.
//   S(name, start, def)              service start type (2 auto, 3 manual, 4 disabled)
//   SD(displayWildcard, ...)         service matched by display name
//   T(path, name)                    disable a scheduled task
//   P(sub, setting, ac, dc)          power-plan value on the active plan
//   PS(apply, undo, check)           PowerShell; check returns $true/$false/$null(n/a)
//   RUN(script)                      one-shot action (no revert); returns a message
const R = (path, name, value, type = 'DWord', def) => {
  const a = { t: 'reg', path, name, value, type };
  if (def !== undefined) a.def = def;
  return a;
};
const S = (name, start = 4, def = 3) => ({ t: 'svc', name, start, def });
const SD = (display, start = 4, def = 3) => ({ t: 'svc', display, start, def });
const T = (path, name) => ({ t: 'task', path, name });
const P = (sub, set, ac, dc) => ({ t: 'power', sub, set, ac, dc });
const PS = (apply, undo, check) => ({ t: 'ps', apply, undo, check });
const RUN = (script) => ({ t: 'run', script });
const ps = String.raw;

const CDM = 'HKCU/Software/Microsoft/Windows/CurrentVersion/ContentDeliveryManager';
const ADV = 'HKCU/Software/Microsoft/Windows/CurrentVersion/Explorer/Advanced';
const MM = 'HKLM/SOFTWARE/Microsoft/Windows NT/CurrentVersion/Multimedia/SystemProfile';
const PROC = '54533251-82be-4824-96c1-47b60b740d00';
const PSET = 'HKLM/SYSTEM/CurrentControlSet/Control/Power/PowerSettings';
const IFEO = 'HKLM/SOFTWARE/Microsoft/Windows NT/CurrentVersion/Image File Execution Options';
const GAMES = ['FortniteClient-Win64-Shipping.exe', 'VALORANT-Win64-Shipping.exe', 'cs2.exe', 'r5apex.exe', 'FiveM.exe'];

const pages = [
  { id: 'home', title: 'Home', icon: 'home' },
  { id: 'windows', title: 'Windows Optimization', sub: 'Fine-tune Windows for responsiveness and headroom.', icon: 'windows' },
  { id: 'process', title: 'Process Lowering', sub: 'Startup firewall, background services and instant cleanup.', icon: 'bars' },
  { id: 'network', title: 'Network Optimization', sub: 'Latency-focused tuning for wired and wireless adapters.', icon: 'globe' },
  { id: 'debloat', title: 'Debloat', sub: 'Trim telemetry and remove apps you never asked for.', icon: 'trash' },
  { id: 'gpu', title: 'GPU Optimization', sub: 'Graphics scheduling, interrupts and vendor clean-up.', icon: 'chip' },
  { id: 'extra', title: 'Extra Optimization', sub: 'Game priority, keyboard & mouse, visuals and boot tweaks.', icon: 'spark' },
];

const tweaks = [
  // â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€ WINDOWS â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€
  { id: 'telemetry', page: 'windows', section: 'Windows Settings', title: 'Optimize Windows Settings', risk: 'med', rec: true,
    desc: 'Turns off telemetry, the advertising ID and activity history in one pass.',
    actions: [
      R('HKLM/SOFTWARE/Policies/Microsoft/Windows/DataCollection', 'AllowTelemetry', 0),
      R('HKCU/Software/Microsoft/Windows/CurrentVersion/AdvertisingInfo', 'Enabled', 0, 'DWord', 1),
      R('HKLM/SOFTWARE/Policies/Microsoft/Windows/System', 'EnableActivityFeed', 0),
      R('HKLM/SOFTWARE/Policies/Microsoft/Windows/System', 'PublishUserActivities', 0),
      R('HKLM/SOFTWARE/Policies/Microsoft/Windows/System', 'UploadUserActivities', 0),
    ] },
  { id: 'suggestions', page: 'windows', section: 'Windows Settings', title: 'Suggestions & Cortana Off', risk: 'med', rec: true,
    desc: 'Disables Cortana, Start tips, lock-screen suggestions and silent app installs.',
    actions: [
      ...['SubscribedContent-338388Enabled', 'SubscribedContent-338389Enabled', 'SubscribedContent-353694Enabled',
        'SilentInstalledAppsEnabled', 'SystemPaneSuggestionsEnabled', 'RotatingLockScreenOverlayEnabled', 'SoftLandingEnabled']
        .map((n) => R(CDM, n, 0, 'DWord', 1)),
      R('HKLM/SOFTWARE/Policies/Microsoft/Windows/Windows Search', 'AllowCortana', 0),
    ] },
  { id: 'consumer', page: 'windows', section: 'Windows Settings', title: 'Disable Consumer Features', risk: 'med', rec: true,
    desc: 'Stops Windows from auto-installing promoted apps and turns off Start menu recommendations.',
    actions: [
      R('HKLM/SOFTWARE/Policies/Microsoft/Windows/CloudContent', 'DisableWindowsConsumerFeatures', 1),
      R('HKLM/SOFTWARE/Policies/Microsoft/Windows/CloudContent', 'DisableSoftLanding', 1),
      R(ADV, 'Start_IrisRecommendations', 0, 'DWord', null),
    ] },
  { id: 'bing', page: 'windows', section: 'Windows Settings', title: 'Search Web Results Off', risk: 'med', rec: true,
    desc: 'Removes Bing results and search highlights from Start - search becomes local only and instant.',
    actions: [
      R('HKCU/Software/Policies/Microsoft/Windows/Explorer', 'DisableSearchBoxSuggestions', 1),
      R('HKCU/Software/Microsoft/Windows/CurrentVersion/Search', 'BingSearchEnabled', 0, 'DWord', null),
      R('HKCU/Software/Microsoft/Windows/CurrentVersion/SearchSettings', 'IsDynamicSearchBoxEnabled', 0, 'DWord', 1),
    ] },
  { id: 'copilot', page: 'windows', section: 'Windows Settings', title: 'Copilot & Recall Off', risk: 'med', rec: true,
    desc: 'Disables Windows Copilot and Recall snapshots where present. No effect on editions without them.',
    actions: [
      R('HKCU/Software/Policies/Microsoft/Windows/WindowsCopilot', 'TurnOffWindowsCopilot', 1),
      R('HKLM/SOFTWARE/Policies/Microsoft/Windows/WindowsCopilot', 'TurnOffWindowsCopilot', 1),
      R('HKLM/SOFTWARE/Policies/Microsoft/Windows/WindowsAI', 'DisableAIDataAnalysis', 1),
      R(ADV, 'ShowCopilotButton', 0, 'DWord', null),
    ] },
  { id: 'taskbar', page: 'windows', section: 'Windows Settings', title: 'Taskbar Cleanup', risk: 'low',
    desc: 'Removes the Widgets board and Chat icon from the taskbar without uninstalling anything.',
    actions: [
      R('HKLM/SOFTWARE/Policies/Microsoft/Dsh', 'AllowNewsAndInterests', 0),
      R(ADV, 'TaskbarMn', 0, 'DWord', null),
    ] },
  { id: 'explorer', page: 'windows', section: 'Windows Settings', title: 'Explorer Tweaks', risk: 'low', rec: true,
    desc: 'Instant menu show delay (0 ms instead of 400 ms) and disables shake-to-minimize.',
    actions: [
      R('HKCU/Control Panel/Desktop', 'MenuShowDelay', '0', 'String', '400'),
      R(ADV, 'DisallowShaking', 1, 'DWord', null),
    ] },
  { id: 'wintweaks', page: 'windows', section: 'Windows Settings', title: 'Windows Tweaks', risk: 'low', rec: true,
    desc: 'Enables long file paths and faster detection of hung apps (1 s instead of 5 s).',
    actions: [
      R('HKLM/SYSTEM/CurrentControlSet/Control/FileSystem', 'LongPathsEnabled', 1, 'DWord', 0),
      R('HKCU/Control Panel/Desktop', 'HungAppTimeout', '1000', 'String', null),
    ] },
  { id: 'netthrottle', page: 'windows', section: 'Windows Settings', title: 'Network Throttling Off', risk: 'med', rec: true,
    desc: 'Removes the multimedia network throttle and reserves only 10% of CPU for background work.',
    actions: [
      R(MM, 'NetworkThrottlingIndex', 4294967295, 'DWord', 10),
      R(MM, 'SystemResponsiveness', 10, 'DWord', 20),
    ] },
  { id: 'pauseupdates', page: 'windows', section: 'Windows Updates', title: 'Pause Windows Update (5 weeks)', risk: 'med',
    desc: 'The soft option: pauses updates for 35 days using Windows\' own pause - no services touched. Resumes automatically.',
    actions: [PS(
      ps`$now=(Get-Date).ToUniversalTime(); $end=$now.AddDays(35); $f='yyyy-MM-ddTHH:mm:ssZ'
$k='HKLM:\SOFTWARE\Microsoft\WindowsUpdate\UX\Settings'
if(-not(Test-Path $k)){New-Item $k -Force | Out-Null}
foreach($n in 'PauseFeatureUpdatesStartTime','PauseQualityUpdatesStartTime','PauseUpdatesStartTime'){Set-ItemProperty $k $n $now.ToString($f)}
foreach($n in 'PauseFeatureUpdatesEndTime','PauseQualityUpdatesEndTime','PauseUpdatesExpiryTime'){Set-ItemProperty $k $n $end.ToString($f)}`,
      ps`$k='HKLM:\SOFTWARE\Microsoft\WindowsUpdate\UX\Settings'
foreach($n in 'PauseFeatureUpdatesStartTime','PauseQualityUpdatesStartTime','PauseUpdatesStartTime','PauseFeatureUpdatesEndTime','PauseQualityUpdatesEndTime','PauseUpdatesExpiryTime'){Remove-ItemProperty $k $n -ErrorAction SilentlyContinue}`,
      ps`$v=(Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\WindowsUpdate\UX\Settings' -ErrorAction SilentlyContinue).PauseUpdatesExpiryTime
[bool]($v -and ([datetime]$v) -gt (Get-Date))`)] },
  { id: 'wublock', page: 'windows', section: 'Windows Updates', title: 'Windows Update Blocker', risk: 'high', warn: true, reboot: true,
    desc: 'Disables the Windows Update services so nothing downloads in the background. You will miss security patches until you revert.',
    actions: [S('wuauserv', 4, 3), S('UsoSvc', 4, 2)] },
  { id: 'bgapps', page: 'windows', section: 'Windows Settings', title: 'Background App Permissions Off', risk: 'med',
    desc: 'Stops Store apps from running in the background system-wide. They still work when opened.',
    actions: [R('HKLM/SOFTWARE/Policies/Microsoft/Windows/AppPrivacy', 'LetAppsRunInBackground', 2)] },
  { id: 'clipboard', page: 'windows', section: 'Windows Settings', title: 'Clipboard History Off', risk: 'low',
    desc: 'Turns off clipboard history and cross-device clipboard sync. Win+V will do nothing.',
    actions: [
      R('HKLM/SOFTWARE/Policies/Microsoft/Windows/System', 'AllowClipboardHistory', 0),
      R('HKLM/SOFTWARE/Policies/Microsoft/Windows/System', 'AllowCrossDeviceClipboard', 0),
    ] },
  { id: 'defendercap', page: 'windows', section: 'Windows Settings', title: 'Defender Background Scan Cap', risk: 'med',
    desc: 'Caps Defender scheduled-scan CPU use at 20% (default 50%) and runs scans at low priority. Real-time protection stays fully on.',
    actions: [PS(
      ps`Set-MpPreference -ScanAvgCPULoadFactor 20 -EnableLowCpuPriority $true`,
      ps`Set-MpPreference -ScanAvgCPULoadFactor 50 -EnableLowCpuPriority $false`,
      ps`$p=Get-MpPreference -ErrorAction SilentlyContinue; if(-not $p){$null}else{$p.ScanAvgCPULoadFactor -le 20}`)] },

  { id: 'timerres', page: 'windows', section: 'Performance Tweaks', title: 'Global Timer Resolution', risk: 'med', reboot: true,
    desc: 'On Windows 11, lets a game\'s high-resolution timer request apply globally for tighter frame pacing.',
    actions: [R('HKLM/SYSTEM/CurrentControlSet/Control/Session Manager/kernel', 'GlobalTimerResolutionRequests', 1, 'DWord', null)] },
  { id: 'fth', page: 'windows', section: 'Performance Tweaks', title: 'Disable Fault Tolerant Heap', risk: 'low', rec: true,
    desc: 'Turns off the Fault Tolerant Heap, Windows\' silent crash-mitigation layer, for a small consistency win.',
    actions: [R('HKLM/SOFTWARE/Microsoft/FTH', 'Enabled', 0, 'DWord', 1)] },
  { id: 'mmcss', page: 'windows', section: 'Performance Tweaks', title: 'MMCSS Games Priority', risk: 'med', rec: true,
    desc: 'Raises the multimedia scheduler\'s "Games" task to high GPU and CPU priority.',
    actions: [
      R(`${MM}/Tasks/Games`, 'GPU Priority', 8, 'DWord', 8),
      R(`${MM}/Tasks/Games`, 'Priority', 6, 'DWord', 2),
      R(`${MM}/Tasks/Games`, 'Scheduling Category', 'High', 'String', 'Medium'),
      R(`${MM}/Tasks/Games`, 'SFIO Priority', 'High', 'String', 'Normal'),
    ] },
  { id: 'fastshutdown', page: 'windows', section: 'Performance Tweaks', title: 'Fast Shutdown', risk: 'med',
    desc: 'Cuts kill timeouts so shutdowns and restarts take seconds instead of waiting 20+ s for stuck apps.',
    actions: [
      R('HKCU/Control Panel/Desktop', 'WaitToKillAppTimeout', '2000', 'String', null),
      R('HKCU/Control Panel/Desktop', 'AutoEndTasks', '1', 'String', null),
      R('HKLM/SYSTEM/CurrentControlSet/Control', 'WaitToKillServiceTimeout', '2000', 'String', '5000'),
    ] },
  { id: 'sysmain', page: 'windows', section: 'Performance Tweaks', title: 'SysMain Off', risk: 'med',
    desc: 'Stops SysMain (Superfetch) from aggressively pre-caching apps, which can cause stutter on SSDs.',
    actions: [S('SysMain', 4, 2)] },
  { id: 'searchidx', page: 'windows', section: 'Performance Tweaks', title: 'Search Indexer Off', risk: 'med', warn: true,
    desc: 'Disables Windows Search indexing. Frees disk and CPU; Start and Explorer search get slower.',
    actions: [S('WSearch', 4, 2)] },

  { id: 'ultimate', page: 'windows', section: 'Power Tweaks', title: 'Ultimate Performance Plan', risk: 'high',
    desc: 'Creates and activates Windows\' hidden Ultimate Performance power plan. Apply this before the CPU power tweaks. Revert switches back to your old plan.',
    actions: [PS(
      ps`$prev=[regex]::Match((powercfg /getactivescheme | Out-String),'[0-9a-fA-F-]{36}').Value
$list=powercfg /list | Out-String
$m=[regex]::Match($list,'([0-9a-fA-F-]{36})\s+\(Nova Ultimate\)')
if($m.Success){$g=$m.Groups[1].Value}else{
  $out=powercfg /duplicatescheme e9a42b02-d5df-448d-aa00-03f14749eb61 | Out-String
  $g=[regex]::Match($out,'[0-9a-fA-F]{8}-[0-9a-fA-F-]{27}').Value
  if(-not $g){throw 'This PC does not support the Ultimate Performance plan (Modern Standby devices block it).'}
  powercfg /changename $g 'Nova Ultimate' 'Ultimate Performance (Nova Optimizer)' | Out-Null
}
if($prev -ne $g){Set-State 'prevScheme' $prev}
powercfg /setactive $g | Out-Null`,
      ps`$p=Get-State 'prevScheme'; if($p){powercfg /setactive $p | Out-Null}`,
      ps`(powercfg /getactivescheme | Out-String) -match 'Nova Ultimate'`)] },
  { id: 'gamemode-on', page: 'windows', section: 'Power Tweaks', title: 'Game Mode On', risk: 'med', group: 'gamemode',
    desc: 'Force-enables Game Mode: pauses background installs and prioritises the game. Pick ONE Game Mode tweak.',
    actions: [
      R('HKCU/Software/Microsoft/GameBar', 'AutoGameModeEnabled', 1, 'DWord', null),
      R('HKCU/Software/Microsoft/GameBar', 'AllowAutoGameMode', 1, 'DWord', null),
    ] },
  { id: 'gamemode-off', page: 'windows', section: 'Power Tweaks', title: 'Game Mode Off', risk: 'med', group: 'gamemode',
    desc: 'Force-disables Game Mode. Can help if you stream/record with OBS or see stutter on some CPUs. Pick ONE Game Mode tweak.',
    actions: [
      R('HKCU/Software/Microsoft/GameBar', 'AutoGameModeEnabled', 0, 'DWord', null),
      R('HKCU/Software/Microsoft/GameBar', 'AllowAutoGameMode', 0, 'DWord', null),
    ] },
  { id: 'hibernate', page: 'windows', section: 'Power Tweaks', title: 'Disable Hibernation', risk: 'med',
    desc: 'Removes hiberfil.sys (frees GBs of disk) and disables hybrid sleep.',
    actions: [PS(
      ps`powercfg /hibernate off | Out-Null`,
      ps`powercfg /hibernate on | Out-Null`,
      ps`(Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\Power').HibernateEnabled -eq 0`)] },
  { id: 'faststartup', page: 'windows', section: 'Power Tweaks', title: 'Disable Fast Startup', risk: 'med', rec: true,
    desc: 'Every shutdown becomes a real one - fixes "turned it off and on, still broken" driver and audio states.',
    actions: [R('HKLM/SYSTEM/CurrentControlSet/Control/Session Manager/Power', 'HiberbootEnabled', 0, 'DWord', 1)] },
  { id: 'unhidepower', page: 'windows', section: 'Power Tweaks', title: 'Hidden Power Settings Unlock', risk: 'low',
    desc: 'Shows core parking, boost mode, energy preference and latency hint in the Power Options UI so you can fine-tune them yourself.',
    actions: ['0cc5b647-c1df-4637-891a-dec35c318583', 'ea062031-0e34-4ff1-9b6d-eb1059334028', 'be337238-0d82-4146-a960-4f3749d470c7',
      '36687f9e-e3a5-4dbf-b1dc-15eb381c6863', '619b7505-003b-4e82-b7a6-4dd29c300971']
      .map((g) => R(`${PSET}/${PROC}/${g}`, 'Attributes', 2, 'DWord', 1)) },
  { id: 'cpupower', page: 'windows', section: 'Power Tweaks', title: 'CPU Power Tweaks', risk: 'high', reboot: false,
    desc: 'On the active plan while plugged in: cores never park, boost mode Aggressive, energy preference = max performance. More heat and power draw.',
    actions: [
      P(PROC, '0cc5b647-c1df-4637-891a-dec35c318583', 100),
      P(PROC, 'be337238-0d82-4146-a960-4f3749d470c7', 2),
      P(PROC, '36687f9e-e3a5-4dbf-b1dc-15eb381c6863', 0),
    ] },
  { id: 'usbsuspend', page: 'windows', section: 'Power Tweaks', title: 'USB Selective Suspend Off', risk: 'med', rec: true,
    desc: 'Stops Windows from suspending USB ports on the active plan - no wake latency on mice, keyboards and headsets.',
    actions: [P('2a737441-1930-4402-8d77-b2bebba308a3', '48e6b7a6-50f5-4782-a5d4-53bb8f07e226', 0)] },
  { id: 'aspm', page: 'windows', section: 'Power Tweaks', title: 'PCIe Link Power Saving Off', risk: 'med',
    desc: 'Disables PCI Express link-state power management while plugged in, avoiding GPU/NVMe wake latency.',
    actions: [P('501a4d13-42af-4429-9fd1-a8218c268e20', 'ee12f906-d277-404b-b6da-e5fa1a576df5', 0)] },
  { id: 'nosleep', page: 'windows', section: 'Power Tweaks', title: 'Never Sleep on AC', risk: 'high',
    desc: 'Sets sleep and hibernate timeouts to Never while plugged in so the PC never dozes off mid-session.',
    actions: [
      P('238c9fa8-0aad-41ed-83f4-97be242c8f20', '29f6c1db-86da-48c5-9fdb-f2b67b1f44da', 0),
      P('238c9fa8-0aad-41ed-83f4-97be242c8f20', '9d7815a6-7ee4-497e-8888-515a05f02364', 0),
    ] },

  { id: 'memcompress', page: 'windows', section: 'RAM Tweaks', title: 'Memory Compression Off', risk: 'med', reboot: true,
    desc: 'Turns off memory compression for lower CPU overhead. Only worth it with 16 GB+ of RAM.',
    actions: [PS(
      ps`Disable-MMAgent -MemoryCompression`,
      ps`Enable-MMAgent -MemoryCompression`,
      ps`-not (Get-MMAgent).MemoryCompression`)] },

  { id: 'gamedvr', page: 'windows', section: 'Game DVR', title: 'Game DVR Off', risk: 'med', rec: true,
    desc: 'Disables Game Bar background recording and honours full-screen exclusive for games that request it.',
    actions: [
      R('HKCU/System/GameConfigStore', 'GameDVR_Enabled', 0, 'DWord', 1),
      R('HKCU/System/GameConfigStore', 'GameDVR_FSEBehaviorMode', 2, 'DWord', null),
      R('HKCU/System/GameConfigStore', 'GameDVR_HonorUserFSEBehaviorMode', 1, 'DWord', null),
      R('HKCU/System/GameConfigStore', 'GameDVR_DXGIHonorFSEWindowsCompatible', 1, 'DWord', null),
      R('HKCU/Software/Microsoft/Windows/CurrentVersion/GameDVR', 'AppCaptureEnabled', 0, 'DWord', null),
      R('HKLM/SOFTWARE/Policies/Microsoft/Windows/GameDVR', 'AllowGameDVR', 0),
    ] },

  { id: 'clean-temp', page: 'windows', section: 'Cleaner', title: 'Clean Temp Files', risk: 'low', kind: 'action',
    desc: 'Deletes user and system temp folders to free disk space. Files in use are skipped.',
    actions: [RUN(ps`Clear-Paths @($env:TEMP, "$env:SystemRoot\Temp")`)] },
  { id: 'clean-shader', page: 'windows', section: 'Cleaner', title: 'Clear Shader Caches', risk: 'low', kind: 'action',
    desc: 'Wipes DirectX, NVIDIA, AMD and Intel shader caches. Fixes stutter after driver updates; games rebuild them on next launch.',
    actions: [RUN(ps`Clear-Paths @("$env:LOCALAPPDATA\D3DSCache","$env:LOCALAPPDATA\NVIDIA\DXCache","$env:LOCALAPPDATA\NVIDIA\GLCache","$env:USERPROFILE\AppData\LocalLow\NVIDIA\PerDriverVersion\DXCache","$env:LOCALAPPDATA\AMD\DxCache","$env:LOCALAPPDATA\AMD\DxcCache","$env:LOCALAPPDATA\AMD\VkCache","$env:LOCALAPPDATA\Intel\ShaderCache")`)] },
  { id: 'clean-wu', page: 'windows', section: 'Cleaner', title: 'Clear Update Download Cache', risk: 'low', kind: 'action',
    desc: 'Removes already-installed Windows Update downloads from SoftwareDistribution.',
    actions: [RUN(ps`Stop-Service wuauserv,bits -Force -ErrorAction SilentlyContinue
$r=Clear-Paths @("$env:SystemRoot\SoftwareDistribution\Download")
Start-Service bits -ErrorAction SilentlyContinue; Start-Service wuauserv -ErrorAction SilentlyContinue
$r`)] },
  { id: 'clean-mgr', page: 'windows', section: 'Cleaner', title: 'Windows Disk Cleanup', risk: 'low', kind: 'action',
    desc: 'Opens the built-in Disk Cleanup tool for safe system junk removal.',
    actions: [RUN(ps`Start-Process cleanmgr.exe -ArgumentList '/d', $env:SystemDrive; 'Disk Cleanup opened'`)] },
  { id: 'clean-recycle', page: 'windows', section: 'Cleaner', title: 'Empty Recycle Bin', risk: 'med', warn: true, kind: 'action',
    confirm: 'This permanently deletes everything in the Recycle Bin on every drive. It cannot be undone.',
    desc: 'Empties the Recycle Bin on every drive. Irreversible.',
    actions: [RUN(ps`Clear-RecycleBin -Force -ErrorAction SilentlyContinue; 'Recycle Bin emptied'`)] },
  { id: 'sfc', page: 'windows', section: 'Disk Errors', title: 'SFC /scannow', risk: 'low', kind: 'action',
    desc: 'Verifies and repairs protected system files. Opens in its own window; takes a few minutes.',
    actions: [RUN(ps`Start-Process cmd.exe -ArgumentList '/k','sfc /scannow'; 'SFC started in a new window'`)] },
  { id: 'dism', page: 'windows', section: 'Disk Errors', title: 'DISM Restore Health', risk: 'low', kind: 'action',
    desc: 'Repairs the Windows component store with DISM. Safe to run any time. Opens in its own window.',
    actions: [RUN(ps`Start-Process cmd.exe -ArgumentList '/k','DISM /Online /Cleanup-Image /RestoreHealth'; 'DISM started in a new window'`)] },

  // â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€ PROCESS LOWERING â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€
  { id: 'startupfw', page: 'process', section: 'Startup Firewall', title: 'Startup Firewall', risk: 'high',
    desc: 'Disables every third-party Run-key startup entry the same way Task Manager does (security and audio/touchpad drivers are kept). Nothing is deleted; Revert re-enables exactly what was on.',
    actions: [PS(ps`Disable-StartupEntries`, ps`Restore-StartupEntries`, ps`Test-StartupEntries`)] },
  { id: 'taskfw', page: 'process', section: 'Startup Firewall', title: 'Task Scheduler Firewall', risk: 'high',
    desc: 'Disables every enabled third-party scheduled task (updaters, helpers, telemetry agents) and records the list. Revert re-enables them all. Microsoft tasks untouched.',
    actions: [PS(
      ps`Disable-TasksTracked 'taskfw' (Get-ScheduledTask | Where-Object { $_.TaskPath -notlike '\Microsoft\*' -and $_.State -ne 'Disabled' })`,
      ps`Enable-TasksTracked 'taskfw'`,
      ps`$t=@(Get-ScheduledTask | Where-Object { $_.TaskPath -notlike '\Microsoft\*' }); if(-not $t){$null}else{-not ($t | Where-Object { $_.State -ne 'Disabled' })}`)] },

  { id: 'svc-diag', page: 'process', section: 'Background Services', title: 'Telemetry Services Off', risk: 'med', rec: true,
    desc: 'Stops the Connected User Experiences (DiagTrack) telemetry service and its WAP push helper.',
    actions: [S('DiagTrack', 4, 2), S('dmwappushservice', 4, 3)] },
  { id: 'svc-pca', page: 'process', section: 'Background Services', title: 'Compatibility Assistant Off', risk: 'med', warn: true,
    desc: 'Disables the Program Compatibility Assistant service that watches every program you launch.',
    actions: [S('PcaSvc', 4, 2)] },
  { id: 'svc-do', page: 'process', section: 'Background Services', title: 'Delivery Optimization P2P Off', risk: 'low', rec: true,
    desc: 'Stops Windows from uploading updates to other PCs over your connection (HTTP-only downloads).',
    actions: [R('HKLM/SOFTWARE/Policies/Microsoft/Windows/DeliveryOptimization', 'DODownloadMode', 0)] },
  { id: 'svc-bio', page: 'process', section: 'Background Services', title: 'Biometric Service Off', risk: 'med', warn: true,
    desc: 'Disables the Windows Biometric service. Only used by fingerprint / face sign-in hardware.',
    actions: [S('WbioSrvc', 4, 3)] },
  { id: 'svc-print', page: 'process', section: 'Background Services', title: 'Print Spooler Off', risk: 'high', warn: true,
    desc: 'Stops the print spooler. Printing (including Print to PDF) will not work until reverted.',
    actions: [S('Spooler', 4, 2)] },
  { id: 'svc-remote', page: 'process', section: 'Background Services', title: 'Remote Services Off', risk: 'high', warn: true,
    desc: 'Disables Remote Desktop host, Remote Registry and their helpers. Remote Desktop into this PC stops working.',
    actions: [S('RemoteRegistry', 4, 4), S('TermService', 4, 3), S('SessionEnv', 4, 3), S('UmRdpService', 4, 3)] },
  { id: 'svc-legacy', page: 'process', section: 'Background Services', title: 'Legacy Services Off', risk: 'high', warn: true,
    desc: 'Disables rarely-used services: Fax, NFC payments, Wallet, Retail Demo, offline Maps, Geolocation, Phone, WMP sharing, Mobile Hotspot and Link Tracking.',
    actions: [S('Fax'), S('SEMgrSvc'), S('WalletService'), S('RetailDemo'), S('MapsBroker', 4, 2), S('lfsvc'), S('PhoneSvc'),
      S('WMPNetworkSvc'), S('icssvc'), S('TrkWks', 4, 2)] },
  { id: 'svc-wer', page: 'process', section: 'Background Services', title: 'Error Reporting Off', risk: 'med',
    desc: 'Disables Windows Error Reporting entirely - no crash dumps uploaded nobody reads.',
    actions: [S('WerSvc', 4, 3), R('HKLM/SOFTWARE/Microsoft/Windows/Windows Error Reporting', 'Disabled', 1, 'DWord', null)] },
  { id: 'svc-bt', page: 'process', section: 'Background Services', title: 'Bluetooth Services Off', risk: 'med', warn: true,
    desc: 'Disables the Bluetooth support services. Bluetooth mice, headsets and controllers will stop working.',
    actions: [S('bthserv', 4, 3), S('BTAGService', 4, 3)] },
  { id: 'svc-xbox', page: 'process', section: 'Background Services', title: 'Xbox Live Services Off', risk: 'high', warn: true,
    desc: 'Disables Xbox Live auth, cloud saves and networking services. Breaks Game Pass / Microsoft Store games. Controller support is kept.',
    actions: [S('XblAuthManager'), S('XblGameSave'), S('XboxNetApiSvc')] },
  { id: 'svc-vendor', page: 'process', section: 'Background Services', title: 'Vendor Services Off', risk: 'high', warn: true,
    desc: 'Disables known always-running vendor extras if installed: Razer Game Manager, Samsung Magician, Canon ink monitor, AMD Crash Defender.',
    actions: [SD('Razer Game Manager*'), SD('Samsung Magician*'), SD('Canon Inkjet*'), SD('AMD Crash Defender*')] },
  { id: 'autologger', page: 'process', section: 'Background Services', title: 'AutoLogger Telemetry Off', risk: 'med', warn: true, reboot: true,
    desc: 'Stops the DiagTrack and SQM ETW loggers that write telemetry traces to disk from boot.',
    actions: [
      R('HKLM/SYSTEM/CurrentControlSet/Control/WMI/Autologger/AutoLogger-Diagtrack-Listener', 'Start', 0, 'DWord', 1),
      R('HKLM/SYSTEM/CurrentControlSet/Control/WMI/Autologger/SQMLogger', 'Start', 0, 'DWord', 1),
    ] },

  { id: 'kill-browsers', page: 'process', section: 'Instant Cleanup', title: 'Kill Background Browsers', risk: 'low', warn: true, kind: 'action',
    confirm: 'Every Edge, Chrome, Brave, Opera and Firefox window will close. Unsaved work in them is lost.',
    desc: 'Instantly closes every browser process (Edge, Chrome, Brave, Opera, Firefox) including zombie background processes.',
    actions: [RUN(ps`$n=0; Get-CimInstance Win32_Process | Where-Object { $_.Name -in 'msedge.exe','chrome.exe','brave.exe','opera.exe','firefox.exe' } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue; $n++ }
"Closed $n browser processes"`)] },
  { id: 'kill-bloat', page: 'process', section: 'Instant Cleanup', title: 'Kill Bloat Processes Now', risk: 'low', kind: 'action',
    desc: 'One-shot close of OneDrive, Widgets, Phone Link, Game Bar and Teams if they are running.',
    actions: [RUN(ps`$p=Get-Process -Name OneDrive,Widgets,WidgetService,PhoneExperienceHost,YourPhone,GameBar,GameBarFTServer,ms-teams,Teams -ErrorAction SilentlyContinue
$p | Stop-Process -Force -ErrorAction SilentlyContinue; "Closed $(@($p).Count) processes"`)] },

  // â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€ NETWORK â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€
  { id: 'nagle', page: 'network', section: 'TCP / IP', title: 'Nagle\'s Algorithm Off', risk: 'med', rec: true,
    desc: 'Sets TcpAckFrequency and TCPNoDelay on every connected interface so small game packets are sent immediately.',
    actions: [PS(
      ps`Get-ChildItem 'HKLM:\SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces' | ForEach-Object { $p=Get-ItemProperty $_.PSPath
  if($p.DhcpIPAddress -or $p.IPAddress){ Set-ItemProperty $_.PSPath TcpAckFrequency 1 -Type DWord; Set-ItemProperty $_.PSPath TCPNoDelay 1 -Type DWord } }`,
      ps`Get-ChildItem 'HKLM:\SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces' | ForEach-Object { Remove-ItemProperty $_.PSPath TcpAckFrequency,TCPNoDelay -ErrorAction SilentlyContinue }`,
      ps`[bool](Get-ChildItem 'HKLM:\SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces' | Where-Object { (Get-ItemProperty $_.PSPath).TcpAckFrequency -eq 1 })`)] },
  { id: 'teredo', page: 'network', section: 'TCP / IP', title: 'Teredo & ISATAP Off', risk: 'med',
    desc: 'Disables the IPv6 transition tunnels that generate periodic background traffic.',
    actions: [PS(
      ps`netsh interface teredo set state disabled | Out-Null; netsh interface isatap set state disabled | Out-Null`,
      ps`netsh interface teredo set state default | Out-Null; netsh interface isatap set state default | Out-Null`,
      ps`(Get-NetTeredoConfiguration).Type -eq 'Disabled'`)] },
  { id: 'qos', page: 'network', section: 'TCP / IP', title: 'QoS Bandwidth Reserve Off', risk: 'low',
    desc: 'Sets the reservable bandwidth limit to 0% so nothing is held back from your apps.',
    actions: [R('HKLM/SOFTWARE/Policies/Microsoft/Windows/Psched', 'NonBestEffortLimit', 0)] },
  { id: 'lso', page: 'network', section: 'Ethernet Adapter', title: 'Large Send Offload Off', risk: 'high',
    desc: 'Disables LSO so the adapter sends frames immediately instead of batching uploads. Adapter restarts briefly.',
    actions: [PS(
      ps`Get-NetAdapter -Physical | Disable-NetAdapterLso -ErrorAction SilentlyContinue`,
      ps`Get-NetAdapter -Physical | Enable-NetAdapterLso -ErrorAction SilentlyContinue`,
      ps`$l=@(Get-NetAdapter -Physical | Get-NetAdapterLso -ErrorAction SilentlyContinue); if(-not $l){$null}else{-not ($l | Where-Object { $_.IPv4Enabled -or $_.IPv6Enabled })}`)] },
  { id: 'intmod', page: 'network', section: 'Ethernet Adapter', title: 'Interrupt Moderation Off', risk: 'med',
    desc: 'Each packet raises its own interrupt instead of being batched - lower latency, slightly more CPU. Adapter restarts briefly.',
    actions: [PS(ps`Set-AdvProp '*InterruptModeration' '0'`, ps`Restore-AdvProp '*InterruptModeration'`, ps`Test-AdvProp '*InterruptModeration' '0'`)] },
  { id: 'eee', page: 'network', section: 'Ethernet Adapter', title: 'Energy Efficient Ethernet Off', risk: 'low', rec: true,
    desc: 'Stops the link from dropping into low-power idle between packets. Adapter restarts briefly.',
    actions: [PS(ps`Set-AdvProp '*EEE' '0'`, ps`Restore-AdvProp '*EEE'`, ps`Test-AdvProp '*EEE' '0'`)] },
  { id: 'flowctl', page: 'network', section: 'Ethernet Adapter', title: 'Flow Control Off', risk: 'med',
    desc: 'Disables Ethernet pause frames that can stall traffic for a few ms on busy links. Adapter restarts briefly.',
    actions: [PS(ps`Set-AdvProp '*FlowControl' '0'`, ps`Restore-AdvProp '*FlowControl'`, ps`Test-AdvProp '*FlowControl' '0'`)] },
  { id: 'dnsflush', page: 'network', section: 'Tools', title: 'Flush DNS Cache', risk: 'low', kind: 'action',
    desc: 'Clears cached DNS lookups. Fixes sites or game servers that moved.',
    actions: [RUN(ps`ipconfig /flushdns | Out-Null; 'DNS cache flushed'`)] },
  { id: 'netreset', page: 'network', section: 'Tools', title: 'Reset Network Stack', risk: 'med', warn: true, kind: 'action', reboot: true,
    confirm: 'Resets Winsock and TCP/IP to defaults. Custom IP/DNS settings and VPN adapters may need to be set up again. Restart required.',
    desc: 'Resets Winsock and the TCP/IP stack - the classic fix for broken connectivity. Restart required.',
    actions: [RUN(ps`netsh winsock reset | Out-Null; netsh int ip reset | Out-Null; 'Network stack reset - restart to finish'`)] },

  // â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€ DEBLOAT â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€
  { id: 'maxtelemetry', page: 'debloat', section: 'Privacy', title: 'Max Telemetry Off', risk: 'med', rec: true,
    desc: 'The deep cut: feedback prompts off, tailored experiences off, inking & typing data collection off.',
    actions: [
      R('HKCU/Software/Microsoft/Siuf/Rules', 'NumberOfSIUFInPeriod', 0, 'DWord', null),
      R('HKLM/SOFTWARE/Policies/Microsoft/Windows/DataCollection', 'DoNotShowFeedbackNotifications', 1),
      R('HKCU/Software/Microsoft/Windows/CurrentVersion/Privacy', 'TailoredExperiencesWithDiagnosticDataEnabled', 0, 'DWord', 1),
      R('HKCU/Software/Microsoft/InputPersonalization', 'RestrictImplicitInkCollection', 1, 'DWord', 0),
      R('HKCU/Software/Microsoft/InputPersonalization', 'RestrictImplicitTextCollection', 1, 'DWord', 0),
      R('HKCU/Software/Microsoft/InputPersonalization/TrainedDataStore', 'HarvestContacts', 0, 'DWord', 1),
      R('HKCU/Software/Microsoft/Personalization/Settings', 'AcceptedPrivacyPolicy', 0, 'DWord', 1),
    ] },
  { id: 'speech', page: 'debloat', section: 'Privacy', title: 'Online Speech Recognition Off', risk: 'low',
    desc: 'Turns off cloud speech recognition so voice data is never sent to Microsoft.',
    actions: [R('HKCU/Software/Microsoft/Speech_OneCore/Settings/OnlineSpeechPrivacy', 'HasAccepted', 0, 'DWord', 1)] },
  { id: 'tasks-ms', page: 'debloat', section: 'Privacy', title: 'Telemetry Scheduled Tasks Off', risk: 'med', rec: true,
    desc: 'Disables Microsoft\'s compatibility appraiser, CEIP and disk diagnostic tasks that wake the disk and CPU on a schedule.',
    actions: [
      T('\\Microsoft\\Windows\\Application Experience\\', 'Microsoft Compatibility Appraiser'),
      T('\\Microsoft\\Windows\\Application Experience\\', 'ProgramDataUpdater'),
      T('\\Microsoft\\Windows\\Customer Experience Improvement Program\\', 'Consolidator'),
      T('\\Microsoft\\Windows\\Customer Experience Improvement Program\\', 'UsbCeip'),
      T('\\Microsoft\\Windows\\DiskDiagnostic\\', 'Microsoft-Windows-DiskDiagnosticDataCollector'),
      T('\\Microsoft\\Windows\\Feedback\\Siuf\\', 'DmClient'),
      T('\\Microsoft\\Windows\\Feedback\\Siuf\\', 'DmClientOnScenarioDownload'),
    ] },
  { id: 'browsertele', page: 'debloat', section: 'Browsers', title: 'Browser Telemetry & Background Off', risk: 'low',
    desc: 'Policy-disables metrics/crash reporting in Chrome, Edge, Brave and Firefox, plus Edge Startup Boost and background mode. Browsers will show "Managed by your organization".',
    actions: [
      R('HKLM/SOFTWARE/Policies/Google/Chrome', 'MetricsReportingEnabled', 0),
      R('HKLM/SOFTWARE/Policies/Google/Chrome', 'BackgroundModeEnabled', 0),
      R('HKLM/SOFTWARE/Policies/Microsoft/Edge', 'MetricsReportingEnabled', 0),
      R('HKLM/SOFTWARE/Policies/Microsoft/Edge', 'StartupBoostEnabled', 0),
      R('HKLM/SOFTWARE/Policies/Microsoft/Edge', 'BackgroundModeEnabled', 0),
      R('HKLM/SOFTWARE/Policies/BraveSoftware/Brave', 'MetricsReportingEnabled', 0),
      R('HKLM/SOFTWARE/Policies/Mozilla/Firefox', 'DisableTelemetry', 1),
    ] },
  { id: 'onedrive', page: 'debloat', section: 'Apps', title: 'Uninstall OneDrive', risk: 'high', warn: true,
    confirm: 'OneDrive will be uninstalled. Files already on this PC stay, but files that are cloud-only will no longer be reachable from Explorer. Revert reinstalls OneDrive.',
    desc: 'Removes the OneDrive client and its startup entry. Revert reinstalls it from the copy built into Windows.',
    actions: [PS(
      ps`Get-Process OneDrive -ErrorAction SilentlyContinue | Stop-Process -Force
$s="$env:SystemRoot\System32\OneDriveSetup.exe"; if(-not(Test-Path $s)){$s="$env:SystemRoot\SysWOW64\OneDriveSetup.exe"}
if(Test-Path $s){ Start-Process $s '/uninstall' -Wait } else { throw 'OneDriveSetup.exe not found' }`,
      ps`$s="$env:SystemRoot\System32\OneDriveSetup.exe"; if(-not(Test-Path $s)){$s="$env:SystemRoot\SysWOW64\OneDriveSetup.exe"}; Start-Process $s`,
      ps`-not ((Test-Path "$env:LOCALAPPDATA\Microsoft\OneDrive\OneDrive.exe") -or (Test-Path "$env:ProgramFiles\Microsoft OneDrive\OneDrive.exe"))`)] },
  { id: 'appx', page: 'debloat', section: 'Apps', title: 'Remove Bloat Apps', risk: 'med', warn: true, kind: 'action',
    confirm: 'Removes News, Weather, Get Help, Tips, Solitaire, People, Feedback Hub, Maps, Clipchamp, To Do, Office hub, Power Automate and Bing Search. They can be reinstalled from the Microsoft Store.',
    desc: 'Uninstalls preinstalled promo apps (News, Weather, Solitaire, Clipchamp, Tips...). Reinstall any from the Store.',
    actions: [RUN(ps`Remove-AppxList @('Microsoft.BingNews','Microsoft.BingWeather','Microsoft.GetHelp','Microsoft.Getstarted','Microsoft.MicrosoftSolitaireCollection','Microsoft.People','Microsoft.WindowsFeedbackHub','Microsoft.WindowsMaps','Clipchamp.Clipchamp','Microsoft.Todos','Microsoft.MicrosoftOfficeHub','Microsoft.PowerAutomateDesktop','Microsoft.BingSearch','Microsoft.549981C3F5F10','Microsoft.ZuneVideo')`)] },
  { id: 'gamebar-app', page: 'debloat', section: 'Apps', title: 'Uninstall Game Bar', risk: 'med', warn: true, kind: 'action',
    confirm: 'Removes the Xbox Game Bar app (Win+G). Reinstall it from the Microsoft Store if you want it back.',
    desc: 'Removes the Xbox Game Bar overlay app so GameBar.exe never spawns, even on Win+G.',
    actions: [RUN(ps`Remove-AppxList @('Microsoft.XboxGamingOverlay')`)] },

  // â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€ GPU â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€
  { id: 'hags', page: 'gpu', section: 'Scheduling', title: 'Hardware-Accelerated GPU Scheduling', risk: 'med', reboot: true,
    desc: 'Lets the GPU manage its own memory scheduling (required for DLSS Frame Generation). Needs a supported GPU/driver.',
    actions: [R('HKLM/SYSTEM/CurrentControlSet/Control/GraphicsDrivers', 'HwSchMode', 2, 'DWord', null)] },
  { id: 'windowedopt', page: 'gpu', section: 'Scheduling', title: 'Windowed Game Optimizations', risk: 'med',
    desc: 'Turns on Windows 11 flip-model presentation for DirectX 10/11 games in borderless/windowed mode - lower latency.',
    actions: [PS(ps`Set-DxGlobal 'SwapEffectUpgradeEnable' '1'`, ps`Restore-DxGlobal`, ps`Test-DxGlobal 'SwapEffectUpgradeEnable' '1'`)] },
  { id: 'msimode', page: 'gpu', section: 'Scheduling', title: 'GPU MSI Mode', risk: 'high', warn: true, reboot: true,
    desc: 'Enables Message-Signaled Interrupts for your GPU for lower interrupt latency. Most modern drivers already do this.',
    actions: [PS(ps`Set-GpuMsi`, ps`Restore-GpuMsi`, ps`Test-GpuMsi`)] },

  // â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€ EXTRA â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€
  { id: 'gameprio', page: 'extra', section: 'Game Priority', title: 'High CPU Priority for Games', risk: 'med',
    desc: `Makes Windows launch these games at High CPU and I/O priority: ${GAMES.join(', ')}.`,
    actions: GAMES.flatMap((exe) => [
      R(`${IFEO}/${exe}/PerfOptions`, 'CpuPriorityClass', 3, 'DWord', null),
      R(`${IFEO}/${exe}/PerfOptions`, 'IoPriority', 3, 'DWord', null),
    ]) },
  { id: 'prisep', page: 'extra', section: 'Game Priority', title: 'Foreground Priority Boost', risk: 'med', rec: true,
    desc: 'Win32PrioritySeparation = 0x26: short, variable quanta with a 3x boost for the foreground window.',
    actions: [R('HKLM/SYSTEM/CurrentControlSet/Control/PriorityControl', 'Win32PrioritySeparation', 38, 'DWord', 2)] },
  { id: 'mouseaccel', page: 'extra', section: 'Keyboard & Mouse', title: 'Mouse Acceleration Off', risk: 'low', rec: true,
    desc: 'Turns off "Enhance pointer precision" for 1:1 raw-feeling aim. Takes effect after sign-out.',
    actions: [
      R('HKCU/Control Panel/Mouse', 'MouseSpeed', '0', 'String', '1'),
      R('HKCU/Control Panel/Mouse', 'MouseThreshold1', '0', 'String', '6'),
      R('HKCU/Control Panel/Mouse', 'MouseThreshold2', '0', 'String', '10'),
    ] },
  { id: 'keyboard', page: 'extra', section: 'Keyboard & Mouse', title: 'Fastest Key Repeat', risk: 'low',
    desc: 'Shortest repeat delay and fastest repeat rate. Takes effect after sign-out.',
    actions: [
      R('HKCU/Control Panel/Keyboard', 'KeyboardDelay', '0', 'String', '1'),
      R('HKCU/Control Panel/Keyboard', 'KeyboardSpeed', '31', 'String', '31'),
    ] },
  { id: 'stickykeys', page: 'extra', section: 'Keyboard & Mouse', title: 'Sticky / Filter Keys Shortcuts Off', risk: 'low', rec: true,
    desc: 'No more Sticky Keys popup from mashing Shift mid-game.',
    actions: [
      R('HKCU/Control Panel/Accessibility/StickyKeys', 'Flags', '506', 'String', '510'),
      R('HKCU/Control Panel/Accessibility/ToggleKeys', 'Flags', '58', 'String', '62'),
      R('HKCU/Control Panel/Accessibility/Keyboard Response', 'Flags', '122', 'String', '126'),
    ] },
  { id: 'visuals', page: 'extra', section: 'Visual Tweaks', title: 'Animations & Transparency Off', risk: 'low',
    desc: 'Cuts window/taskbar animations and transparency for a snappier desktop. Takes full effect after sign-out.',
    actions: [
      R('HKCU/Control Panel/Desktop/WindowMetrics', 'MinAnimate', '0', 'String', '1'),
      R(ADV, 'TaskbarAnimations', 0, 'DWord', null),
      R('HKCU/Software/Microsoft/Windows/CurrentVersion/Themes/Personalize', 'EnableTransparency', 0, 'DWord', 1),
      R('HKCU/Software/Microsoft/Windows/CurrentVersion/Explorer/VisualEffects', 'VisualFXSetting', 3, 'DWord', 0),
    ] },
  { id: 'dyntick', page: 'extra', section: 'Boot (BCDEdit)', title: 'Disable Dynamic Tick', risk: 'high', warn: true, reboot: true,
    confirm: 'Changes the boot configuration. If BitLocker/Device Encryption is on, Windows may ask for your recovery key on next boot - make sure you have it.',
    desc: 'Stops the kernel\'s dynamic timer tick so the CPU keeps a steady tick between frames. Uses more power. Changes boot config.',
    actions: [PS(
      ps`bcdedit /set '{current}' disabledynamictick yes | Out-Null; if($LASTEXITCODE){throw 'bcdedit failed'}`,
      ps`bcdedit /deletevalue '{current}' disabledynamictick | Out-Null`,
      ps`(bcdedit /enum '{current}' | Out-String) -match 'disabledynamictick\s+Yes'`)] },
];

module.exports = { pages, tweaks };
