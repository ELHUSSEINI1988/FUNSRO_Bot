param(
 [Parameter(Mandatory=$true)][int]$BotPid,
 [Parameter(Mandatory=$true)][int]$ClientPid,
 [Parameter(Mandatory=$true)][string]$OutputFile,
 [ValidateRange(60,3600)][int]$DurationSeconds=900
)
# Passive diagnostics only: never sends input, packets, closes or restarts a process.
$ErrorActionPreference='Stop'
$watchTask=[Diagnostics.Stopwatch]::StartNew()
$identitiesTask=@{}
foreach($pidTask in @($BotPid,$ClientPid)){
 $processTask=Get-Process -Id $pidTask
 $identitiesTask[$pidTask]=@{Start=$processTask.StartTime.ToUniversalTime().Ticks;Cpu=$processTask.TotalProcessorTime.TotalSeconds;Tick=0.0}
}
$directoryTask=Split-Path -Parent ([IO.Path]::GetFullPath($OutputFile))
[IO.Directory]::CreateDirectory($directoryTask) | Out-Null
if(Test-Path -LiteralPath $OutputFile){throw 'Existing evidence is preserved; choose a new output file'}
$nextNoticeTask=0
while($watchTask.Elapsed.TotalSeconds -le $DurationSeconds){
 foreach($pidTask in @($BotPid,$ClientPid)){
  try{$processTask=Get-Process -Id $pidTask}catch{throw "Observed process $pidTask exited; measurement stopped"}
  $identityTask=$identitiesTask[$pidTask]
  if($processTask.StartTime.ToUniversalTime().Ticks -ne $identityTask.Start){throw 'PID identity changed; measurement stopped'}
  $elapsedTask=$watchTask.Elapsed.TotalSeconds
  $cpuTask=$processTask.TotalProcessorTime.TotalSeconds
  $percentTask=if($elapsedTask-$identityTask.Tick -gt 0.1){100*($cpuTask-$identityTask.Cpu)/($elapsedTask-$identityTask.Tick)}else{0}
  [pscustomobject]@{utc=[DateTime]::UtcNow.ToString('o');elapsedSeconds=[Math]::Round($elapsedTask,2);pid=$pidTask;workingSetBytes=$processTask.WorkingSet64;privateBytes=$processTask.PrivateMemorySize64;handles=$processTask.HandleCount;threads=$processTask.Threads.Count;cpuOneCorePercent=[Math]::Round($percentTask,2);cpuMachinePercent=[Math]::Round($percentTask/[Environment]::ProcessorCount,2);responding=$processTask.Responding} | ConvertTo-Json -Compress | Add-Content -LiteralPath $OutputFile -Encoding utf8
  $identityTask.Cpu=$cpuTask;$identityTask.Tick=$elapsedTask
 }
 if($watchTask.Elapsed.TotalSeconds -ge $nextNoticeTask){Write-Output ('PASSIVE_SAMPLE elapsedSeconds='+[int]$watchTask.Elapsed.TotalSeconds);$nextNoticeTask+=60}
 Start-Sleep -Seconds 10
}
Write-Output ('PASSIVE_MEASUREMENT_COMPLETED seconds='+[int]$watchTask.Elapsed.TotalSeconds+'; no automatic game action was performed')
