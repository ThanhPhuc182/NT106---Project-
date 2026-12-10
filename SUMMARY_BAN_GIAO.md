# Tổng kết dự án nhà thuốc và bàn giao thanh toán

Solution WinForms đã có bốn project và các luồng chính cho quản lý, thu ngân, thủ kho và màn hình khách. Client và Display gửi lệnh TCP đến Server. Server quản lý phiên, xử lý nghiệp vụ và đọc ghi SQLite.

**Trạng thái thanh toán hiện tại.** POS vẫn cho lập giỏ, tính tiền, áp voucher, kiểm tra dị ứng và gửi đơn Rx. Nút **Thanh toán (chưa tích hợp)** đang tắt. Server từ chối lệnh `SALE`. Màn hình khách hiển thị dòng hàng và tổng tiền. Hóa đơn đã lưu tiếp tục dùng được cho lịch sử, báo cáo và chốt ca.

## Cấu trúc Solution

| Project | Thư mục | Trách nhiệm |
| --- | --- | --- |
| `Pharmacy.Shared` | `SharedModels` | DTO, mã lệnh, gói tin JSON, khung TCP và SocketClient dùng chung |
| `Pharmacy.Server` | `PharmacyServer` | Server Monitor, phiên TCP, phân quyền, nghiệp vụ, SQLite và Server Push |
| `Pharmacy.Client` | `DoAn` | Đăng nhập và WinForms theo vai trò `Admin`, `Pharmacist`, `Warehouse` |
| `Pharmacy.Display` | `PharmacyDisplay` | Màn hình chỉ xem với hai chế độ gọi số và giỏ hàng theo quầy |

## Các phân hệ đã triển khai

| Phân hệ | Phạm vi hiện có |
| --- | --- |
| 1. Xác thực và phiên | Đăng nhập, đăng xuất, đăng ký chờ kích hoạt, phân quyền tại Server, chặn đăng nhập trùng, ngắt máy trạm và luồng OTP cần cấu hình SMTP |
| 2. Server Monitor | Bật hoặc dừng Server, chọn cổng, xem IP và vai trò của máy trạm, xem log gói tin vào và ra |
| 3. Audit Log | Ghi người thực hiện, IP, thao tác và đối tượng tại Server. Quản lý xem nhật ký ở chế độ chỉ đọc |
| 4. POS và hóa đơn | Tìm thuốc theo tên, hoạt chất hoặc mã vạch, lập giỏ theo Hộp/Vỉ/Viên, tính giá ở Server, xem và xuất hóa đơn đã lưu. Hóa đơn mới chờ nối thanh toán |
| 5. CRM và dị ứng | Hồ sơ theo SĐT, điểm thành viên, lịch sử mua qua các quầy và cảnh báo dị ứng trong giỏ |
| 6. Đơn thuốc Rx | Gửi và xem ảnh, duyệt từ xa, ràng buộc duyệt theo giỏ và khách. Kiểm tra cặp hoạt chất theo bộ quy tắc có nguồn do quản lý nhập |
| 7. Khuyến mãi | Bật hoặc tắt voucher, giới hạn lượt, ưu đãi theo điểm thành viên và theo lô cận hạn |
| 8. Hàng đợi | Cấp số, chuyển trạng thái chờ soạn, đang soạn, mời nhận và hoàn tất. Display nhận cập nhật qua TCP |
| 9. Danh mục và kho FEFO | Thuốc, số lô, hạn dùng, quy đổi và theo dõi đơn vị. Đã có logic phân lô FEFO cho bước ghi hóa đơn |
| 10. NCC và phiếu kho | Danh mục NCC, phiếu nhập, trả, hủy, kiểm kê, tách lẻ và yêu cầu tiếp thuốc. Quy trình duyệt thực hiện qua Server |
| 11. Ca làm việc | Mở ca theo quầy, ghi quỹ đầu ca, chốt tiền thực tế và chênh lệch. Có thể xem lại ca gần nhất |
| 12. Cảnh báo Server Push | Timer 30 giây quét tồn dưới định mức, lô cận hạn và hết hạn. Quản lý và thủ kho nhận thông báo |
| 13. Chat và truyền tệp | Tin nhắn theo người, vai trò hoặc toàn bộ nhân viên. Ảnh và PDF tối đa 5 MB truyền qua khung nhị phân |
| 14. Báo cáo | Doanh thu ngày/tháng, top thuốc, lịch sử hóa đơn, biểu đồ và xuất Excel/PDF từ dữ liệu đã lưu |

## Điểm cần nối để làm thanh toán

### 1. Client POS

Trong `Pos()`, thay nút chờ tích hợp bằng luồng thanh toán do thành viên phụ trách xây dựng. Dùng `CartPayload()` để lấy giỏ và gọi `QUOTE` để đọc `Total` và `Findings`. Các trường giỏ hiện có là `Items` với `Product`, `Unit`, `Quantity`, cùng `Customer`, `Voucher` và `RxId`. Mã đơn vị là `Hop`, `Vi` và `Vien`. [DashboardPos.cs, dòng 19](DoAn/GUI/DashboardPos.cs#L19), [nút tích hợp, dòng 109](DoAn/GUI/DashboardPos.cs#L109)

Tạo `Id` bằng `Guid.NewGuid().ToString("N")` cho mỗi lần chốt giỏ mới. Giữ cùng ID khi gửi lại yêu cầu của giao dịch đó. Sau phản hồi thành công kèm mã hóa đơn, làm mới dữ liệu và xóa giỏ đã chốt. Khi kết quả còn đang chờ hoặc chưa rõ sau mất kết nối, giữ giỏ và ID để tiếp tục tra trạng thái.

### 2. Server và ghi hóa đơn

Nối tại nhánh `case CommandType.SALE` trong `Write()`. Nhánh này đã kiểm tra vai trò `Pharmacist` và đang trả lỗi **Chức năng thanh toán chưa được tích hợp**. Nếu cần thêm lệnh riêng để khởi tạo hoặc tra trạng thái, khai báo chúng trong `CommandType` của project Shared và định tuyến ở Server. [PharmacyService.cs, dòng 222](PharmacyServer/BLL/PharmacyService.cs#L222), [Packet.cs, dòng 6](SharedModels/Packet.cs#L6)

Khi Server đã xác nhận khoản thu cho đúng giao dịch, gọi `FinalizeSale(session, data, confirmedTotal, recordedMethod)`. `confirmedTotal` là số tiền đã xác nhận ở Server. `recordedMethod` là phương thức đã đối soát để ghi sổ. Tổng tiền tính bằng VND nguyên. Mã `Cash` hiện được dùng để cộng doanh thu tiền mặt vào quỹ dự kiến của ca. [Sales.cs, dòng 123](PharmacyServer/BLL/Sales.cs#L123), [tính quỹ ca, dòng 182](PharmacyServer/BLL/Sales.cs#L182)

Giữ bước ghi hóa đơn trong giao dịch SQLite của `Execute()`. `FinalizeSale` kiểm tra ca, tính lại giỏ, so số tiền, phân lô FEFO, trừ tồn, cập nhật voucher và điểm, đánh dấu Rx đã dùng và lưu hóa đơn. Khi cùng thu ngân gửi lại ID đã lưu, hàm trả hóa đơn cũ. Đặt phần chờ ngân hàng hoặc dịch vụ thanh toán ngoài khóa SQLite. Nếu khoản thu đã được xác nhận nhưng bước ghi hóa đơn thất bại vì giá hay tồn thay đổi, phần tích hợp cần giữ trạng thái giao dịch để đối soát và xử lý khoản tiền đã nhận. [PharmacyService.cs, dòng 103](PharmacyServer/BLL/PharmacyService.cs#L103)

Khi `SALE` trả thành công, `PublishAsync()` đã có nhánh làm mới hóa đơn, tồn kho và giỏ của quầy trên Display. Khâu chống thu tiền lặp hoặc nhận thông báo lặp từ dịch vụ thanh toán thuộc phần tích hợp. `ApplyVoid()` hiện xử lý hủy hóa đơn và hoàn tồn trong hệ thống. Nếu phạm vi thanh toán gồm hoàn tiền, nối quy trình hoàn tiền và đối soát với bước duyệt hủy. [ServerEngine.cs, dòng 255](PharmacyServer/ServerEngine.cs#L255), [Sales.cs, dòng 271](PharmacyServer/BLL/Sales.cs#L271)

### 3. Display nếu cần hiện QR hoặc trạng thái

`DISPLAY_GET` lấy dữ liệu theo quầy ghép cặp. `DisplayCart()` hiện trả `Lines` và `Total`. Nếu luồng mới cần hiển thị QR hoặc trạng thái, bổ sung dữ liệu hiển thị ở Server và dựng giao diện trong `Render()` của Display. Display tiếp tục là thiết bị chỉ xem. [ServerEngine.cs, dòng 201](PharmacyServer/ServerEngine.cs#L201), [Workflows.cs, dòng 134](PharmacyServer/BLL/Workflows.cs#L134), [DisplayForm.cs, dòng 181](PharmacyDisplay/DisplayForm.cs#L181)

## Chạy và kiểm tra khi bàn giao

- Mở [QuanLyHieuThuoc.slnx](QuanLyHieuThuoc.slnx) bằng Visual Studio với workload .NET desktop development và .NET Framework 4.7.2 Developer Pack. Chạy Server và Client, bật Server trên cổng `15000`, đăng nhập rồi tạo tài khoản cho từng vai trò. [Hướng dẫn chạy](README.md#chạy-lần-đầu)
- Debug và Release đã build thành công. Kiểm thử hiện hành chạy qua TCP và kiểm tra giỏ, Display, lịch sử hóa đơn, Excel/PDF, cùng việc `SALE` bị từ chối mà tồn kho và lượt voucher giữ nguyên. [Run-Smoke.ps1](Verification/Run-Smoke.ps1)
- Sau khi tích hợp, cập nhật ca kiểm thử `SALE` để kiểm tra thanh toán thành công, từ chối hoặc chờ, gửi lại cùng ID, hai quầy tranh tồn hoặc voucher cuối, giá đổi sau báo giá, cập nhật quỹ ca và đồng bộ Display nếu có. [Smoke.cs, dòng 141](Verification/Smoke.cs#L141)
