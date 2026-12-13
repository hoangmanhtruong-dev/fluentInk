# Kiểm thử PDF 100 trang

Bộ mẫu sinh bằng ReportLab/PyPDF gồm 100 trang có văn bản, đường vector, ảnh JPEG và liên kết. Bốn trang dùng CropBox lệch gốc, với các góc xoay 0°, 90°, 180° và 270°. PDF nguồn có 29.956.743 byte. Windows.Data.Pdf mở trong 176 ms và raster hóa đủ 100 trang tuần tự trong 8,86 giây ở lần đo trên máy phát triển. Ảnh mã hóa lớn nhất là 1.151.541 byte.

Bản xuất có 102 trang. Năm trang gốc được viết và tô sáng. Một trang A4 chèn có mực, trang chèn còn lại hoàn toàn trống. Kiểm tra độc lập bằng PyMuPDF xác nhận:

- Văn bản và từng stream nội dung của cả 100 trang gốc được giữ lại. CropBox, phép xoay, số ảnh và liên kết mẫu giữ nguyên.
- 95 trang gốc không ghi mực cho kết quả raster trùng pixel.
- Sáu trang ghi mực chứa đối tượng path, dạ quang có alpha 0,6 và vị trí nét khớp trên cả trang xoay lẫn trang chèn.
- Windows.Data.Pdf mở lại đủ 102 trang. Poppler render các trang 25, 50 và 51 để kiểm tra bố cục trực quan.

Workspace cũng được kiểm tra khi mở trang đầu, nhảy đến trang 100, quay lại trang đầu với lịch sử hoàn tác còn nguyên, chèn A4 và quay về sổ đang mở. Kiểm tra này gọi các đường xử lý của Workspace trong cửa sổ thử nghiệm. Máy phát triển chưa kiểm tra thao tác bằng bút vật lý.

## FluentInk 0.5

Kiểm thử cửa sổ trên bộ mẫu 100 trang viết ở trang nguồn 1, 50 và 100, thêm bookmark và một trang A4. Thumbnail được render trên các ô hiện ra. Số mục thumbnail đang giữ dưới 30 khi mở danh sách và khi nhảy tới cuối tài liệu. Bộ lọc Bookmark và Trang đã ghi chú cùng hiển thị đúng ba dòng. App ghi dự án nháp trong khi còn mở, ghi thêm nét cuối lúc đóng và tự khôi phục đúng vị trí, nét, bookmark và trang A4 ở tiến trình kế tiếp. Nét đã khôi phục đổi màu được, kèm Undo/Redo.

Bộ kiểm thử file lưu dự án, mở lại, so SHA-256 của PDF nhúng với nguồn, sửa màu nét trên trang đầu rồi lưu lại. Sau khi đọc dự án lần nữa, bộ kiểm thử xuất 102 trang để đối chiếu 100 stream nguồn, văn bản, CropBox, phép xoay, liên kết gốc, các path mực và chính màu nét đã sửa.

## Tái lập

Cần Windows, .NET 10 và Python với reportlab, pypdf, pymupdf và Pillow.

```powershell
$fixture = Join-Path $env:TEMP "FluentInk-Pdf-100"
New-Item -ItemType Directory -Force $fixture | Out-Null
python tools/VerifyPdf/verify.py "$fixture/source.pdf" --images
dotnet run --project tools/VerifyPdf -c Release -- "$fixture/source.pdf" "$fixture/exported.pdf"
python tools/VerifyPdf/verify.py "$fixture/source.pdf" "$fixture/exported.pdf" --summary "$fixture/exported.summary.pdf"
dotnet run --project tools/VerifyRecovery -c Release -- --writing
```

Trong bản 0.6, bộ kiểm thử tóm tắt đối chiếu nhãn và mục lục theo trang dự án **1, 25, 50, 51, 76, 102**.
Trang 51 là trang A4 đã chèn có mực. Cả sáu vùng dạ quang giữ alpha 0,6, sáu nét bút giữ dạng vector. Từng vùng
ảnh từ PDF nguồn, kể cả các trang có CropBox lệch và xoay, được kiểm tra bằng dấu màu đặt trong bộ mẫu.

### Kiểm thử lớp

```powershell
dotnet run --project tools/VerifyRecovery -c Release -- --layers "$fixture/source.pdf" "$fixture/layer-test"
python tools/VerifyPdf/verify.py "$fixture/source.pdf" "$fixture/layer-test/documents/visible-layers.pdf" --layers
```

Dự án 100 trang giữ nguyên PDF nguồn, tên lớp, lớp đang viết và nét ở lớp ẩn sau khi đóng rồi mở lại. Bản xuất
giữ các stream nội dung gốc của 100 trang và chỉ có nét lớp đang hiện ở trang 1 và 100. Bản tóm tắt cũng chỉ
có hai trang nguồn này.
