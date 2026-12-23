# CRM – ứng dụng di động (Flutter, Android)

Đăng nhập bằng tài khoản CRM; quyền, vùng dữ liệu, khoá tạm, xác thực 2 lớp và che SĐT / email giống bản web.

- **Trang chủ**: việc hôm nay / quá hạn, pipeline, phiếu hỗ trợ, KPI tháng; quản lý có KPI đội, công nợ, duyệt chiết khấu.
- **Kinh doanh**: khách hàng, liên hệ, lead (thêm mới, đổi trạng thái), cơ hội (chuyển giai đoạn), ghi cuộc gọi / cuộc gặp.
- **Công việc**: lịch theo hôm nay / quá hạn / kế hoạch / đã xong, hoàn thành việc, thông báo.
- **Hỗ trợ**: danh sách phiếu, tạo phiếu, trao đổi, nhận xử lý, giải quyết.

## Chạy trên máy ảo

Công cụ cài ở `D:\dev` (Flutter, JDK 17, Android SDK, máy ảo `CRM_Phone`).

```powershell
.\run-emulator.ps1                          # nối site http://10.0.2.2:8100
.\run-emulator.ps1 http://10.0.2.2:5199     # nối bản chạy thử trên máy
```

`10.0.2.2` là địa chỉ máy tính chủ nhìn từ máy ảo. Địa chỉ máy chủ đổi được ở màn hình đăng nhập (mục "Máy chủ").

Bản phát hành (`flutter build apk --release`) chỉ gọi được `https://`; `http://` chỉ dùng cho bản thử (debug).
Bản phát hành ký bằng khoá riêng, xem mục "Khoá ký bản phát hành".

## Khoá ký bản phát hành

Bản phát hành ký bằng khoá riêng (alias `upload`, RSA 4096, hạn đến 2054), nằm **ngoài repo**:

- `D:\dev\keys\crm-upload.jks`: khoá
- `D:\dev\keys\crm-upload-password.txt`: mật khẩu
- `android/key.properties` (không commit): trỏ tới khoá và mật khẩu

Thiếu `android/key.properties` thì `flutter build apk --release` dừng với lỗi, không ký bằng khoá debug.

**Sao lưu khoá và mật khẩu ra nơi an toàn** (ổ khác, trình quản lý mật khẩu). Mất khoá thì không phát hành bản cập nhật cho app đã cài được, người dùng phải gỡ ra cài lại.

Mẫu `android/key.properties` trên máy khác:

```
storePassword=<mật khẩu>
keyPassword=<mật khẩu>
keyAlias=upload
storeFile=D:/dev/keys/crm-upload.jks
```

SHA-256 của chứng chỉ: `79:82:29:BF:08:94:CC:31:BE:6B:07:53:97:70:BA:CF:91:59:29:28:43:9B:D2:6C:A4:C9:67:B4:59:8E:AC:59`

## API

- `/api/mobile/v1/*`: đăng nhập, trang chủ, lịch, thông báo, phiếu hỗ trợ, KPI, công nợ, duyệt chiết khấu (`Controllers/Api/MobileControllers.cs`).
- Khách hàng, liên hệ, lead, cơ hội dùng chung `/api/v1/*`.
- Token đăng nhập hạn 30 ngày; mất hiệu lực khi đổi mật khẩu hoặc ngưng tài khoản.
