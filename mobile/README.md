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
Hiện ký bằng khoá debug – cần tạo khoá ký riêng trước khi phát hành.

## API

- `/api/mobile/v1/*`: đăng nhập, trang chủ, lịch, thông báo, phiếu hỗ trợ, KPI, công nợ, duyệt chiết khấu (`Controllers/Api/MobileControllers.cs`).
- Khách hàng, liên hệ, lead, cơ hội dùng chung `/api/v1/*`.
- Token đăng nhập hạn 30 ngày; mất hiệu lực khi đổi mật khẩu hoặc ngưng tài khoản.
