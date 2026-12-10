# Quản lý nhà thuốc WinForms

Mở [QuanLyHieuThuoc.slnx](QuanLyHieuThuoc.slnx) bằng Visual Studio có workload **.NET desktop development**, hỗ trợ `.slnx` và .NET Framework 4.7.2 Developer Pack. Bốn project giữ đường dẫn hiện có trong Solution và build thành `Pharmacy.Shared.dll`, `Pharmacy.Server.exe`, `Pharmacy.Client.exe` và `Pharmacy.Display.exe`.

## Chạy lần đầu

1. Chạy **Pharmacy.Server**. Trên Server Monitor, nhập mật khẩu ít nhất 8 ký tự và bấm **Bật Server**. Tài khoản ban đầu là `admin`. Port mặc định là `15000`. Server lưu SQLite tại `%LOCALAPPDATA%\Pharmacy\pharmacy.db`.
2. Chạy **Pharmacy.Client** và đăng nhập `admin`. Mở **Nhân viên** để tạo một tài khoản `Pharmacist` và một tài khoản `Warehouse`. Hồ sơ đăng ký từ màn hình đăng nhập ở trạng thái chờ kích hoạt. Menu được tải theo vai trò do Server trả về.
3. Tạo mã thuốc trong **Danh mục thuốc**, gồm giá theo viên và quy đổi Hộp/Vỉ/Viên. Thủ kho tạo nhà cung cấp, lập phiếu nhập lô rồi quản lý duyệt. Thu ngân mở ca và bắt đầu POS.
4. Chạy **Pharmacy.Display**. Chọn **Gọi số** hoặc **Giỏ hàng**. Với chế độ giỏ hàng, nhập đúng tên quầy của ca đang mở rồi bật **Đồng bộ màn hình quầy** tại POS. Nhấn F11 để dùng toàn màn hình.

Khi chạy cùng máy, giữ địa chỉ `127.0.0.1`. Khi chạy nhiều máy, bật **Lắng nghe LAN** trên Server Monitor, mở port TCP trên Windows Firewall và cấu hình Client bằng `PHARMACY_HOST` / `PHARMACY_PORT` hoặc `Pharmacy.Client.exe.config`. Màn hình khách cho phép nhập host và port trực tiếp. Dùng TLS cho môi trường có dữ liệu thật. Server nhận chứng chỉ PFX qua `PHARMACY_TLS_PFX` và `PHARMACY_TLS_PASSWORD`. Client dùng `PHARMACY_TLS=true`, trỏ tới tên máy khớp chứng chỉ và xác minh theo kho chứng chỉ Windows.

## Đối chiếu 14 phân hệ

| Phân hệ | Trước khi sửa | Hiện tại |
| --- | --- | --- |
| 1. Xác thực và phiên | Có màn hình đăng nhập, đăng ký và OTP | Menu theo vai trò, kiểm tra quyền tại Server, chặn đăng nhập trùng, đăng xuất và ngắt phiên |
| 2. Server Monitor | Server console, log cơ bản | WinForms có chọn port, bật/tắt, xem IP/cổng/nhân viên/vai trò, ngắt phiên, log gói tin vào/ra |
| 3. Audit Log | Chưa có | Server ghi người thực hiện, IP, đối tượng và thao tác. Client quản lý chỉ đọc |
| 4. POS và hóa đơn | Chưa có | Tìm thuốc, quy đổi đơn vị và tính giá tại Server. Có thể xem, in và xuất PDF hóa đơn đã lưu. Ghi hóa đơn mới chờ tích hợp thanh toán |
| 5. CRM và dị ứng | Chưa có | Hồ sơ theo SĐT, lịch sử mua qua các quầy, điểm thành viên và cảnh báo dị ứng trong giỏ |
| 6. Đơn thuốc Rx | Chưa có | Gửi ảnh, xem ảnh, duyệt từ xa, ràng buộc phê duyệt với giỏ và khách, so khớp cặp hoạt chất theo quy tắc |
| 7. Khuyến mãi | Chưa có | Bật/tắt voucher giới hạn lượt, ưu đãi thành viên, ưu đãi theo lô cận hạn, chống dùng trùng lượt |
| 8. Hàng đợi | Chưa có | Cấp số, chờ soạn, đang soạn, mời nhận tại quầy, hoàn tất. Display nhận cập nhật |
| 9. Danh mục, kho FEFO | Có bảng sản phẩm SQL cũ | Danh mục, tồn theo lô, hạn dùng, xuất FEFO, theo dõi hộp/vỉ/viên lẻ và đồng bộ giá/tồn |
| 10. NCC và phê duyệt | Chưa có | Hồ sơ NCC, phiếu nhập/trả/hủy/kiểm kê/tách lẻ, duyệt giao dịch, chuyển yêu cầu tiếp thuốc đến thủ kho |
| 11. Ca làm việc | Chưa có | Mở ca theo quầy, ghi giao dịch theo ca, chốt quỹ tiền mặt và chênh lệch |
| 12. Cảnh báo Server Push | Chưa có | Timer 30 giây kiểm tra tồn dưới định mức, lô cận hạn và hết hạn, báo cho quản lý/thủ kho |
| 13. Chat và tệp | Chưa có | Gửi theo người, vai trò hoặc tất cả nhân viên. Ảnh/PDF tối đa 5 MB đi qua khung nhị phân |
| 14. Báo cáo | Chưa có | Doanh thu ngày/tháng, lịch sử hóa đơn, top thuốc, biểu đồ, xuất Excel và PDF |

Khi duyệt trả hoặc kiểm kê, Server kiểm tra lại trạng thái lô. Báo cáo và các mốc hạn dùng tính theo giờ Việt Nam. Giá tính bằng VND nguyên, điểm thưởng là 1 điểm mỗi 10.000 ₫, giảm 2% từ 100 điểm và 5% từ 500 điểm.

## Điểm tích hợp thanh toán

- **POS** — [DashboardPos.cs](DoAn/GUI/DashboardPos.cs) có nút **Thanh toán (chưa tích hợp)** đang tắt. Dùng `CartPayload()` để lấy giỏ và `QUOTE` để lấy tổng tiền, khuyến mãi và cảnh báo từ Server.
- **Server** — Nhánh `SALE` trong [PharmacyService.cs](PharmacyServer/BLL/PharmacyService.cs) hiện trả lỗi chưa tích hợp. Sau khi xác minh khoản thu tại Server, gọi `FinalizeSale` trong [Sales.cs](PharmacyServer/BLL/Sales.cs) với số tiền và phương thức đã xác minh. Nhánh này chạy trong giao dịch SQLite. Hàm đối chiếu lại giỏ và giá, ghi hóa đơn, trừ tồn theo FEFO, cập nhật voucher và điểm, đồng thời dùng mã giao dịch `Id` để xử lý yêu cầu lặp.
- **Display** — `DISPLAY_GET` hiện trả dòng hàng và tổng tiền. Giao diện có thể mở rộng tại `Render()` trong [DisplayForm.cs](PharmacyDisplay/DisplayForm.cs) khi có dữ liệu thanh toán từ phần tích hợp.

Các trường tiền và phương thức trên hóa đơn cũ vẫn được đọc để phục vụ lịch sử và chốt ca.

## Cấu hình môi trường

| Biến | Mục đích |
| --- | --- |
| `PHARMACY_DB` | Đường dẫn tệp SQLite trên Server |
| `PHARMACY_ADMIN_PASSWORD` | Mật khẩu Admin lần đầu nếu ô trên Monitor để trống |
| `PHARMACY_LEGACY_SQL` | Chuỗi kết nối chỉ đọc đến cơ sở dữ liệu SQL cũ. Chỉ dùng khi khởi tạo SQLite mới. Nhập tài khoản có hash PBKDF2, đổi `Cashier` thành `Pharmacist`, đặt mật khẩu Admin gốc theo lần khởi tạo mới |
| `PHARMACY_SMTP_USER`, `PHARMACY_SMTP_PASSWORD`, `PHARMACY_SMTP_HOST` | Gửi email OTP qua SMTP TLS cổng 587. Host mặc định `smtp.gmail.com` |

Khi chuyển từ SQL Server cũ, ứng dụng chỉ có luồng nhập tài khoản. Các bảng sản phẩm cũ thiếu dữ liệu cần cho FEFO, nên lập danh mục và lô tồn đầu kỳ trong ứng dụng mới. Script [SQLQuery1.sql](SQLQuery1.sql) giữ để tham chiếu hoặc truy cập cơ sở dữ liệu trước đây.

Quy tắc tương tác mặc định rỗng. Quản lý nhập cặp hoạt chất, mức áp dụng và nguồn tham chiếu. Luồng thử dùng quy tắc giả lập. Triển khai lâm sàng cần danh mục và nguồn tương tác đã được dược sĩ xác minh.

## Kiểm tra lại

Chạy `powershell -ExecutionPolicy Bypass -File .\Verification\Run-Smoke.ps1` từ thư mục chứa README. Kịch bản khởi động Server trên cổng loopback tạm, gửi lệnh qua TCP, kiểm tra giỏ hàng, lịch sử hóa đơn và từ chối thanh toán, rồi thử các màn hình WinForms và xuất tệp. Thêm `-KeepArtifacts` để giữ ảnh chụp và báo cáo kiểm thử.
