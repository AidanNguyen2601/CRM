<#
  Vận hành CRM trên máy chủ Windows + Docker Desktop (Phương án B: dùng chung SQL Server healthtracker-db).

  -Mode Backup : sao lưu CRM_DB (nén, checksum, kiểm tra đọc lại), chép ra thư mục máy chủ, xoá bản tự động quá hạn.
  -Mode Watch  : container CSDL / web dừng thì bật lại; web "unhealthy" trong khi CSDL vẫn chạy thì khởi động lại web;
                 ghi nhật ký khi trạng thái thay đổi và khi bản sao lưu gần nhất đã quá 36 giờ.

  Mật khẩu sa đọc từ chính container CSDL, không lưu trong script. Nhật ký: <BackupDir>\ops.log
  Cài lịch chạy: deploy\ops\install-tasks.ps1
#>
param(
    [Parameter(Mandatory)][ValidateSet('Backup', 'Watch')][string]$Mode,
    [string]$BackupDir = 'D:\Backups\CRM',
    [int]$KeepDays = 14,
    [string]$DbContainer = 'healthtracker-db',
    [string]$WebContainer = 'crm-web',
    [string]$Database = 'CRM_DB',
    [string]$HealthUrl = 'http://localhost:8100/health'
)
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force $BackupDir | Out-Null
$log = Join-Path $BackupDir 'ops.log'

function Write-OpsLog([string]$level, [string]$text) {
    $line = '{0:yyyy-MM-dd HH:mm:ss} [{1}] {2}' -f (Get-Date), $level, $text
    Add-Content -Path $log -Value $line -Encoding utf8
    Write-Output $line
}

# Lệnh docker: trả về (mã thoát, nội dung); không để lỗi của docker dừng script
function Invoke-Docker([string[]]$argList) {
    $out = & docker @argList 2>&1 | Out-String
    return @($LASTEXITCODE, $out.Trim())
}

function Get-ContainerState([string]$name) {
    $r = Invoke-Docker @('inspect', '-f', '{{.State.Status}}|{{if .State.Health}}{{.State.Health.Status}}{{end}}', $name)
    if ($r[0] -ne 0) { return $null }
    $p = $r[1].Split('|'); return [pscustomobject]@{ Status = $p[0]; Health = $p[1] }
}

function Invoke-Sql([string]$query) {
    $pw = (Invoke-Docker @('exec', $DbContainer, 'printenv', 'MSSQL_SA_PASSWORD'))[1]
    $r = Invoke-Docker @('exec', $DbContainer, '/opt/mssql-tools18/bin/sqlcmd', '-C', '-S', 'localhost', '-U', 'sa', '-P', $pw, '-b', '-h', '-1', '-W', '-Q', $query)
    if ($r[0] -ne 0) { throw "sqlcmd lỗi: $($r[1])" }
    return $r[1]
}

# Docker Desktop chưa chạy thì không làm được gì: ghi nhật ký rồi thoát
if ((Invoke-Docker @('info', '--format', '{{.ServerVersion}}'))[0] -ne 0) {
    Write-OpsLog 'LOI' 'Docker chưa chạy (Docker Desktop chưa mở?).'
    exit 2
}

if ($Mode -eq 'Backup') {
    try {
        $db = Get-ContainerState $DbContainer
        if ($db.Status -ne 'running') { throw "Container CSDL $DbContainer đang ở trạng thái '$($db.Status)'." }
        $name = 'CRM_DB_auto_{0:yyyyMMdd_HHmmss}.bak' -f (Get-Date)
        $remote = "/var/opt/mssql/backup/$name"
        Invoke-Sql "BACKUP DATABASE [$Database] TO DISK = N'$remote' WITH INIT, COMPRESSION, CHECKSUM; RESTORE VERIFYONLY FROM DISK = N'$remote' WITH CHECKSUM;" | Out-Null
        $copy = Invoke-Docker @('cp', "${DbContainer}:$remote", (Join-Path $BackupDir $name))
        if ($copy[0] -ne 0) { throw "Không chép được bản sao lưu ra máy chủ: $($copy[1])" }
        $size = [math]::Round((Get-Item (Join-Path $BackupDir $name)).Length / 1MB, 1)
        # Chỉ xoá bản tự động; bản sao lưu tay trước mỗi lần triển khai được giữ lại
        Invoke-Docker @('exec', $DbContainer, 'find', '/var/opt/mssql/backup', '-name', 'CRM_DB_auto_*.bak', '-mtime', "+$KeepDays", '-delete') | Out-Null
        $old = Get-ChildItem $BackupDir -Filter 'CRM_DB_auto_*.bak' | Where-Object { $_.LastWriteTime -lt (Get-Date).AddDays(-$KeepDays) }
        $old | Remove-Item -Force
        Write-OpsLog 'OK' "Sao lưu $Database → $name ($size MB), đã kiểm tra đọc lại; xoá $($old.Count) bản cũ hơn $KeepDays ngày."
    }
    catch { Write-OpsLog 'LOI' "Sao lưu thất bại: $($_.Exception.Message)"; exit 1 }
    exit 0
}

# ===== Watch =====
$stateFile = Join-Path $BackupDir 'ops.state'
$prev = if (Test-Path $stateFile) { [string](Get-Content $stateFile -Raw) } else { $null }   # $null: lần đầu, luôn ghi một dòng
$notes = New-Object System.Collections.Generic.List[string]

foreach ($c in @($DbContainer, $WebContainer)) {
    $s = Get-ContainerState $c
    if ($null -eq $s) { $notes.Add("Không tìm thấy container $c."); continue }
    if ($s.Status -ne 'running') {
        $r = Invoke-Docker @('start', $c)
        Write-OpsLog ($(if ($r[0] -eq 0) { 'SUA' } else { 'LOI' })) "Container $c đang '$($s.Status)' → docker start: $(if ($r[0] -eq 0) { 'đã bật lại' } else { $r[1] })"
    }
}

# Web báo unhealthy trong khi CSDL vẫn khoẻ → khởi động lại web (nếu CSDL hỏng thì khởi động web cũng không giúp gì)
$web = Get-ContainerState $WebContainer; $db = Get-ContainerState $DbContainer
if ($web -and $db -and $web.Health -eq 'unhealthy' -and $db.Status -eq 'running' -and $db.Health -ne 'unhealthy') {
    $r = Invoke-Docker @('restart', $WebContainer)
    Write-OpsLog ($(if ($r[0] -eq 0) { 'SUA' } else { 'LOI' })) "Web $WebContainer unhealthy trong khi CSDL vẫn chạy → docker restart."
}

try { $code = (Invoke-WebRequest $HealthUrl -UseBasicParsing -TimeoutSec 15).StatusCode } catch { $code = $_.Exception.Response.StatusCode.value__; if (-not $code) { $code = 0 } }
if ($code -ne 200) { $notes.Add("$HealthUrl trả về $code.") }

$latest = Get-ChildItem $BackupDir -Filter 'CRM_DB_auto_*.bak' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (-not $latest) { $notes.Add('Chưa có bản sao lưu tự động nào.') }
elseif ($latest.LastWriteTime -lt (Get-Date).AddHours(-36)) { $notes.Add("Bản sao lưu gần nhất đã cũ: $($latest.Name).") }

# Chỉ ghi khi trạng thái thay đổi để nhật ký không bị lặp mỗi 10 phút
$now = if ($notes.Count -eq 0) { 'OK' } else { ($notes | Sort-Object) -join ' ' }
if ($now -ne $prev) {
    if ($notes.Count -eq 0) { Write-OpsLog 'OK' 'CRM hoạt động bình thường.' } else { Write-OpsLog 'CANH BAO' $now }
    Set-Content -Path $stateFile -Value $now -Encoding utf8 -NoNewline
}
exit 0
