<#
  Cài 2 tác vụ Task Scheduler (chạy bằng tài khoản Windows hiện tại, khi đã đăng nhập – Docker Desktop cũng chỉ chạy lúc đó):
   - "CRM - Sao lưu hằng ngày": 02:00 mỗi ngày; máy tắt / ngủ lúc 02:00 thì chạy bù khi bật lại.
   - "CRM - Giám sát": mỗi 10 phút.
  Gỡ: .\install-tasks.ps1 -Remove
#>
param([switch]$Remove, [string]$BackupDir = 'D:\Backups\CRM')
$ErrorActionPreference = 'Stop'
$script = Join-Path $PSScriptRoot 'crm-ops.ps1'
$names = 'CRM - Sao lưu hằng ngày', 'CRM - Giám sát'

foreach ($n in $names) { if (Get-ScheduledTask -TaskName $n -ErrorAction SilentlyContinue) { Unregister-ScheduledTask -TaskName $n -Confirm:$false } }
if ($Remove) { Write-Output 'Đã gỡ các tác vụ CRM.'; exit 0 }

# conhost --headless: chạy PowerShell không hiện cửa sổ
function New-OpsAction([string]$mode) {
    New-ScheduledTaskAction -Execute 'conhost.exe' -Argument "--headless powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$script`" -Mode $mode -BackupDir `"$BackupDir`""
}
$user = "$env:USERDOMAIN\$env:USERNAME"
$principal = New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Limited
$settings = New-ScheduledTaskSettingsSet -StartWhenAvailable -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit (New-TimeSpan -Minutes 30) -MultipleInstances IgnoreNew

Register-ScheduledTask -TaskName $names[0] -Description 'Sao lưu CRM_DB, kiểm tra đọc lại, chép ra máy chủ, giữ 14 ngày (deploy\ops\crm-ops.ps1)' `
    -Action (New-OpsAction 'Backup') -Trigger (New-ScheduledTaskTrigger -Daily -At '02:00') -Principal $principal -Settings $settings | Out-Null

$watch = New-ScheduledTaskTrigger -Once -At (Get-Date).Date.AddMinutes(5) -RepetitionInterval (New-TimeSpan -Minutes 10)
Register-ScheduledTask -TaskName $names[1] -Description 'Bật lại container CRM / CSDL khi dừng, ghi nhật ký (deploy\ops\crm-ops.ps1)' `
    -Action (New-OpsAction 'Watch') -Trigger @($watch, (New-ScheduledTaskTrigger -AtLogOn -User $user)) -Principal $principal -Settings $settings | Out-Null

Get-ScheduledTask -TaskName $names | Select-Object TaskName, State
