# FluentInk · kiến trúc đồ họa

## Phạm vi bản đầu

Chạy bằng .NET 10, WPF quản lý cửa sổ desktop. Bên trong HWND con, một XAML Island của Windows chứa InkCanvas gốc, lớp ảnh Direct2D và thanh công cụ. Cách bố trí này cho phép Windows Ink nhận gói bút trực tiếp và các nút nằm trên cùng bề mặt XAML. Máy cần Windows 10 phiên bản 2004 trở lên hoặc Windows 11. UI quản lý nhập liệu và camera. InkEngine sở hữu nét, lịch sử và renderer. Core chứa chỉ mục không gian dùng chung. PdfEngine là ranh giới dành cho giai đoạn 3.

## Từ đầu bút đến màn hình

**Chạy thử.** Từ thư mục chứa FluentInk.sln, dùng `dotnet run --project FluentInk.UI -c Release` với .NET 10 SDK. Viết bằng bút hoặc kéo chuột trái. Lăn bánh xe để zoom tại con trỏ, giữ chuột phải và kéo để di chuyển. Với cảm ứng, kéo một ngón để pan, chụm hai ngón để zoom. Tẩy xóa cả nét; một lần hoàn tác phục hồi các nét bị xóa trong cùng lượt kéo. Ctrl+Shift+D mở HUD benchmark. App tự lưu bản nháp khi đóng cửa sổ.

1. Windows chuyển bút và chuột đến Windows.UI.Input.Inking.InkPresenter. Presenter dựng wet ink trên đường nhập liệu riêng của hệ điều hành. UI chỉ cập nhật thuộc tính khi đổi bút. Bút bi giữ lực nhấn, dạ quang dùng ngòi rộng. Touch dành cho điều hướng để lòng bàn tay không tạo nét.
2. Ở cuối nét, InkSynchronizer.BeginDry chuyển lô InkStroke sang ứng dụng. Giữ nguyên điểm áp lực và đường cong của Windows Ink. Gốc tọa độ nét giữ nguyên trong lúc camera tự cuộn. Đưa hình học về tọa độ tài liệu, thêm ID tăng dần và bounds vào R-tree.
3. Vẽ tile bẩn bằng IInkD2DRenderer lên SurfaceImageSource của XAML. ID xác định thứ tự trong cùng lớp, dạ quang được vẽ trước bút bi. Kết thúc custom drying sau khi lớp khô được gửi cho compositor. Không đọc pixel ngược về CPU trên đường vẽ thông thường. Hệ điều hành quản lý surface wet, ứng dụng không tự sở hữu swap chain đó.
4. Undo lưu một lệnh cho mỗi lần viết hoặc mỗi lần kéo tẩy. Khôi phục cùng ID để giữ thứ tự lớp. Tẩy truy vấn bounds của đường kéo rồi kiểm tra giao hình học để tránh xóa nét có hộp bao rỗng lớn.

## Thước và tẩy

Bật **Thước ảo** trên thanh công cụ. Kéo thân thước để dời vị trí. Xoay bằng bánh xe chuột, kéo đầu thước hoặc đặt hai ngón tay lên thước rồi xoay. Bắt đầu nét gần một mép để khóa vào mép đó đến khi nhấc bút. Mẫu bút giữ lực nhấn khi chuyển từ tọa độ màn hình sang tọa độ trang. Viết ngoài thước tiếp tục dùng pipeline Windows Ink.

**Tẩy cả nét** dùng kiểm tra giao nét của Windows Ink. **Tẩy theo đoạn** truy vấn R-tree ở vùng con tẩy quét qua, cắt đường đi nối các mẫu của nét và nội suy lực nhấn, độ nghiêng và thời gian tại điểm cắt. Các mảnh giữ thứ tự vẽ của nét gốc. Cả hai chế độ gộp các thay đổi từ lúc nhấn đến lúc nhả thành một bước Undo/Redo.

Kiểm thử cửa sổ chạy cùng các ca trên canvas và PDF nguồn 100 trang. Mô phỏng kéo đầu thước, xoay hai điểm chạm, viết bám mép và hai chế độ tẩy. Một lượt tẩy đoạn cắt hai nét tại bốn chỗ, tạo sáu mảnh. Một lần Undo khôi phục hai nét gốc và một lần Redo áp lại cả bốn vết cắt.

## Nhận dạng chữ viết tay

Dùng **Lasso** khoanh nét trên canvas hoặc trên trang PDF, chọn **Nhận dạng chữ viết tay** rồi chọn ngôn ngữ. Có thể sửa văn bản trong hộp thoại trước khi bấm **Sao chép**. Nét gốc được giữ nguyên.

Tiếng Anh dùng bộ nhận dạng Windows Ink đã cài trên máy. Tiếng Việt dùng [VietOCR Vietnamese Handwriting](https://huggingface.co/vudang449/vietocr-vietnamese-handwriting) qua ONNX Runtime. Chạy `./tools/Install-VietnameseHandwriting.ps1` một lần để tải khoảng 74 MiB vào `%LOCALAPPDATA%\FluentInk\Models\vi` và xác minh SHA-256. Mô hình không đi kèm MSIX. Cả hai bộ nhận dạng xử lý nét đã chọn ngay trên máy và chạy được khi không có mạng sau khi cài các thành phần cần thiết.

Để chạy lại bộ kiểm thử, dùng Python có Pillow và NumPy cùng các phông Segoe Print và Segoe Script của Windows. Từ thư mục chứa solution, chạy:

```powershell
$fixture = Join-Path $env:TEMP 'FluentInk-handwriting.json'
python tools/VerifyHandwriting/make-fixtures.py $fixture
dotnet run --project tools/VerifyHandwriting -c Release -- $fixture
```

Bộ kiểm thử dùng nét tổng hợp. Ca tiếng Việt hai dòng cho phép sai một ký tự có dấu. Các ca còn lại so khớp ký tự và dấu, bỏ qua phân biệt hoa thường.

Nhấn **Ctrl+F** hoặc nút kính lúp, chọn ngôn ngữ của nét rồi nhập từ hoặc cụm từ. FluentInk dò toàn bộ canvas của sổ đang mở hoặc các trang có mực của PDF đang mở, kể cả ngoài vùng nhìn. Kết quả khớp dấu đứng trước. Những từ tiếng Việt chỉ khớp khi bỏ dấu được gắn nhãn **Có thể sai dấu**. Bấm kết quả để mở trang PDF hoặc đưa vùng canvas tương ứng vào giữa màn hình. Khung vàng đánh dấu cụm nét chứa kết quả. Nhấn **Esc** để bỏ khung.

Tìm kiếm tiếng Việt mang nhãn beta trong hộp thoại. Chỉ mục được tạo khi tìm lần đầu và giữ trong RAM theo ngôn ngữ và phiên bản nét của từng trang. Sau khi sửa nét, lần tìm tiếp theo nhận dạng lại phần đã đổi theo trang. FluentInk tìm trong nét mực do ứng dụng quản lý, gồm cả nét lưu trong dự án PDF `.fink`.

Kiểm thử với chữ viết tay thật dùng sáu ảnh dòng từ [HANDS-VNOnDB](https://tc11.cvc.uab.es/datasets/HANDS-VNOnDB_1/) và ba mẫu bút đã ghi từ [MyScript iinkJS](https://github.com/MyScript/iinkJS/tree/5e55c677617f56edde2877cf4c31231cf970c790/test/lib/inks). Nét tiếng Việt được dựng lại từ ảnh nên không có thứ tự bút gốc. Mẫu tiếng Anh giữ tọa độ và thứ tự nét ghi được. Các mẫu chỉ phục vụ đánh giá và nằm ngoài gói cài đặt. Công cụ chuẩn bị mẫu cần mạng một lần. Lượt nhận dạng chạy cục bộ.

```powershell
$realFixture = Join-Path $env:TEMP 'FluentInk-real-handwriting.json'
python tools/VerifyHandwriting/make-real-fixtures.py $realFixture
dotnet run --project tools/VerifyHandwriting -c Release -- --real $realFixture
```

## R-tree, camera và bộ nhớ GPU

Mỗi lá chứa (minX, minY, maxX, maxY, strokeId) theo DIP của tài liệu, bao gồm bề dày ngòi. Nút cha chứa hợp các hộp con. Khi thêm, chọn nhánh cần mở rộng ít, tách nút tràn. Khi xóa, loại lá và thu gọn bounds. Truy vấn bỏ nguyên nhánh nằm ngoài tile. Chi phí điển hình O(log N + k), có thể thành O(N) khi mọi nét chồng lên nhau. Với 50.000 nét, số nét nhìn thấy và số tile bẩn quyết định thời gian khung hình.

Camera có phép biến đổi màn hình = thế giới × zoom + offset. Zoom tại con trỏ giữ nguyên điểm thế giới ngay bên dưới. Tile được định danh bằng (bậc zoom, cột, hàng), dùng floor cho tọa độ âm. Mỗi bậc gấp đôi mật độ texel. Tái dùng tile khi pan và khi zoom trong cùng bậc. Khi sửa nét, vô hiệu hóa tile giao bounds ở các bậc đã cache. Giới hạn cache bằng ngân sách tile và chỉ gắn ảnh trong viewport vào cây visual. Tách chi phí dựng tile lạnh khỏi FPS pan trên cache nóng khi đo.

## Định dạng .fink v1.1

File ZIP chứa một không gian mực với tọa độ có dấu theo DIP (1/96 inch). Chế độ A4 giới hạn vùng nhìn và nhập liệu vào khung 210 × 297 mm. Chuyển về Vô tận để thấy lại nét ngoài A4.

| Entry | Mã hóa và kiểm tra |
|---|---|
| manifest.json | FormatMajor, FormatMinor, Unit, đường dẫn Ink, StrokeCount và View chứa mẫu giấy, chế độ A4, zoom và offset. |
| pages/0001.ink | Magic FINK, phiên bản codec u16 LE, số nét varint và các nét theo thứ tự vẽ, nén DEFLATE. Mỗi nét ghi ARGB, kích thước và cờ ngòi, ma trận ngòi và ma trận nét, cờ mẫu mở rộng và số điểm. |
| Điểm | Tọa độ x/y là delta ZigZag-varint từ gốc ở độ phân giải 1/64 DIP. Lực nhấn u16 LE. Khi có mẫu mở rộng, ghi hai góc nghiêng i16 theo 1/100 độ và delta timestamp varint. |

Khi mở, codec kiểm tra định dạng, số mẫu và tràn số trước khi thay nội dung đang mở. R-tree dựng lại từ nét. Khi lưu, app ghi file tạm cùng thư mục, flush rồi thay file đích. Có thể dùng Ctrl+S để ghi file chính và Ctrl+O để mở. Kết quả đo RAM và dung lượng có trong [báo cáo hiệu năng](PERFORMANCE.md).

### Checkpoint cục bộ

Sổ và dự án PDF cùng ghi checkpoint khi nghỉ khoảng một giây, đạt 32 thay đổi nét hoặc đã qua khoảng năm giây kể từ lần sửa đầu tiên chưa lưu. Việc chụp trạng thái đợi lượt bút hoặc tẩy kết thúc. UI chụp tham chiếu nét. Sắp thứ tự, nén, flush và thay file chạy ở luồng nền. Mỗi lần thay giữ một thế hệ trước ở tệp `.previous`. Các tệp checkpoint tiếp tục dùng định dạng `.fink` đang có.

Sau một lần đóng bất thường, FluentInk hỏi có khôi phục checkpoint gần nhất hay không. **Hủy** giữ nháp để lần sau. Khi bản chính lỗi, FluentInk thử thế hệ trước và thông báo. Chạy `dotnet run --project tools/VerifyRecovery -c Release` để kiểm thử kill tiến trình và khôi phục trên sổ lẫn PDF.

## PDF, trang giấy và dạy học

Giai đoạn 2 đã có A4, lasso, hold-to-snap, auto-scroll và lưu file. Letter và slide cần thêm chế độ trang.

- **Mở và điều hướng PDF.** Ctrl+O mở PDF từ FileStream chỉ đọc. Windows.Data.Pdf render trang đang xem vào một ảnh với trần 2,4 triệu pixel và cạnh tối đa 2.048 pixel. Trang native và stream ảnh được giải phóng ngay sau khi nhận kết quả. Khi chuyển trang, ảnh mới thay ảnh cũ. Có thể nhập số trang hoặc dùng Page Up / Page Down.
- **Viết và chèn trang.** Mỗi trang có InkDocument và lịch sử hoàn tác riêng. Nút cộng ở thanh điều hướng chèn một trang A4 ngay sau trang hiện tại. Đóng PDF trong menu Tệp trở lại sổ đang mở. Khi có thay đổi PDF chưa xuất, app hỏi trước khi đóng.
- **Dự án PDF.** Ctrl+S lưu dự án `.fink` chỉnh sửa được. Container ZIP dùng `pdf-project.json` phiên bản 1 để lưu PDF gốc tại `assets/source.pdf`, trang hiện tại, thứ tự trang, kích thước DIP và bookmark. Trang có mực dùng cùng codec vector với sổ. PDF gốc được stream khi lưu và giải nén ra file tạm khi mở. Phần xem PDF vẫn chỉ render từng trang cần dùng. File sổ `.fink` cũ giữ định dạng riêng.
- **Nháp và điều hướng.** PDF dùng cơ chế checkpoint và phục hồi chung với sổ. Thanh trang dùng danh sách ảo hóa. Thumbnail cạnh dài tối đa 144 px tải khi ô hiện ra và được bỏ khi ô tái sử dụng. Bookmark và bộ lọc trang đã ghi chú hoạt động với cả trang PDF và A4 chèn.
- **Xuất PDF.** Tệp → Xuất PDF ghi một bản sao bằng PDFsharp. Các stream nội dung gốc được giữ lại và bọc bằng cặp lưu/khôi phục trạng thái đồ họa trên trang có mực. Các đường viền nét bút dựng từ đoạn Bézier và lực nhấn được ghi thành path PDF. Bảng màu và alpha của dạ quang nằm trong ExtGState. Phép đổi DIP sang tọa độ PDF dùng CropBox hiệu dụng và góc xoay trang. Nét xuất trở thành nội dung vector của trang. Dùng dự án `.fink` để sửa lại nét.

PDF đã chỉnh sửa được ghi ra bản sao riêng. Bản xuất là tài liệu được ghi lại nên chữ ký số của nguồn không được bảo toàn trên bản sao. [Báo cáo kiểm thử PDF](PDF_TESTING.md)

**PNG.** Tệp → Xuất PNG ghi trang A4/PDF hiện tại, vùng canvas đang xem hoặc vùng chọn Lasso. Chọn nền trắng hoặc trong suốt. Direct2D dùng cùng đường vẽ nét và dạ quang như tile hiển thị. Trên PDF, bitmap trang gốc được vẽ trước nét. Giấy kẻ/chấm và các lớp điều khiển không đưa vào PNG. Tùy chọn chuẩn dùng 1 pixel trên 1 DIP, có trần kích thước cho vùng lớn.

### Trình chiếu

F5 mở toàn màn hình trên màn hình hiện tại cho cả canvas và PDF. F5 lần nữa hoặc Esc khôi phục cửa sổ và chỉnh sửa. Phím 1 chọn laser, 2 chọn spotlight, 3 chọn mực tạm. Giữ và kéo để viết, mực nhạt dần trong ba giây tính từ lúc nhả bút hoặc chuột. Với PDF, dùng phím mũi tên trái/phải, Page Up/Page Down hoặc nút trang trên màn hình.

Laser và spotlight theo tọa độ màn hình. Mực tạm theo tọa độ tài liệu để đi cùng nội dung khi pan hoặc zoom. Đồng hồ monotonic quyết định thời hạn của từng nét. Lớp trình chiếu có cây visual và vòng đời riêng, nên nét tạm không tham gia lịch sử chỉnh sửa, file sổ hoặc xuất PDF. Đổi trang hay thoát trình chiếu thu hồi các hiệu ứng còn lại.

### Khung 16:9 trên canvas

Trong chế độ **Vô tận**, mở **Khung 16:9** rồi bấm **+** để lấy một vùng 16:9 từ phần đang xem. Danh sách cho phép đổi tên, đi đến khung, đổi thứ tự và bỏ khung. Bỏ khung giữ nguyên nét trên canvas. Ctrl+S lưu tên, tọa độ và thứ tự khung cùng nét trong `.fink`. Sổ cũ mở với danh sách khung rỗng.

F5 với Premium bắt đầu từ khung đang chọn. Phím mũi tên hoặc Page Up / Page Down chuyển khung. Esc trả về góc nhìn chỉnh sửa. Mỗi khung giới hạn lớp mực và mực tạm theo vùng đang trình chiếu.

Xuất một khung hoặc toàn bộ theo thứ tự thành PDF. Mỗi khung tạo một trang vector 720 × 405 pt, có bookmark theo tên khung. Nét vượt mép được cắt theo biên xuất. PDF dùng nền trơn sáng hoặc OLED, còn mẫu giấy kẻ và chấm xuất hiện trên canvas.

Kiểm thử đã đặt hai khung ở hai vùng tọa độ, đổi tên, đổi thứ tự, mở lại `.fink`, chuyển khung trong F5 và kiểm tra khôi phục góc nhìn khi thoát. File xuất một khung và toàn bộ được kiểm tra bằng PyMuPDF và Poppler cho kích thước trang, bookmark, vector và biên crop.

Kiểm thử trên canvas và PDF mẫu 100 trang xác nhận cửa sổ phủ toàn bộ màn hình, laser xuất hiện màu đỏ, vùng sáng trong spotlight giữ nguyên màu, nét mờ dần và được thu hồi sau ba giây. Kiểm tra thêm khôi phục cửa sổ thường hoặc phóng to, chuyển trang PDF khi trình chiếu và nội dung mực gốc sau khi thoát. Kiểm thử dùng thông điệp bàn phím Windows và dữ liệu nét mô phỏng trong cửa sổ ứng dụng.

## Đo nghiệm thu trên thiết bị

| Mục tiêu | Cách đo lặp lại |
|---|---|
| Wet ink <10 ms | Surface Pen và Wacom, màn hình 120/240 Hz. Quay tốc độ cao, đo tip-to-photon ở giữa màn hình qua 100 nét, báo p50/p95 cùng tần số lấy mẫu và sai số. ETW dùng đối chiếu thời gian CPU/GPU. |
| 60–120 FPS | Replay cùng camera 30 giây qua 10k và 50k+ nét phân tán rồi chồng lấn. Ghi p95/p99 frame time, cache hit và số nét/tile. Ngân sách 16,67 ms ở 60 Hz, 8,33 ms ở 120 Hz. |
| Sổ trắng <95 MiB Private Working Set, PDF 100 trang <180 MB | Release x64, khởi động lạnh 5 lần. Ghi working set, private working set, private bytes và GPU memory riêng. Với PDF cuộn hết 100 trang rồi đo lúc nghỉ và đỉnh khi cuộn. |
| 10 trang <500 KB | Cố định bộ 10 trang viết dày, công bố số nét và điểm, không gồm asset. So byte trên đĩa, thời gian đọc/ghi và sai số hình học sau round-trip. |

Các ngưỡng là điều kiện nghiệm thu trên phần cứng, chưa phải kết quả benchmark.

Kết quả đo và các bước chạy lại có trong [báo cáo hiệu năng](PERFORMANCE.md).

## Nguồn thiết kế

- Quyền sở hữu wet/dry và thời điểm đồng bộ dựa trên [Windows Ink](https://learn.microsoft.com/en-us/windows/uwp/ui-input/pen-and-stylus-interactions).
- Tách tài nguyên thiết bị khỏi nội dung tài liệu theo cách tiếp cận của [Win2D](https://github.com/microsoft/Win2D) và [Win2D-Samples](https://github.com/microsoft/Win2D-Samples).
- Dùng tình huống bảng lớp học của [Ink Canvas](https://github.com/WXRIW/Ink-Canvas) làm ca kiểm thử chuyển bút/chạm khi trình chiếu.
- Tham khảo tổ chức tài liệu và nét có lực nhấn từ [Rnote](https://github.com/flxzt/rnote), mô hình lưu nội dung vector cho bảng vô tận từ [Lorien](https://github.com/mbrlabs/Lorien). Schema trên là đề xuất riêng của FluentInk.

