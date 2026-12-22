# Hệ thống quản lý nhà thuốc

**Đồ án Lập trình mạng căn bản · NT106.R12 · Nhóm 11**
Trường Đại học Công nghệ Thông tin, ĐHQG-HCM · Khoa Mạng máy tính và Truyền thông

Ứng dụng WinForms cho phép nhiều quầy bán hàng, thủ kho và quản lý cùng làm việc trên một cơ sở dữ liệu. Máy chủ xử lý nghiệp vụ và thông báo thay đổi qua TCP. Màn hình khách có thể hiển thị hàng đợi chung hoặc giỏ hàng và biên lai của một quầy.

## Chạy thử trên một máy

Cần Windows, Visual Studio hỗ trợ `.slnx`, workload **.NET desktop development** và **.NET Framework 4.7.2 Developer Pack**.

1. Mở [QuanLyHieuThuoc.slnx](QuanLyHieuThuoc.slnx), chọn **Restore NuGet Packages** rồi **Build Solution**. Các gói chính gồm AntdUI 2.5.0, Newtonsoft.Json 13.0.4 và PDFsharp 1.50.5147.
2. Chạy **Pharmacy.Server**. Lần đầu tạo dữ liệu, nhập mật khẩu từ 8 ký tự cho tài khoản `admin` trên Server Monitor rồi chọn **Bật Server**. Giữ địa chỉ mặc định `127.0.0.1` và cổng TCP `15000`.
3. Giữ Server đang chạy, mở **Pharmacy.Client** và đăng nhập bằng `admin`. Trong **Nhân viên**, tạo hoặc kích hoạt tài khoản thu ngân (`Pharmacist`) và thủ kho (`Warehouse`). Tài khoản tự đăng ký cần quản lý kích hoạt.
4. Tạo thuốc trong **Danh mục thuốc**, khai báo giá theo viên và quy cách hộp, vỉ, viên. Thủ kho tạo nhà cung cấp và lập phiếu nhập lô. Quản lý duyệt phiếu để có tồn bán được.
5. Thu ngân mở ca tại một quầy, chẳng hạn `Quầy 1`. Dùng **F2** để tìm thuốc và **F9** để thanh toán hoặc kiểm tra giao dịch đang chờ.
6. Chạy **Pharmacy.Display** và chọn **Gọi số** hoặc **Giỏ hàng**. Với giỏ hàng, nhập đúng tên quầy của ca đang mở và bật **Đồng bộ màn hình quầy** tại POS. Nhấn **F11** để chuyển chế độ toàn màn hình.

**Thử nhanh Server Push:** Chọn **Gọi số** trên Display. Tại POS, cấp số rồi chuyển qua **Đang soạn** và **Mời nhận**. Kiểm tra số vừa gọi và tên quầy trên Display. Luồng này có thể trình diễn trước khi nhập tồn kho.

## Kiến trúc và giao thức mạng

```mermaid
flowchart LR
    C["Pharmacy.Client<br/>Quản lý, thu ngân, thủ kho"]
    D["Pharmacy.Display<br/>Gọi số hoặc giỏ hàng"]
    subgraph W["Máy chủ Windows"]
        S["Pharmacy.Server<br/>Phiên TCP và nghiệp vụ"]
        DB[("SQLite")]
        S <--> DB
    end
    C <-->|TCP 15000| S
    D <-->|TCP 15000| S
```

| Project | Vai trò |
| --- | --- |
| [Pharmacy.Shared](SharedModels) | Định nghĩa lệnh, DTO, gói JSON, khung TCP và SocketClient dùng chung. |
| [Pharmacy.Server](PharmacyServer) | Quản lý kết nối, xác thực, phân quyền, giao dịch SQLite, Server Push và Server Monitor. |
| [Pharmacy.Client](DoAn) | Giao diện WinForms cho `Admin`, `Pharmacist` và `Warehouse`. |
| [Pharmacy.Display](PharmacyDisplay) | Ứng dụng chỉ xem, đăng ký hàng đợi hoặc giỏ hàng theo quầy. |

- **Đóng khung TCP.** [TcpFraming.cs](SharedModels/TcpFraming.cs) đọc đủ từng phần của gói. Tiền tố 4 byte là số nguyên có dấu. Trị tuyệt đối cho biết độ dài JSON UTF-8, tối đa 10 MiB. Nếu tiền tố âm, sau JSON có thêm 4 byte độ dài tệp và phần nhị phân tối đa 5 MiB.
- **Phản hồi và sự kiện.** [SocketClient.cs](SharedModels/SocketClient.cs) ghép phản hồi với yêu cầu bằng `RequestId`. Gói không có `RequestId` được chuyển cho bộ xử lý thông báo chủ động.
- **Đồng bộ Display.** [DisplayForm.cs](PharmacyDisplay/DisplayForm.cs) đăng ký bằng `SUBSCRIBE`. Khi nhận `QUEUE_CHANGED` hoặc `DISPLAY_CHANGED`, Display đánh dấu cần tải lại bằng `QUEUE` hoặc `DISPLAY_GET`. Trong lúc kết nối, Display cũng làm mới khoảng 9 giây một lần.
- **Dữ liệu.** Chỉ Server truy cập [SQLite](PharmacyServer/DAL/SqliteStore.cs). Bảng `records` lưu dữ liệu JSON theo khóa ghép `(kind, id)`. Các bảng `files`, `audit` và `invoice_index` phục vụ lưu tệp, ghi nhật ký và tra cứu hóa đơn.

## 14 phân hệ

| Phân hệ | Chức năng |
| --- | --- |
| 1. Xác thực và phiên | Menu theo vai trò, kiểm tra quyền tại Server, chặn đăng nhập trùng, đăng xuất và ngắt phiên |
| 2. Server Monitor | WinForms có chọn port, bật/tắt, xem IP/cổng/nhân viên/vai trò, ngắt phiên, log gói tin vào/ra |
| 3. Audit Log | Server ghi người thực hiện, IP, đối tượng và thao tác. Client quản lý chỉ đọc |
| 4. POS và hóa đơn | Tìm thuốc, quy đổi đơn vị, tính giá tại Server, ghi nhận thanh toán, in và xuất PDF hóa đơn |
| 5. CRM và dị ứng | Hồ sơ theo SĐT, lịch sử mua qua các quầy, điểm thành viên và cảnh báo dị ứng trong giỏ |
| 6. Đơn thuốc Rx | Gửi ảnh, xem ảnh, duyệt từ xa, ràng buộc phê duyệt với giỏ và khách, so khớp cặp hoạt chất theo quy tắc |
| 7. Khuyến mãi | Bật/tắt voucher giới hạn lượt, ưu đãi thành viên, ưu đãi theo lô cận hạn, chống dùng trùng lượt |
| 8. Hàng đợi | Cấp số, chờ soạn, đang soạn, mời nhận tại quầy, hoàn tất. Display nhận cập nhật |
| 9. Danh mục, kho FEFO | Danh mục, tồn theo lô, hạn dùng, xuất FEFO, theo dõi hộp/vỉ/viên lẻ và đồng bộ giá/tồn |
| 10. NCC và phê duyệt | Hồ sơ NCC, phiếu nhập/trả/hủy/kiểm kê/tách lẻ, duyệt giao dịch, chuyển yêu cầu tiếp thuốc đến thủ kho |
| 11. Ca làm việc | Mở ca theo quầy, chốt quỹ, ghi riêng tiền hoàn và cho quản lý đóng ca thay nhân viên |
| 12. Cảnh báo Server Push | Timer 30 giây kiểm tra tồn dưới định mức, lô cận hạn và hết hạn, báo cho quản lý/thủ kho |
| 13. Chat và tệp | Gửi theo người, vai trò hoặc tất cả nhân viên. Ảnh/PDF tối đa 5 MiB đi qua khung nhị phân |
| 14. Báo cáo | Doanh thu ngày/tháng, lịch sử hóa đơn, top thuốc, biểu đồ, xuất Excel và PDF |

Khi duyệt trả hoặc kiểm kê, Server kiểm tra lại trạng thái lô. Báo cáo và các mốc hạn dùng tính theo giờ Việt Nam. Giá tính bằng VND nguyên, điểm thưởng là 1 điểm mỗi 10.000 ₫, giảm 2% từ 100 điểm và 5% từ 500 điểm.

## Thanh toán, đối soát và hàng trả

Thu ngân mở ca và gửi `QUOTE` để lấy giá cùng các cảnh báo. POS hỗ trợ tiền mặt, thẻ và chuyển khoản. Thu ngân xác nhận thủ công các khoản qua thẻ hoặc chuyển khoản. Trước khi gửi `SALE`, [POS](DoAn/GUI/DashboardPos.cs) lưu giao dịch chờ trên máy thu ngân.

[Server](PharmacyServer/BLL/Sales.cs) kiểm tra lại giỏ, số tiền và ca làm việc. Hóa đơn, tồn theo lô, lượt voucher, điểm khách hàng và trạng thái đơn Rx được cập nhật trong cùng giao dịch SQLite. Khi bật đồng bộ, [ServerEngine](PharmacyServer/ServerEngine.cs) giữ biên lai theo quầy trong 5 giây và phát `DISPLAY_CHANGED` để Display gọi `DISPLAY_GET`.

### Khi POS mất phản hồi

Trên cùng máy và tài khoản thu ngân, chọn **Kiểm tra lại**. POS gửi `SALE_RESOLVE` với mã giao dịch `Id` đã lưu. Mỗi yêu cầu mạng có `RequestId` riêng, còn `Id` được giữ nguyên khi gửi lại để tránh ghi trùng hóa đơn.

| Kết quả | Cách xử lý |
| --- | --- |
| `Invoice` | POS nhận lại hóa đơn đã ghi và xóa giao dịch chờ. |
| `Pending` | Gửi lại cùng mã và dữ liệu đã lưu hoặc chọn **Khóa để hoàn khoản đã thu**. |
| `AwaitingRefund` | Mã đã bị khóa. Sau khi hoàn khoản thực nhận, xác nhận và nhập ghi chú đối soát. |
| `Refunded` | POS xóa giao dịch chờ đã hoàn tiền. |

### Hủy hóa đơn và nhập lại thuốc

- **Hủy hóa đơn đã ghi** cần quản lý xác nhận hoàn tiền. Khoản hoàn tiền mặt được trừ tại ca đang mở của quầy thực chi. Hủy hóa đơn không tự cộng tồn kho.
- **Nhận thuốc trả** qua **Hóa đơn → Nhận thuốc trả**. Ghi số lượng thực nhận theo lô và quy cách. Chỉ cộng tồn khi quản lý duyệt phiếu và xác nhận thuốc đủ điều kiện nhập lại. Hóa đơn đã hủy theo cơ chế cũ bị chặn nhập lại để tránh cộng kho hai lần.
- **Kiểm kê** ghi riêng hộp nguyên, vỉ nguyên và viên lẻ. Nếu phiên bản lô thay đổi sau khi lập phiếu hoặc phiếu cũ thiếu phiên bản tồn, cần lập lại phiếu.

## Cấu hình mạng và môi trường

Khi chạy nhiều máy, chọn **Lắng nghe LAN** trước khi bật Server. Cho phép cổng TCP đã chọn trên Windows Firewall đối với các máy trạm cần kết nối. Client đọc biến môi trường hoặc các khóa `ServerHost`, `ServerPort`, `ServerTls` trong `Pharmacy.Client.exe.config`. Display cho phép nhập địa chỉ, cổng và chọn TLS trên giao diện.

| Biến | Nơi dùng và ý nghĩa |
| --- | --- |
| `PHARMACY_HOST` | Địa chỉ Server cho Client, mặc định `127.0.0.1`. |
| `PHARMACY_PORT` | Cổng TCP cho Server Monitor và Client, mặc định `15000`. |
| `PHARMACY_TLS_PFX`, `PHARMACY_TLS_PASSWORD` | Đường dẫn chứng chỉ PFX và mật khẩu trên Server để bật TLS 1.2. |
| `PHARMACY_TLS` | Đặt `true` trên Client khi Server sử dụng TLS. Tên máy hoặc IP phải khớp chứng chỉ được Windows tin cậy. |
| `PHARMACY_DB` | Tệp SQLite trên Server, mặc định `%LOCALAPPDATA%\Pharmacy\pharmacy.db`. |
| `PHARMACY_ADMIN_PASSWORD` | Mật khẩu Admin lần đầu nếu ô trên Monitor để trống |
| `PHARMACY_LEGACY_SQL` | Chuỗi kết nối chỉ đọc đến cơ sở dữ liệu SQL cũ. Chỉ dùng khi khởi tạo SQLite mới. Nhập tài khoản có hash PBKDF2, đổi `Cashier` thành `Pharmacist`, đặt mật khẩu Admin gốc theo lần khởi tạo mới |
| `PHARMACY_SMTP_USER`, `PHARMACY_SMTP_PASSWORD`, `PHARMACY_SMTP_HOST` | Gửi email OTP qua SMTP TLS cổng 587. Host mặc định `smtp.gmail.com` |

Khi chuyển từ SQL Server cũ, ứng dụng chỉ có luồng nhập tài khoản. Các bảng sản phẩm cũ thiếu dữ liệu cần cho FEFO, nên lập danh mục và lô tồn đầu kỳ trong ứng dụng mới. Script [SQLQuery1.sql](SQLQuery1.sql) giữ để tham chiếu hoặc truy cập cơ sở dữ liệu trước đây.

### Triển khai qua Internet

Bản trình diễn trong báo cáo sử dụng Windows Server 2022 trên AWS Lightsail tại Sydney, cổng TCP 15000 và TLS 1.2. Nhóm giới hạn IPv4 nguồn tại Lightsail và cấu hình Windows Firewall trên máy chủ. Khi triển khai lại, dùng địa chỉ và chứng chỉ của máy chủ tương ứng. Giữ chứng chỉ PFX, mật khẩu và dữ liệu vận hành ngoài Git.

## Kiểm thử

Sau khi khôi phục NuGet, mở **PowerShell 7** tại thư mục chứa solution và chạy:

```powershell
pwsh -NoProfile -File .\Verification\Run-Smoke.ps1
```

Thêm `-KeepArtifacts` để giữ thư mục kết quả, ảnh chụp giao diện và tệp xuất. [Run-Smoke.ps1](Verification/Run-Smoke.ps1) build solution và chạy [Smoke.cs](Verification/Smoke.cs) trên SQLite tạm, kết nối loopback và tắt TLS. Khi thành công, chương trình in `PASS`.

Bộ kiểm thử bao gồm phân quyền, đơn Rx, giao dịch gửi lại, tồn theo quy cách, kiểm kê, hoàn tiền, hàng trả, chốt ca, hàng đợi, Display và xuất XLSX/PDF. Phép thử Internet trong báo cáo kiểm tra riêng kết nối TCP, bắt tay TLS 1.2 và hai lệnh `SUBSCRIBE`, `QUEUE` trên Lightsail.

## Giới hạn của bản demo

Dự án sử dụng dữ liệu minh họa. Server và SQLite cùng nằm trên một máy. Nhóm chưa đo tải nhiều quầy, độ trễ trung bình hoặc độ sẵn sàng dài hạn. Cảnh báo dị ứng phụ thuộc hồ sơ khách hàng. Bộ quy tắc tương tác mặc định rỗng và cần được dược sĩ kiểm chứng trước khi sử dụng thực tế.

## Nhóm thực hiện

- **Giảng viên hướng dẫn** — ThS. Lê Minh Khánh Hội
- **Trưởng nhóm** — Nguyễn Thanh Phúc
- **Thành viên** — Nguyễn Bách Tùng
