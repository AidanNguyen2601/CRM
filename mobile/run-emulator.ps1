# Chạy ứng dụng di động CRM trên máy ảo (môi trường thử, dữ liệu mẫu, không đụng site thật)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$env:JAVA_HOME = 'D:\dev\jdk17'; $env:ANDROID_HOME = 'D:\dev\android'; $env:ANDROID_SDK_ROOT = 'D:\dev\android'
$env:ANDROID_AVD_HOME = 'D:\dev\avd'; $env:GRADLE_USER_HOME = 'D:\dev\gradle'; $env:PUB_CACHE = 'D:\dev\pub-cache'
$adb = 'D:\dev\android\platform-tools\adb.exe'
$server = if ($args[0]) { $args[0] } else { 'http://10.0.2.2:8100' }

if (-not (Get-Process qemu-system-x86_64 -ErrorAction SilentlyContinue)) {
    Start-Process D:\dev\android\emulator\emulator.exe -ArgumentList '-avd', 'CRM_Phone', '-memory', '3072', '-no-metrics'
}
& $adb wait-for-device
while ((& $adb shell getprop sys.boot_completed) -ne '1') { Start-Sleep 5 }

# flutter run: sửa mã xong bấm r trong cửa sổ này để nạp lại ngay, bấm q để thoát
Set-Location "$root\mobile"
& D:\dev\flutter\bin\flutter.bat run -d emulator-5554 "--dart-define=CRM_URL=$server"
