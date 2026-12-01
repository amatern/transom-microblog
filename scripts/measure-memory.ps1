# Total private and working-set memory for the app and its process tree (WebView2 runs out of
# process, so measuring Transom.App alone would flatter it).
param([string]$ProcessName = 'Transom.App')
$root = Get-Process -Name $ProcessName -ErrorAction Stop | Select-Object -First 1
$all = Get-CimInstance Win32_Process
function Get-Tree([int]$id) {
    $id
    $all | Where-Object ParentProcessId -eq $id | ForEach-Object { Get-Tree $_.ProcessId }
}
# Exclude this script's own process and its parent shell chain below the app (a caller may have
# started powershell as a child of the app; that is the measurer, not the app).
$self = New-Object System.Collections.Generic.HashSet[int]
$cur = $PID
while ($cur) {
    [void]$self.Add([int]$cur)
    $cur = ($all | Where-Object { $_.ProcessId -eq $cur } | Select-Object -First 1).ParentProcessId
    if ($cur -eq $root.Id) { break }
}
foreach ($c in $all) { if ($self.Contains([int]$c.ParentProcessId)) { [void]$self.Add([int]$c.ProcessId) } }
$ids = @(Get-Tree $root.Id | Where-Object { -not $self.Contains([int]$_) })
$procs = Get-Process -Id $ids -ErrorAction SilentlyContinue
[pscustomobject]@{
    Processes    = $procs.Count
    PrivateMB    = [math]::Round(($procs | Measure-Object PrivateMemorySize64 -Sum).Sum / 1MB, 1)
    WorkingSetMB = [math]::Round(($procs | Measure-Object WorkingSet64 -Sum).Sum / 1MB, 1)
}
