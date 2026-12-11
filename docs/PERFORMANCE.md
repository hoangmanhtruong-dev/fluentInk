# FluentInk · kiểm tra RAM và giai đoạn 2

## Bảng trắng trên Windows x64

Bản Release .NET 10.0.404, cửa sổ 1060 × 720 DIP, DPI 125%. Mỗi cấu hình mở ba tiến trình mới với thư mục nháp rỗng. Đợi tiến trình nhận được input, đợi thêm 5 giây rồi đọc WorkingSetPrivate và WorkingSet của cùng PID từ Win32_PerfRawData_PerfProc_Process. Không ép GC hoặc trim working set. Đây là khởi động tiến trình mới trong cùng phiên Windows, cache hệ điều hành có thể còn nóng.

| Bản | Private WS qua 3 lần (MiB) | Trung vị private | Total WS qua 3 lần (MiB) | Trung vị total |
|---|---|---:|---|---:|
| MVP trước thay đổi | 72,7 / 72,6 / 72,5 | 72,6 | 186,0 / 185,9 / 185,8 | 185,9 |
| Chỉ đổi cache, vòng đời tile và cấu hình GC | 73,1 / 72,2 / 72,4 | 72,4 | 190,4 / 186,5 / 185,6 | 186,5 |
| Bản đầy đủ, giấy chấm mặc định, HUD đóng | 76,3 / 76,1 / 75,7 | **76,1** | 196,2 / 193,4 / 193,0 | **193,4** |

Mốc 189–192 MiB của lần kickoff là total working set. Ở lần đối chứng, phần chênh giữa total và private là 113,3 MiB. Trong một snapshot riêng của bản đầy đủ, đối chiếu địa chỉ từng trang resident với dải địa chỉ module cho thấy 16,1 MiB thuộc các image .NET/BCL, 14,7 MiB thuộc WPF/Desktop, 18,0 MiB thuộc nhóm XAML/Ink/đồ họa, 55,9 MiB thuộc các image khác và 91,5 MiB nằm ngoài image đã phân loại. Nhóm cuối gồm heap và các mapping khác; công cụ này không tách được chi phí riêng của compositor hoặc driver. Các nhóm image gồm cả trang riêng lẫn trang có thể chia sẻ.

Bản cũ đã trì hoãn tạo Direct2D device đến tile mực đầu tiên. Khi bảng trắng, chi phí chính đến từ việc mở cả host WPF, XAML Island, Windows Ink và các thư viện desktop. Workstation GC hiện được khai báo rõ trong csproj. Chênh 0,2 MiB giữa hai lần đo cache nằm trong dao động khởi động. Bản đầy đủ tăng 3,5 MiB private so với đối chứng và còn dư 18,9 MiB so với ngưỡng 95 MiB.

## Ngân sách tile

Tile mực 256 × 256 BGRA8 có 256 KiB texel. R-tree được hỏi trước khi tạo texture. Vùng rỗng giữ 0 mục trong cache. Trần toàn cache là 64 tile, tương đương 16 MiB texel cùng metadata có số lượng giới hạn. Chi phí driver, atlas, frame đang xử lý, surface wet ink và bộ nhớ vector nằm ngoài ngân sách texel này. Khi viewport quá lớn, renderer chọn bậc LOD thô hơn để vẫn phủ hết màn hình. LRU giữ tối đa một vành tile ngoài viewport. Đổi bậc zoom loại tile cũ; khi thu nhỏ cửa sổ, tile ngoài vành bị tháo khỏi visual, bỏ Image.Source và giải phóng surface interop. Mẫu giấy dùng một bề mặt Composition lặp độc lập với cache mực.

## Đo trên 50.000 nét

Trong cửa sổ kiểm thử WPF/XAML ngoài màn hình 600 × 450 DIP, nút benchmark thêm 50.000 InkStroke (4 điểm/nét) vào tài liệu đang có 1 nét. Một lượt mất 4,44 giây để tạo nét và thêm vào R-tree. Camera thay đổi zoom theo hàm sin và dịch cả hai trục trong 6 giây. Ghi được 830 khoảng giữa các callback render, trung bình 138,4 FPS, p95 7,2 ms. Một lần HUD lấy mẫu trong lượt này hiển thị 132,8 FPS, 650 nét có hộp bao giao viewport, 49.351 nét bị cull, 23 tile và 317,1 MiB private. Nét chuẩn bị cho cache được batch theo tile; một nét có thể xuất hiện trên nhiều tile.

FPS trong HUD đo nhịp cập nhật của ứng dụng từ các RenderingTime khác nhau. Phép đo trong cửa sổ kiểm thử không chứng nhận scan-out, độ trễ đầu bút hoặc FPS trên màn hình Surface thật. Dùng Ctrl+Shift+D rồi bấm **Benchmark 50k Strokes** để thử lại trên máy đích. Mỗi lần bấm thêm một lô vào tài liệu, Undo loại cả lô và Redo khôi phục lô.

Kiểm thử thêm bốn lượt pan qua viewport mô phỏng 7680 × 4320 DIP ở tỷ lệ DPI 200%. Cache luôn có tối đa 64 tile. Pan sang một vùng xa không có nét đưa cache về 0 tile. HUD hiển thị cả số lượt nét gửi sang Direct2D mỗi giây, kể cả khi một nét cần vẽ trên nhiều tile.

## File và hồi quy

Bộ mẫu có 10 vùng cao bằng A4, mỗi vùng 20 dòng × 8 cụm nét × 48 điểm, seed 104. Tổng 1.600 nét và 76.800 mẫu có lực nhấn. File ZIP/DEFLATE chứa vector thu được **315.955 byte** so với mục tiêu 500.000 byte. Dung lượng thực tế phụ thuộc số điểm, độ phức tạp và thông tin tilt/thời gian. Đây là mẫu tọa độ tổng hợp trong một không gian tài liệu.

Kiểm thử đã đọc lại pixel cho bút, dạ quang, thứ tự lớp, zoom tại con trỏ, pan, tẩy và hoàn tác. Đã thử lasso đổi màu, gate giữ 450 ms, bật/tắt cuộn mép ở cả hai trục, clip A4, nền OLED, hoàn tác/làm lại lô 50k và khôi phục nét đã đổi màu sau khi đóng rồi mở lại tiến trình. Kiểm thử codec đọc lại thứ tự, hình học, lực nhấn và góc ngòi, cùng tình huống lưu lỗi giữ nguyên file trước đó. Cảm giác bút vật lý và palm rejection cần kiểm tra trên thiết bị có digitizer.

## Chạy lại

```powershell
dotnet build FluentInk.sln -c Release
$exe = (Get-ChildItem FluentInk.UI/bin/Release -Recurse -Filter FluentInk.UI.exe).FullName
./tools/Measure-Blank.ps1 -Executable $exe -Runs 3
dotnet run --project tools/Verify -c Release
```

HUD đọc PrivateWorkingSetSize qua PSAPI trên Windows hỗ trợ và đếm các trang riêng trong working-set page table trên phiên bản cũ. [Microsoft · PROCESS_MEMORY_COUNTERS_EX2](https://learn.microsoft.com/en-us/windows/win32/api/psapi/ns-psapi-process_memory_counters_ex2).
