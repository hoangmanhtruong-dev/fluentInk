# FluentInk · Kiểm thử Microsoft Store và MSIX

## Quyền Premium

Trong **Tệp → Premium / Khôi phục giao dịch**, FluentInk dùng Windows.Services.Store để truy vấn add-on Durable có Product ID `fluentink-premium`. Giá hiển thị lấy từ Store. App yêu cầu giấy phép ứng dụng còn hoạt động và đúng mã add-on xuất hiện trong `StoreAppLicense.AddOnLicenses`. Microsoft dành riêng thuộc tính `StoreLicense.IsActive` của add-on cho tương lai. Khi quyền Durable hết hạn hoặc không còn hợp lệ, Store bỏ mục đó khỏi danh sách. [Microsoft · giấy phép Durable](https://learn.microsoft.com/en-us/uwp/api/windows.services.store.storelicense.isactive?view=winrt-26100)

Sau khi Store báo đã mua hoặc hoàn tất checkout, app đọc lại giấy phép trước khi mở khóa. **Khôi phục giao dịch** chỉ đọc quyền. App đọc quyền lúc khởi động, khi Store báo `OfflineLicensesChanged` và trong luồng mua/khôi phục. Khi offline, Store có thể trả cache của Windows. Nếu Store không trả được kết quả, app giữ quyền đã xác minh trong phiên hiện tại. Nếu Store trả kết quả thiếu giấy phép hợp lệ, app thu lại quyền. FluentInk không lưu cờ Premium riêng qua lần khởi động. [Microsoft · cache và làm mới giấy phép](https://learn.microsoft.com/en-us/uwp/api/windows.services.store.storecontext.getapplicenseasync?view=winrt-26100)

Bản này áp dụng Premium cho F5, giấy OLED, PDF từ 15 trang và chèn trang PDF. Free vẫn có công cụ mực, lưu/mở sổ cục bộ và chú thích/xuất PDF tối đa 14 trang. Các mục thương mại chưa triển khai như thư viện sổ có hạn mức, tìm kiếm toàn văn, lịch sử phiên bản và xuất hàng loạt chưa được đưa vào bảng mua trong app.

## Build MSIX

Cần .NET 10 SDK và Windows SDK có MakeAppx. Gói self-contained chứa runtime desktop. Phiên bản Windows tối thiểu trong manifest là Windows 10 22H2 (19045). Mặc định build x64, có tùy chọn `-Architecture arm64`.

```powershell
$local = ./tools/Build-Msix.ps1
$local.Package
# Developer Mode đã bật
Add-AppxPackage -Register $local.Manifest
```

Danh tính cục bộ `FluentInk.Dev` dành cho thử nghiệm. Có thể ký gói Local bằng `-SigningThumbprint` với chứng chỉ Code Signing trong `CurrentUser\My` có Subject đúng bằng Publisher. Để thử cài trực tiếp gói ký bằng chứng chỉ thử, máy chạy thử cần tin cậy chứng chỉ theo hướng dẫn của Windows. Không đưa khóa ký thử vào repo. [Microsoft · ký MSIX](https://learn.microsoft.com/en-us/windows/msix/package/sign-msix-package-guide)

## Kết quả trên Windows build 26300 x64

| Hạng mục | Kết quả |
|---|---|
| Gói MSIX self-contained 0.4.0.0 | MakeAppx đóng và giải nén thành công. |
| Đăng ký và khởi chạy | Đã đăng ký payload giải nén bằng Developer Mode, xuất hiện trong Start và khởi chạy qua AUMID với danh tính `FluentInk.Dev_0.4.0.0_x64__9k8jx7gszjvz0`. |
| Cài trực tiếp MSIX phát triển | Gói chưa ký có tệp thực thi bị từ chối với `0x80073D2B`. Gói thử có chữ ký được tạo thành công. Windows từ chối cài vì không tin cậy chuỗi chứng chỉ với `0x800B0109`. Chứng chỉ tạm dùng để thử đã được gỡ khỏi profile. |
| Khôi phục trên app đã đăng ký | Đã mở hộp thoại Premium và chạy nút Khôi phục giao dịch. Store trả về trạng thái chưa có quyền, ứng dụng giữ Free. |
| Logic quyền bằng mô phỏng | Đạt ca mở mới Free, hủy giao dịch, lỗi dịch vụ, checkout chưa đồng bộ, xác nhận mua, tránh mua lần hai, tạo lại trạng thái app rồi khôi phục, Store tạm lỗi và Store xác nhận mất quyền. |
| Cache offline, thu hồi hay hết hạn thật | Chưa kiểm chứng. Mô phỏng chỉ thay kết quả Store trả cho lớp quyền. |
| Mua và khôi phục qua Store thật | Chưa kiểm chứng. Bản sideload chỉ xác nhận mở hộp thoại và nhánh chưa có quyền. |

Chạy lại kiểm thử logic bằng `dotnet run --project tools/VerifyStore -c Release`. Bộ mô phỏng là chương trình riêng và nằm ngoài gói phát hành.

## Checklist cài từ Store thật

- [ ] **Chuẩn bị bản thử riêng.** Đối chiếu Package Identity Name, Publisher và Publisher display name với Partner Center. Chọn **Private audience**, thêm đúng tài khoản Store của nhóm thử. Tạo Durable `fluentink-premium` với lifetime **Forever**, giá thử đã được duyệt và vùng bán tương ứng. Dùng tài khoản ngoài nhóm để xác nhận không thể lấy bản thử. [Microsoft · phân phối beta](https://learn.microsoft.com/en-us/windows/apps/publish/beta-testing-and-targeted-distribution) · [Microsoft · thiết lập add-on](https://learn.microsoft.com/en-us/windows/apps/publish/publish-your-app/add-on/enter-app-properties)
- [ ] **Cài mới Free.** Dùng thiết bị thử và tài khoản chưa có add-on. Cài qua listing Store riêng. Mở **Tệp → Premium / Khôi phục giao dịch**, kiểm tra giá và bấm **Khôi phục**. Kỳ vọng giữ Free, F5 hoặc thao tác chèn trang PDF mời nâng cấp. Sổ và xuất PNG vẫn dùng được.
- [ ] **Hủy checkout.** Bấm **Mua một lần**, hủy ở màn hình xác nhận Store, rồi mở lại hộp thoại. Kỳ vọng giữ Free, không ghi nhận giao dịch thành công.
- [ ] **Mua thật.** Xác nhận checkout trên tài khoản thử được phép thanh toán. Kiểm tra giao dịch Store và quyền trong app. Nếu Store chưa đồng bộ, app vẫn ở Free và hướng dẫn khôi phục. Sau khi Store trả quyền, kiểm tra F5, giấy OLED và chèn trang PDF. Mở lại hộp thoại, xác nhận đã kích hoạt và không có checkout lần hai. Mã khuyến mãi hoặc giá Free có thể kiểm tra cấp quyền nhưng ghi riêng với giao dịch trả tiền thật.
- [ ] **Cài lại và khôi phục.** Sao chép tài liệu thử ra ngoài dữ liệu ứng dụng. Gỡ app khỏi thiết bị thử, giữ nguyên tài khoản Store đã mua, rồi cài lại từ listing riêng. Vào **Khôi phục giao dịch** và kiểm tra Premium hoạt động mà không thanh toán lại.
- [ ] **Cache offline đã có quyền.** Trong bản cài Store, mở app online để xác nhận Premium. Đóng hẳn app, ngắt mạng, mở lại và thử F5, rồi bấm **Khôi phục giao dịch**. Ghi riêng trường hợp Store trả cache hợp lệ và trường hợp không đọc được quyền. Lặp với thiết bị cài mới online nhưng chưa có giấy phép đã xác minh. Trường hợp không có quyền hợp lệ phải ở Free.
- [ ] **Thu hồi hoặc hết hạn.** Dùng tài khoản thử có quyền đã bị Store thu hồi qua quy trình phù hợp. Kết nối lại, chạy **Khôi phục giao dịch** rồi thử lại sau khi khởi động. Khi Store xác nhận thiếu add-on, app trở về Free. Ghi riêng việc quyền đã cache còn hiển thị trong lúc offline. Nếu cần ca hết hạn theo thời gian, dùng một add-on có thời hạn trên sản phẩm thử tách biệt hoặc ghi chưa kiểm thử. Giữ add-on FluentInk sản xuất ở **Forever**.
- [ ] **Bằng chứng.** Ghi ngày giờ, bản Windows, phiên bản và danh tính gói lấy từ Store, vùng bán, tài khoản thử đã ẩn danh, kết quả checkout và màn hình trạng thái quyền. Đánh dấu Pass/Fail riêng từng ca. Giữ bản phát hành trong nhóm thử đến khi các ca cần Store thật hoàn tất.

**Trial 7 ngày.** Chưa triển khai. Khi có quyền Partner Center, kiểm tra trực tiếp tùy chọn của Durable để xác định có hỗ trợ hay không trước khi đề xuất thay đổi. [Microsoft · thuộc tính add-on](https://learn.microsoft.com/en-us/windows/apps/publish/publish-your-app/add-on/enter-app-properties)
