# Bàn giao FluentInk 0.6 RC cho Antigravity

Mở repo hiện tại tại `D:\project_for_mtd\microsoft_app\fluentInk` bằng PowerShell trên Windows. Bản RC được build từ nhánh `feature/fluentink-0.6` với cả file đã sửa và file chưa được Git theo dõi. Dùng đúng working tree này để tiếp tục. Clone chỉ lấy các commit và sẽ thiếu các thay đổi dùng để tạo RC.

Đọc [kiến trúc](ARCHITECTURE.md), [quy trình Store](STORE_RELEASE.md) và [kiểm thử PDF](PDF_TESTING.md) trước khi sửa. Giữ tương thích với `.fink` cũ, giữ mô hình tiếng Việt ngoài MSIX và giữ nhãn beta cho tìm kiếm tiếng Việt.

## Build và đóng gói

Máy build dùng .NET SDK 10.0.404 và Windows SDK có `MakeAppx.exe`.

```powershell
Set-Location 'D:\project_for_mtd\microsoft_app\fluentInk'
git status --short --branch
dotnet restore FluentInk.sln
dotnet build FluentInk.sln -c Release --no-restore
```

Chạy local bằng `dotnet run --project FluentInk.UI -c Release`. Khi kiểm thử giấy phép thật, mở ứng dụng bằng nút **Open** trong Microsoft Store. Bản Dev có tên hiển thị tương tự nhưng dùng danh tính gói `FluentInk.Dev`.

Lệnh đã dùng để tạo gói Store 0.6 RC:

```powershell
./tools/Build-Msix.ps1 -Channel Store `
  -IdentityName 'MTDStudio.FluentInk' `
  -Publisher 'CN=F6CFEAEE-C755-4C7E-BDC5-FD89DA169656' `
  -PublisherDisplayName 'MTD Studio' `
  -Version '0.6.0.0' `
  -Architecture x64

Get-FileHash 'artifacts/msix/MTDStudio.FluentInk_0.6.0.0_x64.msix' -Algorithm SHA256
```

[Build-Msix.ps1](../tools/Build-Msix.ps1) publish Release self-contained vào thư mục mới rồi đóng MSIX. Microsoft ký gói khi phân phối. Giữ gói đã gửi tại `artifacts/msix/MTDStudio.FluentInk_0.6.0.0_x64.msix` để đối chiếu. SHA-256 của gói này là `5D5C0A7C89436F35AD4B1050043B2462DFF0FEF7F5B4FA6764D1C2D02121C1B2`.

## Kiểm thử đã đạt

| Ca kiểm thử | Kết quả |
|---|---|
| Release | Build thành công với 0 lỗi và 0 cảnh báo. |
| Tương thích và thư viện | Mở sổ `.fink` v1.1 đúng góc nhìn đã lưu. Dự án PDF 100 trang mở ở trang 100 với nét cũ. Khôi phục phiên bản thành bản sao mở được. |
| Crash và checkpoint | Kill tiến trình thật. Sổ và dự án PDF phục hồi 5 nét đã checkpoint và bỏ nét thứ 6 chưa checkpoint. Khi bản chính hỏng, mỗi tài liệu phục hồi 2 nét từ bản trước. |
| PDF 100 trang | Render đủ 100 trang. Dự án mở lại với PDF nguồn trùng SHA-256 và nét còn sửa được. Bản xuất giữ nội dung 100 trang gốc, hai trang A4 chèn và mực vector. Tóm tắt giữ thứ tự trang. |
| PIN | Tiến trình mới mở lại sổ và dự án PDF 100 trang. Từ chối PIN sai và dữ liệu mã hóa đã bị sửa. Bản nháp, lịch sử mới và cache PDF của dự án khóa chứa dữ liệu mã hóa. |
| Premium mô phỏng | Đạt các ca cài mới Free, hủy checkout, khôi phục Durable, lỗi dịch vụ và thu hồi quyền. |
| Premium Store 0.5 online | Tài khoản thử đã đổi mã promo. F5 mở trình chiếu trên bản Store 0.5.0.0. |

Các ca dữ liệu trên chạy từ mã nguồn RC cục bộ. Để chạy lại, cài Python với `reportlab`, `pypdf`, `pymupdf` và `Pillow` cho bộ PDF.

```powershell
dotnet run --project tools/VerifyRecovery -c Release
dotnet run --project tools/VerifyRecovery -c Release -- --library

$fixture = Join-Path $env:TEMP 'FluentInk-06RC'
New-Item -ItemType Directory -Force $fixture | Out-Null
python tools/VerifyPdf/verify.py "$fixture/source.pdf" --images
dotnet run --project tools/VerifyPdf -c Release -- "$fixture/source.pdf" "$fixture/exported.pdf"
python tools/VerifyPdf/verify.py "$fixture/source.pdf" "$fixture/exported.pdf" --summary "$fixture/exported.summary.pdf"
dotnet run --project tools/VerifyRecovery -c Release -- --lock "$fixture/source.pdf"
dotnet run --project tools/VerifyStore -c Release
```

## Submission 2 và việc còn lại

Submission 2 gửi gói `0.6.0.0` x64 cho **Private audience**, nhóm **FluentInk Private Beta**. Gói 0.6 đã cài lại thành công từ Microsoft Store Library. Add-on `fluentink-premium` là Durable Forever, Store ID `9NCR2TP9HXR7`. Giữ phát hành riêng trong quá trình nghiệm thu. [FluentInk trong Partner Center](https://partner.microsoft.com/en-us/dashboard/products/9N5DSXXFBNPN/overview)

### Nghiệm thu trên gói Store 0.6

- **PASS — Nâng cấp gói tại chỗ.** Nhật ký Windows AppXDeploymentServer/Operational ngày 11/12/2026 ghi sự kiện 855 lúc 14:10:13 cho `updateList` từ `MTDStudio.FluentInk 0.5.0.0` sang `0.6.0.0`. Sự kiện 400 cùng Activity ID `2204510a-8809-000a-947b-29220988dd01` ghi đăng ký thành công lúc 14:10:14. Gói 0.6 có `SignatureKind = Store`.
- **Chưa xác minh bảo toàn dữ liệu qua lần nâng cấp đó.** Bản sao lưu 0.5 lúc 13:01 chứa checkpoint .fink v1.1 chính và bản trước, cả hai có 0 nét. Bản sao lưu không có thư viện hoặc vị trí đọc trước nâng cấp để so sánh. Ca mở sổ cũ và khôi phục PDF bên dưới xác minh tương thích và phục hồi trên 0.6.
- F5 mở trình chiếu Premium khi online trên bản Store 0.6, với thanh Laser, Spotlight và Mực 3 giây.
- Mở sổ mẫu `legacy.fink`, ứng dụng áp dụng lại chế độ A4 và zoom 200%.
- Mở PDF mẫu, đến trang 100/100 và vẽ một nét thử. Sau khi checkpoint được ghi, dừng đúng tiến trình bản Store. Khi mở lại, chọn **Khôi phục** và xác nhận trang 100 cùng nét thử hiển thị.

- Đã gỡ 0.6 và cài lại từ Microsoft Store Library. Windows xác nhận gói mới là `0.6.0.0`, chữ ký `Store`. Nút **Khôi phục giao dịch** báo **Đã khôi phục Premium**, sau đó F5 mở trình chiếu PDF ở trang 100. Đã sao lưu và đối chiếu SHA-256 của 19 tệp trước khi gỡ tại `%LOCALAPPDATA%\FluentInk-Reinstall-Backup\20261211-175807`.

- **PASS — Premium mở lạnh offline.** Người dùng xác nhận đã tắt Wi-Fi, mở lại đúng bản Store 0.6 và nhấn F5. Chế độ trình chiếu mở được. Kết quả do người dùng kiểm tra trực tiếp, với quyền Durable cấp qua mã khuyến mãi.

### Checklist trước v1

- [ ] **Đối chiếu dữ liệu qua nâng cấp từ 0.5.** Trên máy beta hoặc snapshot còn bản Store 0.5, ghi lại nháp có nét, mục thư viện và vị trí đọc trước khi cập nhật qua Store, rồi so sánh trên 0.6. Máy hiện tại đã lên 0.6 và gói 0.5 trong repo là artifact chưa ký trước khi upload.
- [ ] **Kiểm tra Free và mua thật.** Dùng tài khoản beta chưa có add-on. Xác nhận bản Free vẫn hoạt động, hủy checkout giữ Free, và thanh toán thật có biên nhận mở được Premium. Ca mã promo đã đạt khi cài lại, khôi phục và mở offline. Giao dịch có trả tiền cần kết quả riêng.
- [ ] **Kiểm tra biên giấy phép.** Xác nhận cài mới chưa có quyền vẫn ở Free khi offline. Chạy kiểm thử thu hồi trên tài khoản thử nếu có quyền đã bị thu hồi. Giữ add-on chính ở Forever.
- [ ] **Chốt gói v1.** Lưu snapshot Git của mã nguồn dùng để build, chạy lại Release và hồi quy, xác minh gói và kết quả Windows App Certification Kit, rồi rà listing, ảnh chụp, URL chính sách riêng tư và mô tả Free/Premium.

### Submission 3 công khai

Ngày 11/12/2026, theo yêu cầu của chủ dự án, đã gửi **Submission 3** của ứng dụng với gói Store `0.6.0.0` x64 hiện có. Hồ sơ chọn **Public audience**, cho phép tìm thấy trên Store và kế thừa **All worldwide markets**. Partner Center xác nhận **In certification → Pre-processing** và sẽ bắt đầu phát hành sau khi chứng nhận đạt. Submission 2 là bản đang phục vụ nhóm beta tại thời điểm gửi. Thao tác chỉ áp dụng cho ứng dụng chính, cấu hình add-on Premium được giữ nguyên.

Chủ dự án xác nhận hiện không còn máy cài bản Store 0.5. Giữ kết quả bảo toàn nháp, thư viện và vị trí đọc qua nâng cấp ở mức **chưa xác minh đầy đủ**.
