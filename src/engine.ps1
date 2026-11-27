# Nova Optimizer engine. Reads a JSON request, applies / reverts / checks tweaks,
# writes a JSON result after the @@JSON@@ marker on stdout.
param([Parameter(Mandatory = $true)][string]$Request)

$ErrorActionPreference = 'Continue'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$ProgressPreference = 'SilentlyContinue'

$DataDir = Join-Path $env:ProgramData 'NovaOptimizer'
if (-not (Test-Path $DataDir)) { New-Item -ItemType Directory -Path $DataDir -Force | Out-Null }
$BackupFile = Join-Path $DataDir 'backup.json'
$StateFile = Join-Path $DataDir 'state.json'
$LogFile = Join-Path $DataDir 'log.txt'

function ConvertTo-Hash($obj) {
    if ($obj -is [hashtable]) { return $obj }
    $h = @{}
    if ($null -ne $obj) { foreach ($p in $obj.PSObject.Properties) { $h[$p.Name] = $p.Value } }
    return $h
}
function Read-JsonHash($file) {
    if (Test-Path $file) {
        try { return ConvertTo-Hash (Get-Content -Raw -LiteralPath $file | ConvertFrom-Json) } catch { }
    }
    return @{}
}
$Backup = Read-JsonHash $BackupFile
$State = Read-JsonHash $StateFile
function Save-Stores {
    ($Backup | ConvertTo-Json -Depth 10) | Set-Content -LiteralPath $BackupFile -Encoding UTF8
    ($State | ConvertTo-Json -Depth 10) | Set-Content -LiteralPath $StateFile -Encoding UTF8
}
function Get-State($k) { if ($State.ContainsKey($k)) { return $State[$k] } return $null }
function Set-State($k, $v) { $State[$k] = $v }
function Remove-State($k) { $State.Remove($k) }
function Write-Log($msg) { Add-Content -LiteralPath $LogFile -Value ("[{0}] {1}" -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $msg) -Encoding UTF8 }

# ───────────── Registry (via .NET so DWORDs above 2^31 and value kinds are exact) ─────────────
function Open-Key([string]$path, [bool]$write, [bool]$create) {
    $path = $path -replace '/', '\'
    $i = $path.IndexOf('\')
    $hive = $path.Substring(0, $i); $sub = $path.Substring($i + 1)
    $root = switch ($hive) {
        'HKLM' { [Microsoft.Win32.Registry]::LocalMachine }
        'HKCU' { [Microsoft.Win32.Registry]::CurrentUser }
        default { throw "Unsupported hive $hive" }
    }
    if ($create) { return $root.CreateSubKey($sub) }
    return $root.OpenSubKey($sub, $write)
}
function Read-Reg([string]$path, [string]$name) {
    $k = Open-Key $path $false $false
    if (-not $k) { return @{ exists = $false } }
    try {
        if (-not ($k.GetValueNames() -contains $name)) { return @{ exists = $false } }
        $kind = $k.GetValueKind($name).ToString()
        $v = $k.GetValue($name, $null, 'DoNotExpandEnvironmentNames')
        switch ($kind) {
            'DWord' { $v = [BitConverter]::ToUInt32([BitConverter]::GetBytes([int]$v), 0) }
            'QWord' { $v = [string]$v }
            'Binary' { $v = [Convert]::ToBase64String([byte[]]$v) }
            'MultiString' { $v = @($v) }
            default { $v = [string]$v }
        }
        return @{ exists = $true; kind = $kind; value = $v }
    } finally { $k.Close() }
}
function Write-Reg([string]$path, [string]$name, [string]$kind, $v) {
    $k = Open-Key $path $true $true
    if (-not $k) { throw "Cannot open $path for writing" }
    try {
        switch ($kind) {
            'DWord' { $k.SetValue($name, [BitConverter]::ToInt32([BitConverter]::GetBytes([uint32]$v), 0), [Microsoft.Win32.RegistryValueKind]::DWord) }
            'QWord' { $k.SetValue($name, [int64]$v, [Microsoft.Win32.RegistryValueKind]::QWord) }
            'Binary' { $k.SetValue($name, [Convert]::FromBase64String([string]$v), [Microsoft.Win32.RegistryValueKind]::Binary) }
            'MultiString' { $k.SetValue($name, [string[]]@($v), [Microsoft.Win32.RegistryValueKind]::MultiString) }
            'ExpandString' { $k.SetValue($name, [string]$v, [Microsoft.Win32.RegistryValueKind]::ExpandString) }
            default { $k.SetValue($name, [string]$v, [Microsoft.Win32.RegistryValueKind]::String) }
        }
    } finally { $k.Close() }
}
function Remove-Reg([string]$path, [string]$name) {
    $k = Open-Key $path $true $false
    if ($k) { try { $k.DeleteValue($name, $false) } finally { $k.Close() } }
}

# ───────────── Services ─────────────
function Resolve-Services($a) {
    if ($a.display) { return @(Get-Service -DisplayName $a.display -ErrorAction SilentlyContinue | ForEach-Object { $_.Name }) }
    if (Test-Path ("HKLM:\SYSTEM\CurrentControlSet\Services\" + $a.name)) { return @($a.name) }
    return @()
}
function Svc-Path($n) { "HKLM\SYSTEM\CurrentControlSet\Services\$n" }

# ───────────── Power plans ─────────────
function Get-ActiveScheme { [regex]::Match((powercfg /getactivescheme | Out-String), '[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}').Value }
function Get-PowerVal($scheme, $sub, $set) {
    $out = powercfg /q $scheme $sub $set | Out-String
    if ($LASTEXITCODE -ne 0) { return $null }
    $m = [regex]::Matches($out, '0x[0-9a-fA-F]{8}')
    if ($m.Count -lt 2) { return $null }
    return @{ ac = [Convert]::ToUInt32($m[$m.Count - 2].Value, 16); dc = [Convert]::ToUInt32($m[$m.Count - 1].Value, 16) }
}
function Set-PowerVal($scheme, $sub, $set, $ac, $dc) {
    if ($null -ne $ac) { powercfg /setacvalueindex $scheme $sub $set $ac | Out-Null; if ($LASTEXITCODE) { throw "powercfg failed for $set" } }
    if ($null -ne $dc) { powercfg /setdcvalueindex $scheme $sub $set $dc | Out-Null }
    if ($scheme -eq (Get-ActiveScheme)) { powercfg /setactive $scheme | Out-Null }
}

# ───────────── Helpers available to PowerShell tweak snippets ─────────────
function Clear-Paths([string[]]$paths) {
    $freed = 0
    foreach ($p in $paths) {
        if (-not (Test-Path -LiteralPath $p)) { continue }
        $before = (Get-ChildItem -LiteralPath $p -Recurse -Force -ErrorAction SilentlyContinue | Measure-Object -Property Length -Sum).Sum
        Get-ChildItem -LiteralPath $p -Force -ErrorAction SilentlyContinue | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
        $after = (Get-ChildItem -LiteralPath $p -Recurse -Force -ErrorAction SilentlyContinue | Measure-Object -Property Length -Sum).Sum
        $freed += [double]$before - [double]$after
    }
    if ($freed -ge 1GB) { return ('Freed {0:N2} GB' -f ($freed / 1GB)) }
    return ('Freed {0:N1} MB' -f ($freed / 1MB))
}

$StartupSets = @(
    @{ run = 'HKCU\Software\Microsoft\Windows\CurrentVersion\Run'; ap = 'HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run' },
    @{ run = 'HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Run'; ap = 'HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run' },
    @{ run = 'HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run'; ap = 'HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run32' }
)
# Security, audio and touchpad helpers are never touched by the startup firewall.
$StartupKeep = 'SecurityHealth|WindowsDefender|RtkAud|Realtek|Waves|Nahimic|Synaptics|ELAN|ETDCtrl|NovaOptimizer'
function Get-StartupEntries([string]$only) {
    foreach ($s in $StartupSets) {
        $k = Open-Key $s.run $false $false
        if (-not $k) { continue }
        try { $names = $k.GetValueNames() } finally { $k.Close() }
        foreach ($n in $names) {
            if (-not $n) { continue }
            if ($only) { if ($n -notmatch $only) { continue } } elseif ($n -match $StartupKeep) { continue }
            $cur = Read-Reg $s.ap $n
            $disabled = $false
            if ($cur.exists -and $cur.kind -eq 'Binary') { $disabled = (([Convert]::FromBase64String($cur.value))[0] -band 1) -eq 1 }
            [pscustomobject]@{ ap = $s.ap; name = $n; cur = $cur; disabled = $disabled }
        }
    }
}
function Disable-StartupEntries([string]$key = 'startupfw', [string]$only) {
    $saved = @(Get-State $key | Where-Object { $_ })
    $bytes = [byte[]](@(3, 0, 0, 0) + [BitConverter]::GetBytes([DateTime]::UtcNow.ToFileTimeUtc()))
    foreach ($e in Get-StartupEntries $only) {
        if ($e.disabled) { continue }
        $orig = $null; if ($e.cur.exists) { $orig = $e.cur.value }
        $saved += [pscustomobject]@{ ap = $e.ap; name = $e.name; orig = $orig }
        Write-Reg $e.ap $e.name 'Binary' ([Convert]::ToBase64String($bytes))
    }
    Set-State $key $saved
}
function Restore-StartupEntries([string]$key = 'startupfw') {
    foreach ($e in @(Get-State $key | Where-Object { $_ })) {
        if ($e.orig) { Write-Reg $e.ap $e.name 'Binary' $e.orig } else { Remove-Reg $e.ap $e.name }
    }
    Remove-State $key
}
function Test-StartupEntries([string]$only) {
    $all = @(Get-StartupEntries $only)
    if (-not $all) { return $null }
    return -not ($all | Where-Object { -not $_.disabled })
}

function Disable-TasksTracked([string]$key, $tasks) {
    $saved = @(Get-State $key | Where-Object { $_ })
    foreach ($t in @($tasks)) {
        if (-not $t) { continue }
        try {
            Disable-ScheduledTask -TaskPath $t.TaskPath -TaskName $t.TaskName -ErrorAction Stop | Out-Null
            $saved += [pscustomobject]@{ path = $t.TaskPath; name = $t.TaskName }
        } catch { }
    }
    Set-State $key $saved
}
function Enable-TasksTracked([string]$key) {
    foreach ($t in @(Get-State $key | Where-Object { $_ })) {
        Enable-ScheduledTask -TaskPath $t.path -TaskName $t.name -ErrorAction SilentlyContinue | Out-Null
    }
    Remove-State $key
}
function Get-NvTasks {
    Get-ScheduledTask -ErrorAction SilentlyContinue | Where-Object {
        $_.TaskName -like 'NvTm*' -or $_.TaskName -like 'NvDriverUpdateCheck*' -or $_.TaskName -like 'NvProfileUpdater*' -or $_.TaskName -like 'NvNodeLauncher*'
    }
}

function Get-WiredAdapters { Get-NetAdapter -Physical -ErrorAction SilentlyContinue | Where-Object { $_.NdisPhysicalMedium -eq 14 } }
function Set-AdvProp([string]$kw, [string]$val) {
    $orig = Get-State "adv:$kw"
    $new = @{}
    foreach ($a in Get-WiredAdapters) {
        $p = Get-NetAdapterAdvancedProperty -Name $a.Name -RegistryKeyword $kw -ErrorAction SilentlyContinue
        if (-not $p) { continue }
        $new[$a.Name] = [string](@($p.RegistryValue)[0])
        Set-NetAdapterAdvancedProperty -Name $a.Name -RegistryKeyword $kw -RegistryValue $val -ErrorAction Stop
    }
    if (-not $orig) { Set-State "adv:$kw" $new }
}
function Restore-AdvProp([string]$kw) {
    $orig = ConvertTo-Hash (Get-State "adv:$kw")
    foreach ($name in $orig.Keys) {
        Set-NetAdapterAdvancedProperty -Name $name -RegistryKeyword $kw -RegistryValue $orig[$name] -ErrorAction SilentlyContinue
    }
    Remove-State "adv:$kw"
}
function Test-AdvProp([string]$kw, [string]$val) {
    $found = $false
    foreach ($a in Get-WiredAdapters) {
        $p = Get-NetAdapterAdvancedProperty -Name $a.Name -RegistryKeyword $kw -ErrorAction SilentlyContinue
        if (-not $p) { continue }
        $found = $true
        if ([string](@($p.RegistryValue)[0]) -ne $val) { return $false }
    }
    if (-not $found) { return $null }
    return $true
}

$DxKey = 'HKCU\Software\Microsoft\DirectX\UserGpuPreferences'
function Set-DxGlobal([string]$name, [string]$val) {
    $cur = Read-Reg $DxKey 'DirectXUserGlobalSettings'
    $s = ''; if ($cur.exists) { $s = [string]$cur.value }
    if ($null -eq (Get-State 'dxglobal')) { Set-State 'dxglobal' @{ exists = $cur.exists; value = $s } }
    $parts = @($s -split ';' | Where-Object { $_ -and $_ -notmatch ("^" + [regex]::Escape($name) + "=") })
    $parts += "$name=$val"
    Write-Reg $DxKey 'DirectXUserGlobalSettings' 'String' (($parts -join ';') + ';')
}
function Restore-DxGlobal {
    $o = Get-State 'dxglobal'
    if ($null -eq $o) { return }
    if ($o.exists) { Write-Reg $DxKey 'DirectXUserGlobalSettings' 'String' $o.value } else { Remove-Reg $DxKey 'DirectXUserGlobalSettings' }
    Remove-State 'dxglobal'
}
function Test-DxGlobal([string]$name, [string]$val) {
    $cur = Read-Reg $DxKey 'DirectXUserGlobalSettings'
    return ($cur.exists -and ([string]$cur.value) -match ("(^|;)" + [regex]::Escape("$name=$val") + "(;|$)"))
}

function Get-GpuMsiKeys {
    Get-CimInstance Win32_VideoController -ErrorAction SilentlyContinue | Where-Object { $_.PNPDeviceID -like 'PCI\*' } | ForEach-Object {
        "HKLM\SYSTEM\CurrentControlSet\Enum\$($_.PNPDeviceID)\Device Parameters\Interrupt Management\MessageSignaledInterruptProperties"
    }
}
function Set-GpuMsi {
    $saved = @(Get-State 'gpumsi' | Where-Object { $_ })
    foreach ($k in Get-GpuMsiKeys) {
        $cur = Read-Reg $k 'MSISupported'
        if (-not ($saved | Where-Object { $_.key -eq $k })) { $saved += [pscustomobject]@{ key = $k; exists = $cur.exists; value = $cur.value } }
        Write-Reg $k 'MSISupported' 'DWord' 1
    }
    Set-State 'gpumsi' $saved
}
function Restore-GpuMsi {
    foreach ($e in @(Get-State 'gpumsi' | Where-Object { $_ })) {
        if ($e.exists) { Write-Reg $e.key 'MSISupported' 'DWord' $e.value } else { Remove-Reg $e.key 'MSISupported' }
    }
    Remove-State 'gpumsi'
}
function Test-GpuMsi {
    $keys = @(Get-GpuMsiKeys)
    if (-not $keys) { return $null }
    foreach ($k in $keys) { $c = Read-Reg $k 'MSISupported'; if (-not ($c.exists -and $c.value -eq 1)) { return $false } }
    return $true
}

function Remove-AppxList([string[]]$names) {
    $n = 0
    foreach ($name in $names) {
        $pk = @(Get-AppxPackage -AllUsers -Name $name -ErrorAction SilentlyContinue)
        foreach ($p in $pk) { try { Remove-AppxPackage -Package $p.PackageFullName -AllUsers -ErrorAction Stop; $n++ } catch { try { Remove-AppxPackage -Package $p.PackageFullName -ErrorAction Stop; $n++ } catch { } } }
        Get-AppxProvisionedPackage -Online -ErrorAction SilentlyContinue | Where-Object { $_.DisplayName -eq $name } |
            ForEach-Object { Remove-AppxProvisionedPackage -Online -PackageName $_.PackageName -ErrorAction SilentlyContinue | Out-Null }
    }
    return "Removed $n app package(s)"
}

# ───────────── Action status / apply / revert ─────────────
function Is-PolicyPath($p) { return ($p -match '[\\/]Policies[\\/]') }

function Get-ActionStatus($id, $a) {
    switch ($a.t) {
        'reg' {
            $c = Read-Reg $a.path $a.name
            if (-not $c.exists) { return 'off' }
            if ([string]$c.value -eq [string]$a.value) { return 'on' } else { return 'off' }
        }
        'svc' {
            $names = Resolve-Services $a
            if (-not $names) { return 'na' }
            foreach ($n in $names) { $c = Read-Reg (Svc-Path $n) 'Start'; if (-not ($c.exists -and $c.value -eq $a.start)) { return 'off' } }
            return 'on'
        }
        'task' {
            $t = Get-ScheduledTask -TaskPath $a.path -TaskName $a.name -ErrorAction SilentlyContinue
            if (-not $t) { return 'na' }
            if ($t.State -eq 'Disabled') { return 'on' } else { return 'off' }
        }
        'power' {
            $v = Get-PowerVal 'SCHEME_CURRENT' $a.sub $a.set
            if (-not $v) { return 'na' }
            if ($null -ne $a.ac -and $v.ac -ne $a.ac) { return 'off' }
            if ($null -ne $a.dc -and $v.dc -ne $a.dc) { return 'off' }
            return 'on'
        }
        'ps' {
            if (-not $a.check) { if (Get-State "flag:$id") { return 'on' } else { return 'off' } }
            $r = & ([scriptblock]::Create($a.check))
            if ($null -eq $r) { return 'na' }
            if ([bool]$r) { return 'on' } else { return 'off' }
        }
        default { return 'na' }
    }
}

function Apply-Action($id, $a) {
    switch ($a.t) {
        'reg' {
            $bk = "reg|$($a.path)|$($a.name)"
            if (-not $Backup.ContainsKey($bk)) { $Backup[$bk] = Read-Reg $a.path $a.name }
            if ($a.del) { Remove-Reg $a.path $a.name } else { Write-Reg $a.path $a.name $a.type $a.value }
        }
        'svc' {
            foreach ($n in Resolve-Services $a) {
                $bk = "svc|$n"
                if (-not $Backup.ContainsKey($bk)) { $Backup[$bk] = Read-Reg (Svc-Path $n) 'Start' }
                Write-Reg (Svc-Path $n) 'Start' 'DWord' $a.start
                if ($a.start -eq 4) { sc.exe stop $n | Out-Null }
            }
        }
        'task' {
            $t = Get-ScheduledTask -TaskPath $a.path -TaskName $a.name -ErrorAction SilentlyContinue
            if ($t) {
                $bk = "task|$($a.path)$($a.name)"
                if (-not $Backup.ContainsKey($bk)) { $Backup[$bk] = @{ state = [string]$t.State } }
                Disable-ScheduledTask -TaskPath $a.path -TaskName $a.name -ErrorAction Stop | Out-Null
            }
        }
        'power' {
            $scheme = Get-ActiveScheme
            $cur = Get-PowerVal $scheme $a.sub $a.set
            if (-not $cur) { return }
            $bk = "power|$scheme|$($a.sub)|$($a.set)"
            if (-not $Backup.ContainsKey($bk)) { $Backup[$bk] = $cur }
            Set-PowerVal $scheme $a.sub $a.set $a.ac $a.dc
        }
        'ps' {
            $null = & ([scriptblock]::Create($a.apply))
            if (-not $a.check) { Set-State "flag:$id" $true }
        }
    }
}

function Revert-Action($id, $a) {
    switch ($a.t) {
        'reg' {
            $bk = "reg|$($a.path)|$($a.name)"
            if ($Backup.ContainsKey($bk)) {
                $b = $Backup[$bk]
                if ($b.exists) { Write-Reg $a.path $a.name $b.kind $b.value } else { Remove-Reg $a.path $a.name }
                $Backup.Remove($bk)
            } elseif ($a.PSObject.Properties.Name -contains 'def') {
                if ($null -eq $a.def) { Remove-Reg $a.path $a.name } else { Write-Reg $a.path $a.name $a.type $a.def }
            } elseif (Is-PolicyPath $a.path) { Remove-Reg $a.path $a.name }
        }
        'svc' {
            foreach ($n in Resolve-Services $a) {
                $bk = "svc|$n"; $start = $a.def
                if ($Backup.ContainsKey($bk) -and $Backup[$bk].exists) { $start = $Backup[$bk].value }
                Write-Reg (Svc-Path $n) 'Start' 'DWord' $start
                $Backup.Remove($bk)
                if ($start -eq 2) { sc.exe start $n | Out-Null }
            }
        }
        'task' {
            $bk = "task|$($a.path)$($a.name)"
            $wasDisabled = $Backup.ContainsKey($bk) -and $Backup[$bk].state -eq 'Disabled'
            if (-not $wasDisabled) { Enable-ScheduledTask -TaskPath $a.path -TaskName $a.name -ErrorAction SilentlyContinue | Out-Null }
            $Backup.Remove($bk)
        }
        'power' {
            $keys = @($Backup.Keys | Where-Object { $_ -like "power|*|$($a.sub)|$($a.set)" })
            foreach ($bk in $keys) {
                $scheme = $bk.Split('|')[1]; $b = $Backup[$bk]
                $ac = $null; $dc = $null
                if ($null -ne $a.ac) { $ac = $b.ac }
                if ($null -ne $a.dc) { $dc = $b.dc }
                try { Set-PowerVal $scheme $a.sub $a.set $ac $dc } catch { }
                $Backup.Remove($bk)
            }
        }
        'ps' {
            if ($a.undo) { $null = & ([scriptblock]::Create($a.undo)) }
            Remove-State "flag:$id"
        }
    }
}

function Get-TweakStatus($tw) {
    $st = @()
    foreach ($a in $tw.actions) {
        try { $st += Get-ActionStatus $tw.id $a } catch { $st += 'off' }
    }
    $real = @($st | Where-Object { $_ -ne 'na' })
    if (-not $real) { return 'na' }
    $on = @($real | Where-Object { $_ -eq 'on' }).Count
    if ($on -eq $real.Count) { return 'applied' }
    if ($on -gt 0) { return 'partial' }
    return 'off'
}

# ───────────── Main ─────────────
$req = Get-Content -Raw -LiteralPath $Request | ConvertFrom-Json
$results = @{}

foreach ($tw in $req.tweaks) {
    $res = @{ ok = $true; errors = @(); message = $null }
    if ($req.mode -eq 'status') {
        $res.status = Get-TweakStatus $tw
    } elseif ($req.mode -eq 'run') {
        foreach ($a in $tw.actions) {
            try {
                $ErrorActionPreference = 'Stop'
                $out = & ([scriptblock]::Create($a.script))
                $res.message = [string](@($out) | Where-Object { $_ -is [string] } | Select-Object -Last 1)
            } catch { $res.ok = $false; $res.errors += $_.Exception.Message }
            finally { $ErrorActionPreference = 'Continue' }
        }
        Write-Log ("RUN    {0} -> {1} {2}" -f $tw.id, $(if ($res.ok) { 'ok' } else { 'FAILED' }), (($res.message, ($res.errors -join '; ')) -join ' '))
    } else {
        # Only revert what Nova applied itself, so settings made elsewhere are never overwritten.
        if ($req.mode -eq 'revert' -and -not (Get-State "applied:$($tw.id)")) {
            $res.skipped = $true; $results[$tw.id] = $res; continue
        }
        $acts = @($tw.actions)
        if ($req.mode -eq 'revert') { [array]::Reverse($acts) }
        foreach ($a in $acts) {
            try {
                $ErrorActionPreference = 'Stop'
                if ($req.mode -eq 'apply') { Apply-Action $tw.id $a } else { Revert-Action $tw.id $a }
            } catch {
                $res.ok = $false
                $what = if ($a.path) { "$($a.path) $($a.name)" } elseif ($a.name) { $a.name } else { $a.t }
                $res.errors += ("{0}: {1}" -f $what, $_.Exception.Message)
            } finally { $ErrorActionPreference = 'Continue' }
        }
        if ($req.mode -eq 'apply') { Set-State "applied:$($tw.id)" $true } else { Remove-State "applied:$($tw.id)" }
        Save-Stores
        Write-Log ("{0} {1} -> {2}{3}" -f $req.mode.ToUpper().PadRight(6), $tw.id, $(if ($res.ok) { 'ok' } else { 'errors' }), $(if ($res.errors) { ' | ' + ($res.errors -join '; ') } else { '' }))
    }
    $results[$tw.id] = $res
}
Save-Stores

[Console]::Out.Write("@@JSON@@")
[Console]::Out.Write((@{ results = $results } | ConvertTo-Json -Depth 6 -Compress))
